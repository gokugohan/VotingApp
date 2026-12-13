using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using VotingApp.Infrastructure.Identity;

namespace VotingApp.Areas.Identity.Pages.Account
{
    /// <summary>Second step of signing in: the 6-digit code from the authenticator app.</summary>
    [AllowAnonymous]
    public class LoginWith2faModel : PageModel
    {
        private readonly SignInManager<AppUser> signIn;
        private readonly UserManager<AppUser> users;
        private readonly ILogger<LoginWith2faModel> logger;

        public LoginWith2faModel(SignInManager<AppUser> signIn, UserManager<AppUser> users, ILogger<LoginWith2faModel> logger)
        {
            this.signIn = signIn;
            this.users = users;
            this.logger = logger;
        }

        [BindProperty]
        [Required]
        [StringLength(7, MinimumLength = 6)]
        [DataType(DataType.Text)]
        [Display(Name = "Code from the app")]
        public string Code { get; set; }

        public string ReturnUrl { get; set; }

        public async Task<IActionResult> OnGetAsync(string returnUrl = null)
        {
            // Only after the password step.
            if (await signIn.GetTwoFactorAuthenticationUserAsync() == null) return RedirectToPage("./Login");
            ReturnUrl = returnUrl;
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string returnUrl = null)
        {
            ReturnUrl = returnUrl;
            if (!ModelState.IsValid) return Page();
            var user = await signIn.GetTwoFactorAuthenticationUserAsync();
            if (user == null) return RedirectToPage("./Login");

            var code = Code.Replace(" ", string.Empty).Replace("-", string.Empty);
            var result = await signIn.TwoFactorAuthenticatorSignInAsync(code, isPersistent: false, rememberClient: false);
            if (result.Succeeded)
            {
                await SignInRecord.SaveAsync(users, user, HttpContext);
                logger.LogInformation("User signed in with two-step sign-in.");
                return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/"));
            }
            if (result.IsLockedOut) return RedirectToPage("./Lockout");
            ModelState.AddModelError(nameof(Code), "That code is not right. Check the app shows this service and try the newest code.");
            return Page();
        }
    }
}
