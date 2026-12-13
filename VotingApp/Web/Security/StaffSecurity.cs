using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using VotingApp.Application.Security;

namespace VotingApp.Web.Security
{
    /// <summary>Staff sign-in rules (configuration section "Security").</summary>
    public sealed class StaffSecurityOptions
    {
        public const string Section = "Security";

        /// <summary>Administrators and staff who approve, lock or correct sheets must use two-step sign-in.</summary>
        public bool RequireTwoFactor { get; set; } = true;

        /// <summary>A staff session ends after this many minutes without activity.</summary>
        public int IdleTimeoutMinutes { get; set; } = 30;

        /// <summary>The page warns this many minutes before the session ends.</summary>
        public int IdleWarningMinutes { get; set; } = 2;
    }

    /// <summary>Who must use two-step sign-in, and whether the signed-in user has it on.</summary>
    public static class TwoFactorRules
    {
        /// <summary>Claim added at sign-in when the account has two-step sign-in on.</summary>
        public const string EnabledClaim = "votingapp.2fa";

        /// <summary>Permissions that change results for good: whoever holds one must use two-step sign-in.</summary>
        private static readonly string[] Sensitive = { Permissions.ApproveResults, Permissions.LockResults, Permissions.CorrectResults };

        public static bool IsRequiredFor(ClaimsPrincipal user) =>
            user?.Identity?.IsAuthenticated == true
            && (user.IsInRole(Permissions.AdminRole)
                || user.Claims.Any(c => c.Type == CustomClaimTypes.Permission && Sensitive.Contains(c.Value)));

        public static bool IsOn(ClaimsPrincipal user) => user?.HasClaim(EnabledClaim, "on") == true;
    }

    /// <summary>
    /// Sends a signed-in user who must use two-step sign-in but has not set it up to the set-up page. Until then
    /// they can only reach that page, sign out, and public files.
    /// </summary>
    public sealed class TwoFactorEnrollmentMiddleware
    {
        public const string SetupPath = "/Identity/Account/Manage/EnableAuthenticator";

        private static readonly string[] Allowed =
        {
            SetupPath, "/Identity/Account/Manage/TwoFactor", "/Identity/Account/Logout", "/Identity/Account/Login",
            "/Home/Status", "/health", "/version", "/session", "/css", "/js", "/lib", "/img", "/favicon",
        };

        private readonly RequestDelegate next;
        private readonly StaffSecurityOptions options;

        public TwoFactorEnrollmentMiddleware(RequestDelegate next, StaffSecurityOptions options)
        {
            this.next = next;
            this.options = options;
        }

        public Task InvokeAsync(HttpContext context)
        {
            var user = context.User;
            if (options.RequireTwoFactor && TwoFactorRules.IsRequiredFor(user) && !TwoFactorRules.IsOn(user)
                && !Allowed.Any(p => context.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)))
            {
                if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                {
                    context.Response.Redirect(SetupPath + "?required=true");
                }
                else
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                }
                return Task.CompletedTask;
            }
            return next(context);
        }
    }

    /// <summary>Requests the page makes on its own (live results polling, offline sync) do not keep a session alive.</summary>
    public static class BackgroundRequests
    {
        public const string Header = "X-Background";

        public static bool Is(HttpRequest request) => request.Headers.ContainsKey(Header);
    }
}
