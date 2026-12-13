using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using VotingApp.Web.Security;
using Xunit;

namespace VotingApp.Tests
{
    public class SecurityTests
    {
        [Fact]
        public void Policy_allows_scripts_only_from_the_site_or_with_the_nonce()
        {
            var policy = ContentSecurityPolicy.Build("abc123");
            var script = policy.Split("; ").Single(d => d.StartsWith("script-src "));
            Assert.Equal("script-src 'self' 'nonce-abc123'", script);
            Assert.Contains("object-src 'none'", policy);
            Assert.Contains("frame-ancestors 'none'", policy);
            Assert.Contains("base-uri 'self'", policy);
            Assert.DoesNotContain("unsafe-eval", policy);
        }

        [Fact]
        public void Nonce_is_stable_within_a_request_and_differs_between_requests()
        {
            var first = new DefaultHttpContext();
            var second = new DefaultHttpContext();
            Assert.Equal(first.CspNonce(), first.CspNonce());
            Assert.NotEqual(first.CspNonce(), second.CspNonce());
            Assert.Equal(16, Convert.FromBase64String(first.CspNonce()).Length);
        }

        /// <summary>The policy blocks inline event handlers and inline scripts without the nonce: none may be left in the views.</summary>
        [Fact]
        public void Views_have_no_inline_handlers_or_scripts_without_the_nonce()
        {
            var root = FindWebProject();
            var problems = new List<string>();
            foreach (var file in Directory.EnumerateFiles(root, "*.cshtml", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            {
                var text = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(text, @"\son(click|change|submit|input|load|keydown|keyup|focus|blur)\s*=", RegexOptions.IgnoreCase))
                    problems.Add($"{Path.GetFileName(file)}: inline handler '{m.Value.Trim()}'");
                foreach (Match m in Regex.Matches(text, @"<script(?![^>]*\bsrc=)(?![^>]*application/json)(?![^>]*\bnonce=)[^>]*>", RegexOptions.IgnoreCase))
                    problems.Add($"{Path.GetFileName(file)}: inline script without nonce '{m.Value}'");
                foreach (Match m in Regex.Matches(text, @"<(script|link)[^>]+(src|href)=""https?://", RegexOptions.IgnoreCase))
                    problems.Add($"{Path.GetFileName(file)}: resource from another site '{m.Value}'");
            }
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }

        [Fact]
        public void Forwarded_headers_are_ignored_unless_proxies_are_configured()
        {
            Assert.Null(ProxyOptions.FromConfiguration(Config()));
        }

        [Fact]
        public void Only_the_configured_proxies_are_trusted()
        {
            var options = ProxyOptions.FromConfiguration(Config(
                ("ForwardedHeaders:KnownProxies:0", "10.1.2.3"),
                ("ForwardedHeaders:KnownNetworks:0", "172.16.0.0/12")));
            Assert.NotNull(options);
            Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
            Assert.Equal(new[] { IPAddress.Parse("10.1.2.3") }, options.KnownProxies);
            var network = Assert.Single(options.KnownNetworks);
            Assert.Equal(IPAddress.Parse("172.16.0.0"), network.Prefix);
            Assert.Equal(12, network.PrefixLength);
            Assert.Equal(1, options.ForwardLimit);
        }

        [Fact]
        public void A_malformed_network_fails_at_startup()
        {
            Assert.Throws<FormatException>(() => ProxyOptions.FromConfiguration(Config(("ForwardedHeaders:KnownNetworks:0", "10.0.0.0"))));
        }

        private static IConfiguration Config(params (string Key, string Value)[] values) =>
            new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => v.Value)).Build();

        private static string FindWebProject()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "VotingApp.sln"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "VotingApp");
        }
    }
}
