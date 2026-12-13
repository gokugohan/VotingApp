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
    /// <summary>Second step of signing in without the phone: one of the recovery codes (each works once).</summary>
    [AllowAnonymous]
    public class LoginWithRecoveryCodeModel : PageModel
    {
        private readonly SignInManager<AppUser> signIn;
        private readonly UserManager<AppUser> users;
        private readonly ILogger<LoginWithRecoveryCodeModel> logger;

        public LoginWithRecoveryCodeModel(SignInManager<AppUser> signIn, UserManager<AppUser> users, ILogger<LoginWithRecoveryCodeModel> logger)
        {
            this.signIn = signIn;
            this.users = users;
            this.logger = logger;
        }

        [BindProperty]
        [Required]
        [DataType(DataType.Text)]
        [Display(Name = "Recovery code")]
        public string RecoveryCode { get; set; }

        public string ReturnUrl { get; set; }

        public async Task<IActionResult> OnGetAsync(string returnUrl = null)
        {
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

            var result = await signIn.TwoFactorRecoveryCodeSignInAsync(RecoveryCode.Replace(" ", string.Empty));
            if (result.Succeeded)
            {
                await SignInRecord.SaveAsync(users, user, HttpContext);
                logger.LogWarning("User signed in with a recovery code.");
                return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/"));
            }
            if (result.IsLockedOut) return RedirectToPage("./Lockout");
            ModelState.AddModelError(nameof(RecoveryCode), "That recovery code is not right, or it has already been used.");
            return Page();
        }
    }
}
