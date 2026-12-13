using System.Text.Json;
using System.Web;
using CarTracker.Domain;
using CarTracker.Shared;
using CarTracker.WebApi.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace CarTracker.Data.Tests;

/// <summary>
/// The `/mcp` endpoint driven the way an MCP client drives it: the SDK's own client over Streamable HTTP, a bearer
/// assistant token minted in the database, and the real WebApi host (its token handler, its <c>McpRead</c> and
/// <c>McpWrite</c> policies, the SDK's authorization filters and the audit filter) running in-process on a
/// <c>TestServer</c> against real PostgreSQL.
/// </summary>
/// <remarks>
/// <para>
/// This replaces the by-hand pass of assistant-photo-filing task 5.6 that needed a phone with an MCP client:
/// <c>offer_to_file</c> answers a read-scope token with a filing link carrying the MOT prefill, a write tool
/// refuses that same token, and a read-write token is not refused (the control).
/// </para>
/// <para>
/// The host runs in a <c>Testing</c> environment, so it neither loads user-secrets (no live <c>Chat:ApiKey</c>)
/// nor probes Auth0, and its background services are removed so nothing else writes to the database while a test
/// counts rows. Nothing here leaves the process except the Postgres container.
/// </para>
/// </remarks>
[Collection(DatabaseCollection.Name)]
public sealed class McpHttpEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Origin = "https://cambelt.test";
    private const string Registration = "BT53 AKJ";

    // Fixed secrets: the database outlives each test's fixture instance, so the tokens are found-or-created by hash.
    private const string ReadSecret = "mcp-http-test-read-scope-token";
    private const string WriteSecret = "mcp-http-test-read-write-token";

    /// <summary>
    /// What the server builds for the MOT offer below. Kept equal to <c>MCP_MOT_LINK</c> in the web app's
    /// <c>FileLinkPage.test.tsx</c>, which follows the same link through to the pre-filled upload sheet.
    /// </summary>
    private const string MotPath = "/file?vehicle=BT53%20AKJ&type=MOT&title=MOT%20pass%208%20Jul%202026&date=2026-07-08";

    private string _connectionString = string.Empty;
    private string _documentsRoot = string.Empty;
    private int _owner;
    private int _vehicleId;
    private int _readTokenId;
    private int _writeTokenId;
    private WebApplicationFactory<Program> _factory = null!;

    private CarTrackerDbContext NewContext(int? owner = null) =>
        new(new DbContextOptionsBuilder<CarTrackerDbContext>().UseNpgsql(_connectionString).Options, TimeProvider.System,
            owner is { } id ? TestOwner.As(id) : null);

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.EnsureDatabaseAsync("cartracker_mcp_http");
        _documentsRoot = Path.Combine(Path.GetTempPath(), $"cartracker-mcp-http-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_documentsRoot);

        await using (var seed = NewContext())
        {
            await seed.Database.MigrateAsync();
            _owner = await TestOwner.SeedAsync(seed, "test|mcp-http-owner");
            _readTokenId = await TokenAsync(seed, "MCP HTTP read", ReadSecret, AssistantScope.ReadOnly);
            _writeTokenId = await TokenAsync(seed, "MCP HTTP write", WriteSecret, AssistantScope.ReadWrite);
        }

        await using (var mine = NewContext(_owner))
        {
            var existing = await mine.Vehicles.FirstOrDefaultAsync(v => v.Registration == Registration);
            if (existing is null)
            {
                existing = new Vehicle
                {
                    Registration = Registration, Make = "Land Rover", Model = "Freelander 1", Year = 2003,
                    PurchaseDate = new DateOnly(2026, 3, 14), PurchaseMileage = 76_632, FuelType = FuelType.Petrol,
                    Source = EntrySource.Web, IsDefault = true,
                };
                await new VehicleFactory(mine).CreateAsync(existing, _owner, EntrySource.Web, CheckSource.None);
            }

            _vehicleId = existing.Id;
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.UseSetting("ConnectionStrings:cartrackerdb", _connectionString);
            host.UseSetting("Documents:RootPath", _documentsRoot);
            host.UseSetting("App:PublicOrigin", Origin);
            host.UseSetting("Chat:ApiKey", string.Empty);
            host.ConfigureTestServices(services =>
            {
                // Reminders, retention and the identity-deletion retry: real work on a timer, against the same
                // database, which would make a before/after row count race.
                var background = services
                    .Where(d => d.ServiceType == typeof(IHostedService)
                        && d.ImplementationType?.Assembly == typeof(Program).Assembly)
                    .ToList();
                foreach (var descriptor in background) services.Remove(descriptor);
            });
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        if (Directory.Exists(_documentsRoot)) Directory.Delete(_documentsRoot, recursive: true);
    }

    private static async Task<int> TokenAsync(CarTrackerDbContext context, string name, string secret, AssistantScope scope)
    {
        var hash = AssistantTokenHasher.Hash(secret);
        var existing = await context.AssistantTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
        if (existing is not null) return existing.Id;

        var owner = await context.Users.SingleAsync(u => u.ExternalId == "test|mcp-http-owner");
        var token = new AssistantToken
        {
            OwnerId = owner.Id, Name = name, TokenHash = hash, Scope = scope, CreatedAt = DateTimeOffset.UtcNow,
        };
        context.AssistantTokens.Add(token);
        await context.SaveChangesAsync();
        return token.Id;
    }

    /// <summary>An MCP client session over Streamable HTTP, presenting <paramref name="secret"/> as its bearer.</summary>
    private async Task<McpClient> ConnectAsync(string secret)
    {
        var http = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(http.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {secret}" },
            },
            http,
            loggerFactory: null,
            ownsHttpClient: true);

        return await McpClient.CreateAsync(transport);
    }

    private static Task<CallToolResult> OfferMotAsync(McpClient client) =>
        client.CallToolAsync("offer_to_file", new Dictionary<string, object?>
        {
            ["type"] = "MOT",
            ["title"] = "MOT pass 8 Jul 2026",
            ["documentDate"] = "2026-07-08",
        }).AsTask();

    private static Task<CallToolResult> LogExpenseAsync(McpClient client, string vendor) =>
        client.CallToolAsync("log_expense", new Dictionary<string, object?>
        {
            ["category"] = "Repair",
            ["amount"] = 42.50m,
            ["date"] = "2026-12-01",
            ["vendor"] = vendor,
        }).AsTask();

    /// <summary>The tool's envelope (<c>{ summary, data }</c>) as the client received it.</summary>
    private static JsonElement Envelope(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement.Clone();
    }


    private async Task<(int Rows, int WriteCount)> AuditAsync(int tokenId, string tool)
    {
        await using var context = NewContext();
        var rows = await context.AssistantWriteAudits.CountAsync(a => a.TokenId == tokenId && a.Tool == tool);
        var writes = await context.AssistantTokens.Where(t => t.Id == tokenId).Select(t => t.WriteCount).SingleAsync();
        return (rows, writes);
    }

    private async Task<int> ExpensesFromAsync(string vendor)
    {
        await using var context = NewContext(_owner);
        return await context.ExpenseEntries.CountAsync(e => e.VehicleId == _vehicleId && e.Vendor == vendor);
    }

    [Fact]
    public async Task A_read_scope_token_gets_a_filing_link_with_the_MOT_prefill()
    {
        await using var client = await ConnectAsync(ReadSecret);

        var result = await OfferMotAsync(client);

        Assert.NotEqual(true, result.IsError);
        var envelope = Envelope(result);
        var data = envelope.GetProperty("data");
        Assert.Equal(Registration, data.GetProperty("registration").GetString());
        Assert.Equal("MOT", data.GetProperty("type").GetString());
        Assert.Equal("Paper", data.GetProperty("kind").GetString());
        Assert.Equal(MotPath, data.GetProperty("path").GetString());
        Assert.Equal(Origin + MotPath, data.GetProperty("url").GetString());
        Assert.False(data.TryGetProperty("linkedTo", out var link) && link.ValueKind != JsonValueKind.Null);
        Assert.StartsWith("Ready to file as MOT certificate. Open: " + Origin + "/file?", envelope.GetProperty("summary").GetString());

        // The keys /file reads and hands on to the upload sheet: the car, the category, the title and the date.
        var query = HttpUtility.ParseQueryString(new Uri(data.GetProperty("url").GetString()!).Query);
        Assert.Equal(["vehicle", "type", "title", "date"], query.AllKeys);
        Assert.Equal(Registration, query["vehicle"]);
        Assert.Equal("MOT", query["type"]);
        Assert.Equal("MOT pass 8 Jul 2026", query["title"]);
        Assert.Equal("2026-07-08", query["date"]);
    }

    [Fact]
    public async Task A_read_scope_offer_is_listed_in_the_tokens_trail_but_not_counted_as_a_write()
    {
        var (rowsBefore, writesBefore) = await AuditAsync(_readTokenId, "offer_to_file");
        await using var client = await ConnectAsync(ReadSecret);

        var result = await OfferMotAsync(client);

        Assert.NotEqual(true, result.IsError);
        var (rowsAfter, writesAfter) = await AuditAsync(_readTokenId, "offer_to_file");
        Assert.Equal(rowsBefore + 1, rowsAfter);
        Assert.Equal(writesBefore, writesAfter);
    }

    [Fact]
    public async Task A_read_scope_token_sees_offer_to_file_and_no_write_tool()
    {
        await using var client = await ConnectAsync(ReadSecret);

        var names = (await client.ListToolsAsync()).Select(t => t.Name).ToList();

        Assert.Contains("offer_to_file", names);
        Assert.Contains("list_vehicles", names);
        Assert.DoesNotContain("log_expense", names);
    }

    [Fact]
    public async Task A_write_tool_refuses_the_same_read_scope_token_and_writes_nothing()
    {
        const string vendor = "MCP HTTP refused";
        var expensesBefore = await ExpensesFromAsync(vendor);
        var (auditBefore, writesBefore) = await AuditAsync(_readTokenId, "log_expense");
        await using var client = await ConnectAsync(ReadSecret);

        var refused = await Record.ExceptionAsync(() => LogExpenseAsync(client, vendor));

        // Forbidden, not unknown: the tool exists and the McpWrite policy turned this token away.
        var error = Assert.IsType<McpProtocolException>(refused);
        Assert.Contains("Access forbidden", error.Message);
        Assert.Equal(expensesBefore, await ExpensesFromAsync(vendor));
        Assert.Equal((auditBefore, writesBefore), await AuditAsync(_readTokenId, "log_expense"));
    }

    [Fact]
    public async Task A_read_write_token_is_not_refused()
    {
        const string vendor = "MCP HTTP control";
        var expensesBefore = await ExpensesFromAsync(vendor);
        var (_, writesBefore) = await AuditAsync(_writeTokenId, "log_expense");
        await using var client = await ConnectAsync(WriteSecret);

        var names = (await client.ListToolsAsync()).Select(t => t.Name).ToList();
        var logged = await LogExpenseAsync(client, vendor);
        var offered = await OfferMotAsync(client);

        Assert.Contains("log_expense", names);
        Assert.NotEqual(true, logged.IsError);
        Assert.Equal($"Logged £42.50 Repair on {Registration}.", Envelope(logged).GetProperty("summary").GetString());
        Assert.Equal(expensesBefore + 1, await ExpensesFromAsync(vendor));
        Assert.Equal(writesBefore + 1, (await AuditAsync(_writeTokenId, "log_expense")).WriteCount);
        Assert.NotEqual(true, offered.IsError);
        Assert.Equal(MotPath, Envelope(offered).GetProperty("data").GetProperty("path").GetString());
    }

    [Fact]
    public async Task No_token_is_refused_before_any_tool_runs()
    {
        var refused = await Record.ExceptionAsync(() => ConnectAsync("not-a-minted-token"));

        Assert.NotNull(refused);
        Assert.Contains("401", refused.ToString());
    }
}
