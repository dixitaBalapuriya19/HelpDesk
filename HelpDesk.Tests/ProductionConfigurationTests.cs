using System.Text.Json;
using HelpDesk.API.Options;

namespace HelpDesk.Tests;

/// <summary>
/// Keeps deployment/appsettings.Production.example.json consistent with the option classes, the documented
/// rate limits in SECURITY.md, and the hosted API hostname. These tests read the files; they do not contact any host.
/// </summary>
public sealed class ProductionConfigurationTests
{
    private const string ApiHostname = "helpdeskapp.runasp.net";
    private const int DocumentedLoginPermitLimit = 10;   // SECURITY.md: "Login rate limit (10 per minute per IP)"
    private const int DocumentedLoginWindowSeconds = 60;
    private const int DefaultGlobalPermitLimit = 120;    // code default when RateLimiting:GlobalPermitLimit is unset
    private const int DefaultGlobalWindowSeconds = 60;

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HelpDesk.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static JsonElement LoadExample()
    {
        var path = Path.Combine(RepositoryRoot(), "deployment", "appsettings.Production.example.json");
        Assert.True(File.Exists(path), "Production example configuration is missing.");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    [Fact]
    public void AllowedHosts_IsTheHostedApiHostname_NotAWildcard()
    {
        Assert.Equal(ApiHostname, LoadExample().GetProperty("AllowedHosts").GetString());
    }

    [Fact]
    public void LoginRateLimit_MatchesTheDocumentedValue()
    {
        var section = LoadExample().GetProperty("AuthRateLimiting");
        Assert.Equal(DocumentedLoginPermitLimit, section.GetProperty("LoginPermitLimit").GetInt32());
        Assert.Equal(DocumentedLoginWindowSeconds, section.GetProperty("WindowSeconds").GetInt32());
    }

    [Fact]
    public void GlobalRateLimit_MatchesTheCodeDefault()
    {
        var section = LoadExample().GetProperty("RateLimiting");
        Assert.Equal(DefaultGlobalPermitLimit, section.GetProperty("GlobalPermitLimit").GetInt32());
        Assert.Equal(DefaultGlobalWindowSeconds, section.GetProperty("GlobalWindowSeconds").GetInt32());
    }

    [Fact]
    public void SecurityDocument_StatesTheSameLoginLimitAsTheExample()
    {
        var path = Path.Combine(RepositoryRoot(), "SECURITY.md");
        var text = File.ReadAllText(path);
        Assert.Contains($"Login rate limit ({DocumentedLoginPermitLimit} per minute per IP)", text);
    }

    [Fact]
    public void SectionNames_MatchTheOptionClasses()
    {
        var root = LoadExample();
        Assert.Equal(PublicAppOptions.SectionName, "PublicApp");
        Assert.Equal(ReverseProxyOptions.SectionName, "ReverseProxy");
        Assert.True(root.TryGetProperty(PublicAppOptions.SectionName, out _));
        Assert.True(root.TryGetProperty(ReverseProxyOptions.SectionName, out _));
    }

    [Fact]
    public void ReverseProxySection_BindsToTheOptionClass_AndValidates()
    {
        var json = LoadExample().GetProperty(ReverseProxyOptions.SectionName).GetRawText();
        var options = JsonSerializer.Deserialize<ReverseProxyOptions>(json);

        Assert.NotNull(options);
        options!.Validate(); // throws if an address or network is malformed
        Assert.False(options.Enabled, "The example must not switch on forwarded-header trust without real proxy addresses.");
        Assert.Empty(options.KnownProxies);
        Assert.Empty(options.KnownNetworks);
    }

    [Fact]
    public void PublicAppBaseUrl_InExample_PassesTheStartupRule()
    {
        var baseUrl = LoadExample().GetProperty(PublicAppOptions.SectionName).GetProperty("BaseUrl").GetString();
        Assert.True(PublicAppOptions.IsAllowedBaseUrl(baseUrl));
    }
}
