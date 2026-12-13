using System;
using System.Linq;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace VotingApp.Web.Security
{
    /// <summary>
    /// Behind a reverse proxy that terminates TLS, the app must take the client's address and scheme from
    /// X-Forwarded-For / X-Forwarded-Proto, or every visitor shares the proxy's address in the rate limits and
    /// the logs, and links are built as http. Only the proxies listed in configuration are trusted, so a client
    /// cannot forge its address: <c>ForwardedHeaders:KnownProxies</c> (addresses) and
    /// <c>ForwardedHeaders:KnownNetworks</c> (CIDR, e.g. 10.0.0.0/8). With neither set, the headers are ignored.
    /// </summary>
    public static class ProxyOptions
    {
        public static ForwardedHeadersOptions FromConfiguration(IConfiguration configuration)
        {
            var section = configuration.GetSection("ForwardedHeaders");
            var proxies = section.GetSection("KnownProxies").Get<string[]>() ?? Array.Empty<string>();
            var networks = section.GetSection("KnownNetworks").Get<string[]>() ?? Array.Empty<string>();
            if (proxies.Length == 0 && networks.Length == 0) return null;

            var options = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
                ForwardLimit = section.GetValue("ForwardLimit", 1),
            };
            // The defaults trust loopback only; replace them with exactly what is configured.
            options.KnownProxies.Clear();
            options.KnownNetworks.Clear();
            foreach (var proxy in proxies) options.KnownProxies.Add(IPAddress.Parse(proxy.Trim()));
            foreach (var network in networks)
            {
                var parts = network.Trim().Split('/');
                if (parts.Length != 2 || !int.TryParse(parts[1], out var prefix))
                    throw new FormatException($"ForwardedHeaders:KnownNetworks entry '{network}' is not in CIDR form (e.g. 10.0.0.0/8).");
                options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse(parts[0]), prefix));
            }
            return options;
        }
    }
}
