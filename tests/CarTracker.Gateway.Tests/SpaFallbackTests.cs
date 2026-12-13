using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CarTracker.Gateway.Tests;

/// <summary>
/// A hard refresh directly onto <c>/privacy</c>, from the server's side.
/// </summary>
/// <remarks>
/// <para>
/// Replaces that leg of the by-hand browser pass in privacy-cookies-and-terms task 6.2 (assumed: A1, A2). A
/// refresh, a bookmark or a link from an email asks the gateway for <c>/privacy</c> itself, and the only thing
/// standing between that request and a 404 is <c>MapFallbackToFile("index.html")</c>, which runs outside
/// Development only. The SPA then renders the document; <c>legal.journeys.test.tsx</c> covers that half.
/// </para>
/// <para>
/// The real Gateway in the <c>Production</c> environment on a <c>TestServer</c>, with a temporary web root
/// holding an <c>index.html</c> shaped like the build's: it must carry the <c>data-theme-preload</c> script,
/// because <c>UseSpaCsp</c> hashes it at startup and refuses to boot without it. The proxied cluster points at
/// a closed local port, so an <c>/api</c> request fails fast instead of reaching anything.
/// </para>
/// </remarks>
public sealed class SpaFallbackTests : IDisposable
{
    private const string Marker = "cambelt-spa-fallback-test";

    private static readonly string IndexHtml =
        "<!doctype html><html lang=\"en\"><head>"
        + "<script data-theme-preload>document.documentElement.dataset.boot='1'</script>"
        + $"<title>{Marker}</title></head><body><div id=\"root\"></div></body></html>";

    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"cartracker-gateway-{Guid.NewGuid():N}");
    private readonly WebApplicationFactory<Program> _factory;

    public SpaFallbackTests()
    {
        Directory.CreateDirectory(_webRoot);
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), IndexHtml);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting(WebHostDefaults.WebRootKey, _webRoot);
            host.UseSetting("ReverseProxy:Clusters:webapi:Destinations:webapi:Address", "http://127.0.0.1:9");
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        if (Directory.Exists(_webRoot)) Directory.Delete(_webRoot, recursive: true);
    }

    [Theory]
    [InlineData("/privacy")]
    [InlineData("/cookies")]
    [InlineData("/terms")]
    public async Task A_cold_request_for_a_legal_document_is_answered_with_the_SPA(string path)
    {
        var response = await _factory.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(Marker, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_fallback_document_carries_the_CSP_with_the_theme_script_hashed()
    {
        // Keyed on content type rather than path, so the fallback copy at /privacy is covered as well as the
        // static one at /. Without it the pre-paint theme script would be the only policy-free page in the app.
        var response = await _factory.CreateClient().GetAsync("/privacy");

        Assert.True(response.Headers.TryGetValues("Content-Security-Policy", out var values));
        var policy = Assert.Single(values);
        Assert.Contains("script-src 'self' 'sha256-", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
    }

    [Fact]
    public async Task A_vehicle_deep_link_is_answered_the_same_way_so_the_legal_paths_are_not_special()
    {
        var response = await _factory.CreateClient().GetAsync("/bt53akj/fuel");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Marker, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_API_is_not_swallowed_by_the_fallback()
    {
        // Registered after MapReverseProxy so /api wins. A fallback that answered /api/meta with index.html
        // would hand the SPA HTML where it expects JSON, and every legal link would vanish behind a parse error.
        var response = await _factory.CreateClient().GetAsync("/api/meta");

        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(Marker, await response.Content.ReadAsStringAsync());
    }
}
