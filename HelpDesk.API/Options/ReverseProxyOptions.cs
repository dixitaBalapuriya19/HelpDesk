using System.Net;

namespace HelpDesk.API.Options;

/// <summary>
/// Configuration for trusted reverse-proxy forwarded headers and production HSTS behavior.
/// </summary>
public sealed class ReverseProxyOptions
{
    public const string SectionName = "ReverseProxy";

    public bool Enabled { get; set; }

    public string[] KnownProxies { get; set; } = [];

    public string[] KnownNetworks { get; set; } = [];

    public int ForwardLimit { get; set; } = 1;

    public bool EnableHsts { get; set; } = true;

    public int HstsMaxAgeDays { get; set; } = 365;

    public void Validate()
    {
        if (ForwardLimit < 1)
        {
            throw new InvalidOperationException($"'{SectionName}:ForwardLimit' must be at least 1.");
        }

        if (HstsMaxAgeDays < 1)
        {
            throw new InvalidOperationException($"'{SectionName}:HstsMaxAgeDays' must be at least 1.");
        }

        foreach (var proxy in KnownProxies.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            if (!IPAddress.TryParse(proxy.Trim(), out _))
            {
                throw new InvalidOperationException($"Invalid IP address in '{SectionName}:KnownProxies': '{proxy}'.");
            }
        }

        foreach (var network in KnownNetworks.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            if (!IPNetwork.TryParse(network.Trim(), out _))
            {
                throw new InvalidOperationException($"Invalid CIDR network in '{SectionName}:KnownNetworks': '{network}'.");
            }
        }
    }
}
