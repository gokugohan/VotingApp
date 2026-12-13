using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using VotingApp.Infrastructure.Identity;
using VotingApp.Web.Security;

namespace VotingApp.Areas.Identity.Pages.Account.Manage
{
    /// <summary>Two-step sign-in on the user's own account: status, recovery codes, a new phone, turning it off.</summary>
    public class TwoFactorModel : PageModel
    {
        public const string RecoveryCodesKey = "RecoveryCodes";

        private readonly UserManager<AppUser> users;
        private readonly SignInManager<AppUser> signIn;
        private readonly ILogger<TwoFactorModel> logger;

        public TwoFactorModel(UserManager<AppUser> users, SignInManager<AppUser> signIn, ILogger<TwoFactorModel> logger)
        {
            this.users = users;
            this.signIn = signIn;
            this.logger = logger;
        }

        public bool IsOn { get; private set; }
        public bool IsRequired { get; private set; }
        public int RecoveryCodesLeft { get; private set; }

        /// <summary>Recovery codes just made: shown once, never stored in readable form.</summary>
        public string[] NewRecoveryCodes { get; private set; }

        [TempData]
        public string StatusMessage { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            var user = await users.GetUserAsync(User);
            if (user == null) return NotFound();
            IsOn = user.TwoFactorEnabled;
            IsRequired = TwoFactorRules.IsRequiredFor(User);
            RecoveryCodesLeft = IsOn ? await users.CountRecoveryCodesAsync(user) : 0;
            NewRecoveryCodes = TempData[RecoveryCodesKey] as string[];
            return Page();
        }

        /// <summary>New recovery codes; the old ones stop working.</summary>
        public async Task<IActionResult> OnPostRecoveryCodesAsync()
        {
            var user = await users.GetUserAsync(User);
            if (user == null) return NotFound();
            if (!user.TwoFactorEnabled) return RedirectToPage();
            TempData[RecoveryCodesKey] = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10)).ToArray();
            StatusMessage = "New recovery codes made. The old ones no longer work.";
            return RedirectToPage();
        }

        /// <summary>A new phone: a new key; the old app stops working until it is set up again.</summary>
        public async Task<IActionResult> OnPostNewPhoneAsync()
        {
            var user = await users.GetUserAsync(User);
            if (user == null) return NotFound();
            await users.SetTwoFactorEnabledAsync(user, false);
            await users.ResetAuthenticatorKeyAsync(user);
            await signIn.RefreshSignInAsync(user);
            logger.LogInformation("User reset their authenticator app.");
            return RedirectToPage("./EnableAuthenticator");
        }

        /// <summary>Turning it off, for accounts whose role does not require it.</summary>
        public async Task<IActionResult> OnPostTurnOffAsync()
        {
            var user = await users.GetUserAsync(User);
            if (user == null) return NotFound();
            if (TwoFactorRules.IsRequiredFor(User))
            {
                StatusMessage = "Error: your role requires two-step sign-in.";
                return RedirectToPage();
            }
            await users.SetTwoFactorEnabledAsync(user, false);
            await signIn.RefreshSignInAsync(user);
            logger.LogInformation("User turned off two-step sign-in.");
            StatusMessage = "Two-step sign-in is off.";
            return RedirectToPage();
        }
    }
}
