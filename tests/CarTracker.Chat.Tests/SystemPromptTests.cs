using System.Reflection;
using Anthropic.Models.Messages;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace CarTracker.Chat.Tests;

/// <summary>
/// The system prompt is frozen and it is cached — and both halves are asserted, because the failure is silent.
/// </summary>
/// <remarks>
/// A date, a registration or a user id interpolated into the prompt does not break anything. It moves the whole
/// conversation from the 0.1× cache-read price to the 1.25× cache-write one, on every turn, for ever, with
/// nothing on screen looking different. The only symptom is the bill, which is why this is a test rather than a
/// comment.
/// </remarks>
public sealed class SystemPromptTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void The_prompt_is_a_compile_time_constant()
    {
        // Structural rather than textual, and deliberately so: a `const` cannot interpolate a date, a plate or a
        // version, so this forecloses the whole class of drift instead of listing the strings to look out for.
        // Turning it into a `static readonly` built at startup would still compile, and would still cache — for
        // exactly as long as nobody put today's date in it.
        var field = typeof(ChatSystemPrompt).GetField(
            nameof(ChatSystemPrompt.Text),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(field);
        Assert.True(field!.IsLiteral, "the system prompt must stay a const — see this class's remarks");
    }

    [Theory]
    [InlineData("offer_to_file")]
    [InlineData("once for each attachment")]
    [InlineData("after the owner confirms the write")]
    [InlineData("link the new record")]
    [InlineData("If they declined the write, offer it without a link")]
    [InlineData("`CarPhoto`")]
    [InlineData("When you cannot place a photo, use `CarPhoto`")]
    [InlineData("Never say a file has been filed")]
    [InlineData("Do not quote the link `offer_to_file` returns")]
    [InlineData("the card is how the owner files it")]
    public void The_prompt_tells_the_model_to_offer_filing_for_every_attachment(string rule)
    {
        // The card appears by default whatever the model does; these rules are what make the model fill it in
        // with the right category and link, and keep it from claiming a filing that only the owner can make.
        // Whitespace collapsed, because the prompt is wrapped for reading and a rule can cross a line break.
        var prose = System.Text.RegularExpressions.Regex.Replace(ChatSystemPrompt.Text, @"\s+", " ");

        Assert.Contains(rule, prose, StringComparison.Ordinal);
    }

    [Fact]
    public void The_prompt_reaches_the_wire_as_a_cached_system_block()
    {
        // Not ChatOptions.Instructions: there is nowhere to attach a breakpoint to it, and top-level auto-caching
        // puts the breakpoint on the *last* cacheable block — the user's own turn — which measured as
        // `write 9609, read 0` twice running (spike 0.1).
        var settings = new ChatSettings { ApiKey = "test", Model = "test-model" };
        var raw = AnthropicChatExtras.RawOptions(ChatSystemPrompt.Text, settings)(null!);

        var system = Assert.IsType<MessageCreateParams>(raw).System;

        // A union of "a plain string" and "a list of blocks". The plain string is the shape with nowhere to hang
        // a cache breakpoint, so which arm this is decides whether the prefix caches at all.
        Assert.True(system!.TryPickTextBlockParams(out var blocks), "the system prompt went as a bare string, which cannot carry a cache breakpoint");
        var block = Assert.Single(blocks);

        Assert.Equal(ChatSystemPrompt.Text, block.Text);
        Assert.IsType<CacheControlEphemeral>(block.CacheControl);
    }

    /// <summary>
    /// The end-to-end version of the same claim: two turns, and the second one reads the prefix back.
    /// </summary>
    /// <remarks>
    /// Spike 0.1 proved the mechanism against a hand-built request. This proves the shipped path — the settings,
    /// the adapter, the catalogue and the conversation service as they are actually wired — which is the part
    /// that can rot.
    /// </remarks>
    [LiveFact]
    public async Task The_second_turn_reads_the_cached_prefix()
    {
        using var scope = LiveChat.NewScope();
        var service = scope.ServiceProvider.GetRequiredService<ChatConversationService>();

        List<ChatMessage> transcript = [new(ChatRole.User, "Reply with the single word: ok.")];
        var first = await service.ContinueAsync(transcript, scope.ServiceProvider);
        transcript.AddRange(first.Messages);

        transcript.Add(new(ChatRole.User, "Reply with the single word: ok."));
        var second = await service.ContinueAsync(transcript, scope.ServiceProvider);

        output.WriteLine($"first  → write {first.Usage.CacheWriteTokens}, read {first.Usage.CacheReadTokens}");
        output.WriteLine($"second → write {second.Usage.CacheWriteTokens}, read {second.Usage.CacheReadTokens}");

        // Not `write > 0` on the first turn: the entry outlives the test run, so a re-run inside the TTL reads
        // what an earlier run wrote and a cold-start assumption would fail for a reason that is not a defect.
        Assert.True(
            first.Usage.CacheWriteTokens + first.Usage.CacheReadTokens > 0,
            "the prefix did not participate in caching at all — the breakpoint never reached the wire");
        Assert.True(
            second.Usage.CacheReadTokens > 0,
            "the second turn did not read the cache — the prefix is not byte-identical between turns");
    }

    /// <summary>
    /// The same claim, on the path the endpoints actually take — and it does not hold.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Known open, measured 2026-08-14.</b> The buffered test above passes while a real session recorded
    /// <b>zero</b> cache tokens across 38 turns: 993,999 input, 28,501 output, 0 write, 0 read
    /// (<c>chat_usage</c>). A streamed turn reports <c>in 19,244 · write 0 · read 0</c> and the next one
    /// <c>in 19,261 · write 0 · read 0</c> — no cache write to explain a later read, and no fall in input.
    /// </para>
    /// <para>
    /// Two things it is not: the system prompt <i>is</i> carried when streaming (asked to quote its own
    /// instruction about a fuel receipt, a streamed turn quotes it), and moving the breakpoint to a content
    /// block with the seam's own <c>WithCacheControl</c> changes nothing. What cannot be told apart from here
    /// is a cache that is off from counters that are dropped in the streamed aggregation — Anthropic reports a
    /// cache read by *lowering* <c>input_tokens</c>, and if the seam folds the two together the numbers look
    /// identical either way. The provider's own usage view settles it, and that is the next step.
    /// </para>
    /// <para>
    /// It matters twice over: at ~19k of prefix a turn it is the difference between pennies and pounds, and the
    /// spending ceiling is denominated in exactly this number — an afternoon's transcription spent the whole
    /// 1,000,000-token daily allowance.
    /// </para>
    /// </remarks>
    [LiveFact(Skip = "Known open: the streamed path reports no cache activity. See the remarks and tasks.md §10.")]
    public async Task The_streaming_path_reports_the_cache_too()
    {
        using var scope = LiveChat.NewScope();
        var service = scope.ServiceProvider.GetRequiredService<ChatConversationService>();

        List<ChatMessage> transcript = [new(ChatRole.User, "Reply with the single word: ok.")];

        var first = await Drain(service, transcript, scope.ServiceProvider);
        transcript.AddRange(first.Messages);
        transcript.Add(new(ChatRole.User, "Reply with the single word: ok."));

        var second = await Drain(service, transcript, scope.ServiceProvider);

        output.WriteLine($"first  → in {first.Usage.InputTokens}, write {first.Usage.CacheWriteTokens}, read {first.Usage.CacheReadTokens}");
        output.WriteLine($"second → in {second.Usage.InputTokens}, write {second.Usage.CacheWriteTokens}, read {second.Usage.CacheReadTokens}");

        Assert.True(
            first.Usage.CacheWriteTokens + first.Usage.CacheReadTokens > 0,
            "the streamed turn reported no cache activity at all — the counters are lost, or the breakpoint is");
        Assert.True(second.Usage.CacheReadTokens > 0, "the second streamed turn did not read the cache");
    }

    private static async Task<ChatTurn> Drain(
        ChatConversationService service,
        List<ChatMessage> transcript,
        IServiceProvider services)
    {
        ChatTurn? turn = null;

        await foreach (var e in service.StreamAsync([.. transcript], services))
        {
            if (e is ChatDoneEvent done) turn = done.Turn;
        }

        return turn!;
    }
}
