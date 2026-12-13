using System.Collections.Generic;
using VotingApp.Application.Elections;
using VotingApp.Domain.Elections;
using VotingApp.Models;

namespace VotingApp.ViewModels
{
    public class LiveDashboardPage
    {
        public RoundSummary Summary { get; set; }
        public RoundBreakdown Breakdown { get; set; }
        public string Signature { get; set; }
        public IReadOnlyList<PublishedRound> Rounds { get; set; }
        public IReadOnlyList<LatestReport> Latest { get; set; }
        public int RefreshSeconds { get; set; }
        public IReadOnlyList<ReportingPoint> Timeline { get; set; }

        /// <summary>For the shared map partial (leader by municipality).</summary>
        public RoundResultsPage Map => new() { Summary = Summary, Breakdown = Breakdown, Signature = Signature };

        /// <summary>Whether results were published below the national level (a map has something to show).</summary>
        public bool HasMap => Summary.Imported == null || Summary.Imported.DetailLevel != ReportingUnitKind.National;

        /// <summary>Counting is under way: results can still change, so the page keeps checking.</summary>
        public bool IsLive => !Summary.IsImported && Summary.RoundStatus is ElectionStatus.Counting or ElectionStatus.Provisional;
    }
}
