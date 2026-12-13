using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VotingApp.Application.Elections;
using VotingApp.Domain.Elections;
using VotingApp.ViewModels;
using VotingApp.Web.Ui;

namespace VotingApp.Controllers
{
    /// <summary>
    /// The public live dashboard: one screen for the round being counted, for the public, the media and screens in
    /// tabulation centres. It checks for new results every few seconds (a few bytes each time) and redraws only
    /// when approved results changed. Everything comes from the same cached figures as the results pages.
    /// </summary>
    [AllowAnonymous]
    public class LiveController : BaseController
    {
        private readonly ElectionResultsService results;
        private readonly PublicResultsService publicResults;
        private readonly LiveDashboardOptions options;

        public LiveController(ElectionResultsService results, PublicResultsService publicResults, IOptions<LiveDashboardOptions> options)
        {
            this.results = results;
            this.publicResults = publicResults;
            this.options = options.Value;
        }

        /// <summary>A round's dashboard; by default the round being counted, otherwise the most recent one.</summary>
        public async Task<IActionResult> Index(Guid? roundId)
        {
            var ct = HttpContext.RequestAborted;
            var rounds = await publicResults.ListPublishedRoundsAsync(ct);
            var selected = roundId.HasValue
                ? rounds.FirstOrDefault(r => r.RoundId == roundId)
                : rounds.FirstOrDefault(r => r.Status is ElectionStatus.Counting or ElectionStatus.Provisional) ?? rounds.FirstOrDefault();
            // A round not counted yet has no dashboard: its results page shows the ballot (or 404 if there is no such round).
            if (roundId.HasValue && selected == null) return RedirectToAction("Round", "Results", new { id = roundId });
            if (selected == null) return View((LiveDashboardPage)null);

            var summary = await results.GetSummaryAsync(selected.RoundId, ResultSheetStatus.Approved, ct);
            if (summary == null) return NotFound();
            return View(new LiveDashboardPage
            {
                Summary = summary,
                Breakdown = await publicResults.GetBreakdownAsync(selected.RoundId, ct),
                Signature = await publicResults.GetSignatureAsync(selected.RoundId, ct),
                Rounds = rounds,
                Latest = summary.IsImported ? Array.Empty<LatestReport>() : await publicResults.GetLatestReportsAsync(selected.RoundId, 8, ct),
                RefreshSeconds = options.EffectiveRefreshSeconds,
                Timeline = summary.IsImported ? Array.Empty<ReportingPoint>() : await publicResults.GetReportingTimelineAsync(selected.RoundId, 48, ct),
            });
        }
    }
}
