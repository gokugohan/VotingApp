using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QRCoder;
using VotingApp.Infrastructure.Identity;
using VotingApp.Web.Security;

namespace VotingApp.Areas.Identity.Pages.Account.Manage
{
    /// <summary>
    /// Setting up an authenticator app: scan the QR code (or type the key), then confirm with a code from the app.
    /// Required for administrators and for staff who approve, lock or correct sheets.
    /// </summary>
    public class EnableAuthenticatorModel : PageModel
    {
        private readonly UserManager<AppUser> users;
        private readonly SignInManager<AppUser> signIn;
        private readonly IWebHostEnvironment environment;
        private readonly ILogger<EnableAuthenticatorModel> logger;

        public EnableAuthenticatorModel(UserManager<AppUser> users, SignInManager<AppUser> signIn, IWebHostEnvironment environment, ILogger<EnableAuthenticatorModel> logger)
        {
            this.users = users;
            this.signIn = signIn;
            this.environment = environment;
            this.logger = logger;
        }

        /// <summary>The key in groups of four, for typing into the app.</summary>
        public string SharedKey { get; private set; }

        /// <summary>The QR code of the otpauth link, as SVG markup made on the server.</summary>
        public string QrSvg { get; private set; }

        /// <summary>The user's role requires two-step sign-in and it is not on yet.</summary>
        public bool Required { get; private set; }

        [BindProperty]
        [Required]
        [StringLength(7, MinimumLength = 6)]
        [DataType(DataType.Text)]
        [Display(Name = "Code from the app")]
        public string Code { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            var user = await users.GetUserAsync(User);
            if (user == null) return NotFound();
            // Already on: changing phones goes through "Set up a new phone", which makes a new key.
            if (user.TwoFactorEnabled) return RedirectToPage("./TwoFactor");
            await LoadAsync(user);
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var user = await users.GetUserAsync(User);
            if (user == null) return NotFound();
            if (user.TwoFactorEnabled) return RedirectToPage("./TwoFactor");
            if (!ModelState.IsValid)
            {
                await LoadAsync(user);
                return Page();
            }

            var code = Code.Replace(" ", string.Empty).Replace("-", string.Empty);
            if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
            {
                ModelState.AddModelError(nameof(Code), "That code is not right. Check the phone's time is set automatically and try the newest code.");
                await LoadAsync(user);
                return Page();
            }

            await users.SetTwoFactorEnabledAsync(user, true);
            logger.LogInformation("User turned on two-step sign-in.");
            if (await users.CountRecoveryCodesAsync(user) == 0)
            {
                TempData[TwoFactorModel.RecoveryCodesKey] = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10)).ToArray();
            }
            // Re-issue the sign-in so it carries the two-step claim at once.
            await signIn.RefreshSignInAsync(user);
            TempData["StatusMessage"] = "Two-step sign-in is on.";
            return RedirectToPage("./TwoFactor");
        }

        private async Task LoadAsync(AppUser user)
        {
            Required = TwoFactorRules.IsRequiredFor(User) && !user.TwoFactorEnabled;
            var key = await users.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(key))
            {
                await users.ResetAuthenticatorKeyAsync(user);
                key = await users.GetAuthenticatorKeyAsync(user);
            }
            SharedKey = string.Join(" ", Enumerable.Range(0, (key.Length + 3) / 4).Select(i => key.Substring(i * 4, Math.Min(4, key.Length - i * 4)))).ToLowerInvariant();

            // The name the app shows; test servers are marked so their codes are not mixed up with the real one.
            var issuer = environment.IsProduction() ? "Election Results TL" : "Election Results TL (test)";
            var uri = $"otpauth://totp/{UrlEncoder.Default.Encode(issuer)}:{UrlEncoder.Default.Encode(user.Email)}?secret={key}&issuer={UrlEncoder.Default.Encode(issuer)}&digits=6";
            using var data = new QRCodeGenerator().CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
            QrSvg = new SvgQRCode(data).GetGraphic(new System.Drawing.Size(208, 208), "#000000", "#ffffff", drawQuietZones: true, sizingMode: SvgQRCode.SizingMode.ViewBoxAttribute);
        }
    }
}
