using System;
using System.Collections.Generic;
using VotingApp.Domain.Entities;
using VotingApp.Infrastructure.Identity;

namespace VotingApp.ViewModels
{
    /// <summary>Whether an account can sign in: active, locked for a while after wrong passwords, or disabled by an administrator.</summary>
    public enum UserAccountState { Active, Locked, Disabled }

    public static class AccountStates
    {
        /// <summary>Disabled by an administrator (locked with no end), locked for a while after wrong passwords, or active.</summary>
        public static UserAccountState Of(AppUser user, DateTimeOffset now) =>
            user.LockoutEnd is not { } end || end <= now ? UserAccountState.Active
            : end.Year >= 9999 ? UserAccountState.Disabled
            : UserAccountState.Locked;
    }


    public sealed record UserListRow(AppUser User, IReadOnlyList<string> Roles, IReadOnlyList<string> MunicipalityIds, UserAccountState State);

    public sealed class UserListPage
    {
        public IReadOnlyList<UserListRow> Rows { get; init; }
        public int Total { get; init; }
        public int All { get; init; }
        public int Page { get; init; }
        public int Pages { get; init; }
        public int PageSize { get; init; }
        public string Query { get; init; }
        public string Role { get; init; }
        public string Municipality { get; init; }
        public string Status { get; init; }
        public IReadOnlyList<string> AllRoles { get; init; }
        public IReadOnlyDictionary<string, string> Municipalities { get; init; }
        public bool IsFiltered => !string.IsNullOrEmpty(Query) || !string.IsNullOrEmpty(Role) || !string.IsNullOrEmpty(Municipality) || !string.IsNullOrEmpty(Status);
    }

    public sealed class UserAdminPage
    {
        public AppUser User { get; init; }
        public IList<string> Roles { get; init; }
        public IReadOnlyList<string> AllRoles { get; init; }
        public IReadOnlyCollection<string> MunicipalityIds { get; init; }
        public IReadOnlyList<Area> Municipalities { get; init; }
        public UserAccountState State { get; init; }
        public bool IsSelf { get; init; }
    }
}
