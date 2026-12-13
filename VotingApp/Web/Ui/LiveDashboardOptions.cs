using System;

namespace VotingApp.Web.Ui
{
    /// <summary>The public live dashboard (section "LiveDashboard").</summary>
    public class LiveDashboardOptions
    {
        public const string Section = "LiveDashboard";

        /// <summary>
        /// How often an open dashboard checks for new results, in seconds (5 to 120). Each check fetches a few bytes;
        /// the page is reloaded only when results changed.
        /// </summary>
        public int RefreshSeconds { get; set; } = 10;

        public int EffectiveRefreshSeconds => Math.Clamp(RefreshSeconds, 5, 120);
    }
}
