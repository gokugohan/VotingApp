using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using VotingApp.Application.Security;
using VotingApp.Web.Security;

namespace VotingApp.Tests
{
    /// <summary>Who must use two-step sign-in, and what happens until they set it up.</summary>
    public class StaffSecurityTests
    {
        private static ClaimsPrincipal Staff(bool twoFactor, string role = null, params string[] permissions)
        {
            var id = new ClaimsIdentity("test");
            if (role != null) id.AddClaim(new Claim(ClaimTypes.Role, role));
            foreach (var p in permissions) id.AddClaim(new Claim(CustomClaimTypes.Permission, p));
            if (twoFactor) id.AddClaim(new Claim(TwoFactorRules.EnabledClaim, "on"));
            return new ClaimsPrincipal(id);
        }

        [Fact]
        public void Admins_and_staff_who_approve_lock_or_correct_must_use_two_step_sign_in()
        {
            Assert.True(TwoFactorRules.IsRequiredFor(Staff(false, Permissions.AdminRole)));
            Assert.True(TwoFactorRules.IsRequiredFor(Staff(false, null, Permissions.ApproveResults)));
            Assert.True(TwoFactorRules.IsRequiredFor(Staff(false, null, Permissions.LockResults)));
            Assert.True(TwoFactorRules.IsRequiredFor(Staff(false, null, Permissions.CorrectResults)));
            Assert.False(TwoFactorRules.IsRequiredFor(Staff(false, null, Permissions.EnterResults, Permissions.VerifyResults)));
            Assert.False(TwoFactorRules.IsRequiredFor(new ClaimsPrincipal(new ClaimsIdentity())));
        }

        private static async Task<HttpContext> Run(ClaimsPrincipal user, string method, string path, bool required = true)
        {
            var context = new DefaultHttpContext { User = user };
            context.Request.Method = method;
            context.Request.Path = path;
            var reached = false;
            var middleware = new TwoFactorEnrollmentMiddleware(_ => { reached = true; return Task.CompletedTask; }, new StaffSecurityOptions { RequireTwoFactor = required });
            await middleware.InvokeAsync(context);
            context.Items["reached"] = reached;
            return context;
        }

        [Fact]
        public async Task Until_it_is_set_up_only_the_set_up_page_and_signing_out_are_open()
        {
            var approver = Staff(false, null, Permissions.ApproveResults);
            var page = await Run(approver, "GET", "/ResultSheets");
            Assert.False((bool)page.Items["reached"]);
            Assert.StartsWith(TwoFactorEnrollmentMiddleware.SetupPath, page.Response.Headers.Location.ToString());

            var post = await Run(approver, "POST", "/ResultSheets/Approve");
            Assert.Equal(StatusCodes.Status403Forbidden, post.Response.StatusCode);
            Assert.False((bool)post.Items["reached"]);

            Assert.True((bool)(await Run(approver, "GET", TwoFactorEnrollmentMiddleware.SetupPath)).Items["reached"]);
            Assert.True((bool)(await Run(approver, "POST", "/Identity/Account/Logout")).Items["reached"]);

            // Set up, not required, or switched off in configuration: no detour.
            Assert.True((bool)(await Run(Staff(true, null, Permissions.ApproveResults), "GET", "/ResultSheets")).Items["reached"]);
            Assert.True((bool)(await Run(Staff(false, null, Permissions.EnterResults), "GET", "/ResultSheets")).Items["reached"]);
            Assert.True((bool)(await Run(approver, "GET", "/ResultSheets", required: false)).Items["reached"]);
        }
    }
}
