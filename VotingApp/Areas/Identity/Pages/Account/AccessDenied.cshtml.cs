using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace VotingApp.Areas.Identity.Pages.Account
{
    /// <summary>Where sign-in sends someone who lacks the permission for a page: the site's own 403 page, with a 403 status.</summary>
    [AllowAnonymous]
    public class AccessDeniedModel : PageModel
    {
        public void OnGet() => Response.StatusCode = 403;
    }
}
