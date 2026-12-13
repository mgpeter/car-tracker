using System.Net;
using System.Text.Json;
using CarTracker.Domain.Legal;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CarTracker.Data.Tests;

/// <summary>
/// <c>GET /api/meta</c> on the real WebApi host, with the <c>Legal:</c> section blank and set.
/// </summary>
/// <remarks>
/// <para>
/// Replaces the server half of privacy-cookies-and-terms tasks 6.2 and 6.3, the by-hand runs against a real
/// database (assumed: A1). <c>meta.legal</c> is the single signal the client reads: null hides every footer
/// link and sends <c>/privacy</c>, <c>/cookies</c> and <c>/terms</c> to the landing page
/// (<c>legal.journeys.test.tsx</c> follows it from there), and a value names the controller on all three.
/// </para>
/// <para>
/// The blank case sets every key to <c>""</c>, because that is what compose passes for an unset variable, and an
/// absent section and an empty one must read the same. Same host shape as <see cref="McpHttpEndpointTests"/>: a
/// <c>Testing</c> environment (no user-secrets), real PostgreSQL, background services removed.
/// </para>
/// </remarks>
[Collection(DatabaseCollection.Name)]
public sealed class MetaLegalEndpointTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly string[] LegalKeys =
        ["ControllerName", "ControllerContact", "ControllerAddress", "Jurisdiction", "HostingSummary"];

    private string _connectionString = string.Empty;
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.EnsureDatabaseAsync("cartracker_meta_legal");
        await using var context = new CarTrackerDbContext(
            new DbContextOptionsBuilder<CarTrackerDbContext>().UseNpgsql(_connectionString).Options,
            TimeProvider.System);
        await context.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var factory in _factories) await factory.DisposeAsync();
    }

    /// <summary>The WebApi with <paramref name="legal"/> as its whole <c>Legal:</c> section.</summary>
    private HttpClient Host(IReadOnlyDictionary<string, string> legal)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.UseSetting("ConnectionStrings:cartrackerdb", _connectionString);
            host.UseSetting("Chat:ApiKey", string.Empty);
            foreach (var key in LegalKeys) host.UseSetting($"Legal:{key}", legal.GetValueOrDefault(key, string.Empty));
            host.ConfigureTestServices(services =>
            {
                var background = services
                    .Where(d => d.ServiceType == typeof(IHostedService)
                        && d.ImplementationType?.Assembly == typeof(Program).Assembly)
                    .ToList();
                foreach (var descriptor in background) services.Remove(descriptor);
            });
        });
        _factories.Add(factory);
        return factory.CreateClient();
    }

    private static async Task<JsonElement> MetaAsync(HttpClient client)
    {
        // Anonymous: no bearer and no API key, which is how a signed-out visitor on /privacy asks.
        var response = await client.GetAsync("/api/meta");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    [Fact]
    public async Task A_blank_Legal_section_answers_legal_null_and_nothing_else_changes()
    {
        var meta = await MetaAsync(Host(new Dictionary<string, string>()));

        Assert.True(meta.TryGetProperty("legal", out var legal), "legal must be present so the client can read null");
        Assert.Equal(JsonValueKind.Null, legal.ValueKind);

        // 6.3's "nothing else changed": the rest of meta answers as it always has.
        Assert.Equal("CarTracker", meta.GetProperty("applicationName").GetString());
        Assert.False(string.IsNullOrWhiteSpace(meta.GetProperty("version").GetString()));
        Assert.Equal(JsonValueKind.False, meta.GetProperty("chatConfigured").ValueKind);
        Assert.Equal(JsonValueKind.False, meta.GetProperty("signupInviteOnly").ValueKind);
    }

    [Fact]
    public async Task A_name_without_a_contact_still_publishes_nothing()
    {
        var meta = await MetaAsync(Host(new Dictionary<string, string> { ["ControllerName"] = "Half Configured Ltd" }));

        Assert.Equal(JsonValueKind.Null, meta.GetProperty("legal").ValueKind);
    }

    [Fact]
    public async Task A_set_Legal_section_answers_the_documents_with_the_version_the_server_stamps()
    {
        var meta = await MetaAsync(Host(new Dictionary<string, string>
        {
            ["ControllerName"] = "  Usual Expat Ltd  ",
            ["ControllerContact"] = "privacy@example.test",
            ["HostingSummary"] = "Runs in the UK South Azure region.",
        }));

        var legal = meta.GetProperty("legal");
        Assert.Equal(JsonValueKind.Object, legal.ValueKind);
        // Trimmed on the server, so a page renders what it is given.
        Assert.Equal("Usual Expat Ltd", legal.GetProperty("controllerName").GetString());
        Assert.Equal("privacy@example.test", legal.GetProperty("controllerContact").GetString());
        Assert.Equal("United Kingdom", legal.GetProperty("jurisdiction").GetString());
        Assert.Equal("Runs in the UK South Azure region.", legal.GetProperty("hostingSummary").GetString());
        // A blank optional value is null, never "", so no page paints a heading above nothing.
        Assert.Equal(JsonValueKind.Null, legal.GetProperty("controllerAddress").ValueKind);
        // The same constant AccountProvisioner stamps on users.terms_version.
        Assert.Equal(LegalVersion.Current, legal.GetProperty("version").GetString());
    }
}
