using System;
using VotingApp.Infrastructure.Identity;
using VotingApp.ViewModels;

namespace VotingApp.Tests
{
    public class UserAccountStateTests
    {
        [Fact]
        public void An_account_is_active_locked_for_a_while_or_disabled()
        {
            var now = new DateTimeOffset(2027, 3, 20, 8, 0, 0, TimeSpan.Zero);
            Assert.Equal(UserAccountState.Active, AccountStates.Of(new AppUser(), now));
            Assert.Equal(UserAccountState.Active, AccountStates.Of(new AppUser { LockoutEnd = now.AddMinutes(-1) }, now));
            Assert.Equal(UserAccountState.Locked, AccountStates.Of(new AppUser { LockoutEnd = now.AddMinutes(15) }, now));
            Assert.Equal(UserAccountState.Disabled, AccountStates.Of(new AppUser { LockoutEnd = DateTimeOffset.MaxValue }, now));
        }
    }
}
