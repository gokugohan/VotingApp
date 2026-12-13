using System;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace VotingApp.Web.Security
{
    /// <summary>
    /// The Content-Security-Policy sent with every page. Scripts run only from this site, or inline when they
    /// carry the request's nonce (<c>nonce="@Context.CspNonce()"</c>), so injected markup cannot run script.
    /// Inline style attributes are still allowed: they cannot run code, and the views use many of them.
    /// </summary>
    public static class ContentSecurityPolicy
    {
        private const string NonceKey = "VotingApp.CspNonce";

        /// <summary>A random value for this request, the same for every call during the request.</summary>
        public static string CspNonce(this HttpContext context)
        {
            if (context.Items[NonceKey] is string nonce) return nonce;
            nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            context.Items[NonceKey] = nonce;
            return nonce;
        }

        public static string Build(string nonce) => string.Join("; ",
            "default-src 'self'",
            $"script-src 'self' 'nonce-{nonce}'",
            "style-src 'self' 'unsafe-inline'",
            "img-src 'self' data:",
            "font-src 'self'",
            "connect-src 'self'",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action 'self'",
            "frame-ancestors 'none'");
    }
}
