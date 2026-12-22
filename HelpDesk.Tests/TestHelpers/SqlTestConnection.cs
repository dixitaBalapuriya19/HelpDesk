namespace HelpDesk.Tests.TestHelpers;

/// <summary>
/// Builds connection strings for the SQL Server integration tests.
/// Set HELPDESK_TEST_SQL_SERVER to override the default local Windows-auth server, for example
/// "Server=localhost,1433;User Id=sa;Password=...;" in CI.
/// </summary>
internal static class SqlTestConnection
{
    private const string DefaultServer = "Server=localhost;Trusted_Connection=True;";

    public static string Create(string databaseName)
    {
        var server = Environment.GetEnvironmentVariable("HELPDESK_TEST_SQL_SERVER");
        var prefix = string.IsNullOrWhiteSpace(server) ? DefaultServer : server.Trim().TrimEnd(';') + ";";
        return $"{prefix}Database={databaseName};TrustServerCertificate=True;";
    }
}
