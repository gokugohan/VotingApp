using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Security;
using VotingApp.Application.Elections;
using VotingApp.Application.Geography;
using VotingApp.Infrastructure.Identity;
using VotingApp.ViewModels;

namespace VotingApp.Controllers
{
    public sealed record RolePermissionsRow(IdentityRole Role, HashSet<string> Permissions);

    /// <summary>User accounts (list, one page per user), roles and role permissions. Admins only.</summary>
    [Authorize(Roles = Permissions.AdminRole)]
    public class AdminController : BaseController
    {
        private const int PageSize = 50;
        private const string UserAction = "User";
        private readonly UserManager<AppUser> users;
        private readonly RoleManager<IdentityRole> roles;
        private readonly UserScopeService scopes;
        private readonly AreaService areas;

        public AdminController(UserManager<AppUser> users, RoleManager<IdentityRole> roles, UserScopeService scopes, AreaService areas)
        {
            this.users = users;
            this.roles = roles;
            this.scopes = scopes;
            this.areas = areas;
        }

        /// <summary>Accounts, searchable by e-mail or name and filtered by role, municipality and status; 50 a page.</summary>
        public async Task<IActionResult> Users(string q, string role, string municipality, string status, int page = 1)
        {
            var ct = HttpContext.RequestAborted;
            var allRoles = await roles.Roles.AsNoTracking().OrderBy(r => r.Name).Select(r => r.Name).ToListAsync(ct);
            var rolesByUser = new Dictionary<string, List<string>>();
            foreach (var name in allRoles)
            {
                foreach (var member in await users.GetUsersInRoleAsync(name))
                {
                    if (!rolesByUser.TryGetValue(member.Id, out var list)) rolesByUser[member.Id] = list = new List<string>();
                    list.Add(name);
                }
            }
            var assignments = await scopes.GetAllAssignmentsAsync(ct);
            var municipalities = await areas.GetMunicipalitiesAsync(ct);
            var now = DateTimeOffset.UtcNow;

            var rows = (await users.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync(ct))
                .Select(u => new UserListRow(u,
                    rolesByUser.TryGetValue(u.Id, out var r) ? r : new List<string>(),
                    assignments.TryGetValue(u.Id, out var m) ? m : new List<string>(),
                    AccountStates.Of(u, now)))
                .ToList();
            var term = q?.Trim();
            var matches = rows
                .Where(r => string.IsNullOrEmpty(term)
                    || (r.User.Email ?? "").Contains(term, StringComparison.CurrentCultureIgnoreCase)
                    || ($"{r.User.FirstName} {r.User.LastName}").Contains(term, StringComparison.CurrentCultureIgnoreCase))
                .Where(r => string.IsNullOrEmpty(role) || (role == "-" ? r.Roles.Count == 0 : r.Roles.Contains(role)))
                .Where(r => string.IsNullOrEmpty(municipality) || (municipality == "-" ? r.MunicipalityIds.Count == 0 : r.MunicipalityIds.Contains(municipality)))
                .Where(r => string.IsNullOrEmpty(status) || r.State.ToString() == status)
                .ToList();
            var pages = Math.Max(1, (matches.Count + PageSize - 1) / PageSize);
            page = Math.Clamp(page, 1, pages);

            return View(new UserListPage
            {
                Rows = matches.Skip((page - 1) * PageSize).Take(PageSize).ToList(),
                Total = matches.Count,
                All = rows.Count,
                Page = page,
                Pages = pages,
                PageSize = PageSize,
                Query = term,
                Role = role,
                Municipality = municipality,
                Status = status,
                AllRoles = allRoles,
                Municipalities = municipalities.ToDictionary(a => a.Id, a => a.Name),
            });
        }

        /// <summary>One account: details, roles, municipalities, access and a temporary password.</summary>
        [ActionName(UserAction)]
        public async Task<IActionResult> UserPage(string id)
        {
            var user = id == null ? null : await users.FindByIdAsync(id);
            if (user == null) return NotFound();
            var ct = HttpContext.RequestAborted;
            var assignments = await scopes.GetAllAssignmentsAsync(ct);
            return View(new UserAdminPage
            {
                User = user,
                Roles = await users.GetRolesAsync(user),
                AllRoles = await roles.Roles.AsNoTracking().OrderBy(r => r.Name).Select(r => r.Name).ToListAsync(ct),
                MunicipalityIds = assignments.TryGetValue(user.Id, out var m) ? m : new List<string>(),
                Municipalities = await areas.GetMunicipalitiesAsync(ct),
                State = AccountStates.Of(user, DateTimeOffset.UtcNow),
                IsSelf = user.Id == users.GetUserId(base.User),
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetUserRoles(string userId, List<string> roleNames)
        {
            var user = await users.FindByIdAsync(userId);
            if (user == null) return NotFound();
            var wanted = (roleNames ?? new List<string>()).ToHashSet();

            if (user.Id == users.GetUserId(base.User) && !wanted.Contains(Permissions.AdminRole))
            {
                Flash("You cannot remove the Admin role from your own account.", error: true);
                return RedirectToAction(UserAction, new { id = userId });
            }

            var current = await users.GetRolesAsync(user);
            var toAdd = wanted.Except(current).Where(r => roles.Roles.Any(x => x.Name == r)).ToList();
            var toRemove = current.Except(wanted).ToList();
            var add = await users.AddToRolesAsync(user, toAdd);
            var remove = await users.RemoveFromRolesAsync(user, toRemove);
            var ok = add.Succeeded && remove.Succeeded;
            // Role changes take effect at the user's next sign-in; refresh the security stamp to force it.
            if (ok) await users.UpdateSecurityStampAsync(user);
            Flash(ok ? $"Roles updated for {user.Email}." : "Could not update roles.", error: !ok);
            return RedirectToAction(UserAction, new { id = userId });
        }

        /// <summary>The municipalities whose result sheets the user may enter, verify or approve.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetMunicipalities(string userId, List<string> municipalityIds)
        {
            var user = await users.FindByIdAsync(userId);
            if (user == null) return NotFound();
            await scopes.SetAssignmentsAsync(userId, municipalityIds, HttpContext.RequestAborted);
            Flash($"Municipalities updated for {user.Email}.");
            return RedirectToAction(UserAction, new { id = userId });
        }

        /// <summary>Disables an account (it cannot sign in, and is signed out everywhere) or enables it again.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetAccess(string userId, bool enabled)
        {
            var user = await users.FindByIdAsync(userId);
            if (user == null) return NotFound();
            if (!enabled && user.Id == users.GetUserId(base.User))
            {
                Flash("You cannot disable your own account.", error: true);
                return RedirectToAction(UserAction, new { id = userId });
            }
            await users.SetLockoutEnabledAsync(user, true);
            await users.SetLockoutEndDateAsync(user, enabled ? null : DateTimeOffset.MaxValue);
            if (enabled) await users.ResetAccessFailedCountAsync(user);
            await users.UpdateSecurityStampAsync(user);
            Flash(enabled ? $"{user.Email} can sign in again." : $"{user.Email} is disabled and has been signed out.");
            return RedirectToAction(UserAction, new { id = userId });
        }

        /// <summary>
        /// A user who lost their phone: turns two-step sign-in off and forgets the app's key. If their role requires it,
        /// they set it up again at their next sign-in. Signs them out everywhere.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetTwoFactor(string userId)
        {
            var user = await users.FindByIdAsync(userId);
            if (user == null) return NotFound();
            await users.SetTwoFactorEnabledAsync(user, false);
            await users.ResetAuthenticatorKeyAsync(user);
            await users.UpdateSecurityStampAsync(user);
            Flash($"Two-step sign-in reset for {user.Email}. They set it up again at their next sign-in.");
            return RedirectToAction(UserAction, new { id = userId });
        }

        /// <summary>Sets a temporary password for the user to change after signing in; signs them out everywhere.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(string userId, string password, string confirm)
        {
            var user = await users.FindByIdAsync(userId);
            if (user == null) return NotFound();
            if (string.IsNullOrEmpty(password) || password != confirm)
            {
                Flash("The two passwords do not match.", error: true);
                return RedirectToAction(UserAction, new { id = userId });
            }
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var result = await users.ResetPasswordAsync(user, token, password);
            if (result.Succeeded) await users.ResetAccessFailedCountAsync(user);
            Flash(result.Succeeded ? $"Temporary password set for {user.Email}. Share it securely; they can change it under My account."
                : string.Join(" ", result.Errors.Select(e => e.Description)), error: !result.Succeeded);
            return RedirectToAction(UserAction, new { id = userId });
        }

        public async Task<IActionResult> Roles()
        {
            var rows = new List<RolePermissionsRow>();
            foreach (var role in await roles.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(HttpContext.RequestAborted))
            {
                var claims = await roles.GetClaimsAsync(role);
                rows.Add(new RolePermissionsRow(role, claims.Where(c => c.Type == CustomClaimTypes.Permission).Select(c => c.Value).ToHashSet()));
            }
            return View(rows);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateRole(string name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || await roles.RoleExistsAsync(name))
            {
                Flash("Enter a new, unique role name.", error: true);
                return RedirectToAction(nameof(Roles));
            }
            var result = await roles.CreateAsync(new IdentityRole(name));
            Flash(result.Succeeded ? $"Role {name} created. Now choose its permissions." : "Could not create the role.", error: !result.Succeeded);
            return RedirectToAction(nameof(Roles));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetRolePermissions(string roleId, List<string> permissions)
        {
            var role = await roles.FindByIdAsync(roleId);
            if (role == null) return NotFound();
            if (role.Name == Permissions.AdminRole)
            {
                Flash("The Admin role always has every permission.", error: true);
                return RedirectToAction(nameof(Roles));
            }

            var wanted = (permissions ?? new List<string>()).Where(Permissions.IsKnown).ToHashSet();
            var claims = (await roles.GetClaimsAsync(role)).Where(c => c.Type == CustomClaimTypes.Permission).ToList();
            foreach (var claim in claims.Where(c => !wanted.Contains(c.Value)))
            {
                await roles.RemoveClaimAsync(role, claim);
            }
            foreach (var permission in wanted.Except(claims.Select(c => c.Value)))
            {
                await roles.AddClaimAsync(role, new Claim(CustomClaimTypes.Permission, permission));
            }
            Flash($"Permissions saved for {role.Name}.");
            return RedirectToAction(nameof(Roles));
        }
    }
}
