using System.Collections.Generic;
using VotingApp.Application.Elections;

namespace VotingApp.ViewModels
{
    /// <summary>Stations reporting over the count, drawn as one line from 0% to 100% of the round's stations.</summary>
    public sealed record ReportingTimelineModel(IReadOnlyList<ReportingPoint> Points, int TotalStations);
}
