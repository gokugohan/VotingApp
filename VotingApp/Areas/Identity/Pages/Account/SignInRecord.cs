using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using VotingApp.Infrastructure.Identity;

namespace VotingApp.Areas.Identity.Pages.Account
{
    /// <summary>Records a completed sign-in on the account (time and address), shown to administrators.</summary>
    internal static class SignInRecord
    {
        public static async Task SaveAsync(UserManager<AppUser> users, AppUser user, HttpContext context)
        {
            user.LastLoginDateUtc = DateTime.UtcNow;
            user.LastLoginIPAddress = context.Connection.RemoteIpAddress?.ToString();
            await users.UpdateAsync(user);
        }
    }
}
