using System.Text.Json;
using HelpDesk.API.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace HelpDesk.Tests;

/// <summary>
/// Guards against the access-token lifetime drifting between the committed defaults, the production example
/// and SECURITY.md. The documented value is 30 minutes.
/// </summary>
public sealed class JwtLifetimeConfigurationTests
{
    private const int DocumentedAccessTokenMinutes = 30;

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

    private static int ReadAccessTokenMinutes(string jsonPath)
    {
        Assert.True(File.Exists(jsonPath), $"Expected configuration file at {jsonPath}.");
        using var document = JsonDocument.Parse(File.ReadAllText(jsonPath));
        return document.RootElement.GetProperty("Jwt").GetProperty("AccessTokenMinutes").GetInt32();
    }

    [Fact]
    public void CommittedApiDefault_MatchesDocumentedLifetime()
    {
        var path = Path.Combine(RepositoryRoot(), "HelpDesk.API", "appsettings.json");
        Assert.Equal(DocumentedAccessTokenMinutes, ReadAccessTokenMinutes(path));
    }

    [Fact]
    public void ProductionExample_MatchesDocumentedLifetime()
    {
        var path = Path.Combine(RepositoryRoot(), "deployment", "appsettings.Production.example.json");
        Assert.Equal(DocumentedAccessTokenMinutes, ReadAccessTokenMinutes(path));
    }

    [Fact]
    public void SecurityDocument_StatesTheDocumentedLifetime()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), "SECURITY.md"));
        Assert.Contains("Sessions end after 30 minutes", text);
    }

    [Fact]
    public void ProductionExample_BindsToJwtOptionsWithTheDocumentedLifetime()
    {
        var path = Path.Combine(RepositoryRoot(), "deployment", "appsettings.Production.example.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        var options = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>();

        Assert.NotNull(options);
        Assert.Equal(DocumentedAccessTokenMinutes, options!.AccessTokenMinutes);
    }
}
