using System.Text.Json;
using CarTracker.Domain.Writes;
using CarTracker.ModelContextProtocol;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace CarTracker.Data.Tests;

/// <summary>
/// Which `/mcp` calls leave an audit row. Writes always have; <c>offer_to_file</c> is a read that is audited too
/// (assistant-photo-filing A1, overridden in the batch review), and every other read is only counted.
/// </summary>
/// <remarks>
/// The filter's decision is exercised directly against a recording <see cref="IAssistantAudit"/>. Building a
/// <c>RequestContext</c> needs a live <c>McpServer</c>, and the database side lives in the WebApi's
/// <c>AssistantAudit</c>, which no test project references.
/// </remarks>
public sealed class McpAuditFilterTests
{
    private sealed class RecordingAudit : IAssistantAudit
    {
        public List<(string Tool, string Summary)> Writes { get; } = [];
        public List<(string Tool, string Summary)> Reads { get; } = [];

        public Task RecordWriteAsync(string tool, int? vehicleId, string summary, CancellationToken cancellationToken = default)
        {
            Writes.Add((tool, summary));
            return Task.CompletedTask;
        }

        public Task RecordAuditedReadAsync(string tool, int? vehicleId, string summary, CancellationToken cancellationToken = default)
        {
            Reads.Add((tool, summary));
            return Task.CompletedTask;
        }
    }

    private static readonly CallToolResult Ok = new() { Content = [new TextContentBlock { Text = "ok" }] };

    private static CallToolRequestParams Call(string tool, string argumentsJson = "{}") => new()
    {
        Name = tool,
        Arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argumentsJson),
    };

    private static async Task<RecordingAudit> RunAsync(CallToolRequestParams call, CallToolResult result)
    {
        var audit = new RecordingAudit();
        var services = new ServiceCollection().AddSingleton<IAssistantAudit>(audit).BuildServiceProvider();
        await McpAuditFilter.RecordAsync(call, result, services, CancellationToken.None);
        return audit;
    }

    [Fact]
    public async Task An_offer_to_file_call_leaves_one_audited_read_row_and_no_write()
    {
        var audit = await RunAsync(
            Call("offer_to_file", """{"type":"MotCertificate","title":"MOT 2026","vehicle":"BT53 AKJ"}"""), Ok);

        var row = Assert.Single(audit.Reads);
        Assert.Equal("offer_to_file", row.Tool);
        Assert.Contains("MotCertificate", row.Summary);
        Assert.Empty(audit.Writes);
    }

    [Fact]
    public async Task A_plain_read_is_not_listed()
    {
        var audit = await RunAsync(Call("get_due_items"), Ok);

        Assert.Empty(audit.Reads);
        Assert.Empty(audit.Writes);
    }

    [Fact]
    public async Task A_write_is_still_recorded_as_a_write()
    {
        var audit = await RunAsync(Call("log_wash", """{"vehicle":"BT53 AKJ"}"""), Ok);

        Assert.Equal("log_wash", Assert.Single(audit.Writes).Tool);
        Assert.Empty(audit.Reads);
    }

    [Fact]
    public async Task A_refused_offer_leaves_no_row()
    {
        var audit = await RunAsync(Call("offer_to_file"), new CallToolResult { IsError = true, Content = [] });

        Assert.Empty(audit.Reads);
        Assert.Empty(audit.Writes);
    }

    [Fact]
    public void Offer_to_file_is_an_audited_read_and_stays_off_the_write_list()
    {
        // Audited, but still a read: no McpWrite policy, no chat confirmation, callable with a read-scope token.
        Assert.Contains("offer_to_file", McpToolClassification.AuditedReadToolNames);
        Assert.False(McpToolClassification.IsWrite("offer_to_file"));
        Assert.Empty(McpToolClassification.AuditedReadToolNames.Intersect(McpToolClassification.WriteToolNames));
    }
}
