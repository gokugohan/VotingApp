using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Abstractions;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Elections.Rules;

namespace VotingApp.Application.Elections
{
    public sealed record ContestantTotal(Guid ContestantId, string Name, string Acronym, long Votes, decimal PercentOfValid, int? Seats,
        bool IsCoalition = false, IReadOnlyList<string> Members = null, string FullName = null);

    public sealed record RoundSummary(
        Guid RoundId,
        Guid ElectionId,
        string ElectionName,
        ElectionType Type,
        int RoundNumber,
        ElectionStatus RoundStatus,
        ResultSheetStatus MinimumSheetStatus,
        int PollingStations,
        int SheetsCounted,
        IReadOnlyDictionary<string, int> SheetsByStatus,
        long ValidVotes,
        long BlankVotes,
        long InvalidVotes,
        IReadOnlyList<ContestantTotal> Contestants,
        PresidentialResult Presidential,
        ParliamentaryResult Parliamentary,
        DateTime GeneratedAtUtc,
        ImportedFigures Imported = null)
    {
        public decimal ReportingPercent => PollingStations == 0 ? 0 : Math.Round(SheetsCounted * 100m / PollingStations, 1);

        /// <summary>Historical results imported from a published source, not counted from result sheets here.</summary>
        public bool IsImported => Imported != null;
    }

    /// <summary>
    /// National figures of an imported round as the source published them, with the source. Null means not
    /// published. <see cref="BlankOrInvalid"/> is set when blank and invalid votes were published together.
    /// </summary>
    public sealed record ImportedFigures(
        string SourceName, string SourceUrl, string SourceNote, DateTime VotingDate,
        int? RegisteredVoters, int? VotesCast, int? BlankOrInvalid, int? Rejected, int? Abandoned,
        int? PollingCentres, int? PollingStations,
        /// <summary>Most detailed level published: National, or Municipality (municipalities and countries abroad).</summary>
        ReportingUnitKind DetailLevel)
    {
        public decimal? TurnoutPercent => RegisteredVoters > 0 && VotesCast.HasValue
            ? Math.Round(VotesCast.Value * 100m / RegisteredVoters.Value, 2) : null;
    }

    /// <summary>
    /// Aggregates result sheets of a round and applies the election's rules. Results are cached
    /// briefly so a busy public dashboard does not re-aggregate on every request; workflow changes
    /// that affect counted sheets invalidate the cache.
    /// </summary>
    public class ElectionResultsService
    {
        private readonly IAppDbContext db;
        private readonly RoundResultsCache cache;
        private readonly PresidentialResultCalculator presidential;
        private readonly ParliamentarySeatAllocator parliamentary;
        private readonly StationRosterService rosters;

        public ElectionResultsService(IAppDbContext db, RoundResultsCache cache,
            PresidentialResultCalculator presidential, ParliamentarySeatAllocator parliamentary, StationRosterService rosters)
        {
            this.rosters = rosters;
            this.db = db;
            this.cache = cache;
            this.presidential = presidential;
            this.parliamentary = parliamentary;
        }

        /// <summary>Marks everything cached for the round stale (summary, breakdowns, station lists, CSV).</summary>
        public void Invalidate(Guid roundId) => cache.Invalidate(roundId);

        /// <summary>
        /// Summary counting sheets at or beyond <paramref name="minimumStatus"/>
        /// (Approved = provisional official count; Entered = everything received so far). Annulled sheets never count.
        /// </summary>
        public async Task<RoundSummary> GetSummaryAsync(Guid roundId, ResultSheetStatus minimumStatus = ResultSheetStatus.Approved, CancellationToken ct = default)
        {
            // Built with CancellationToken.None: the result is shared with other waiting requests.
            return await cache.GetOrBuildAsync(roundId, "summary:" + minimumStatus,
                () => BuildAsync(roundId, minimumStatus, CancellationToken.None));
        }

        private async Task<RoundSummary> BuildAsync(Guid roundId, ResultSheetStatus minimumStatus, CancellationToken ct)
        {
            var round = await db.ElectionRounds.AsNoTracking()
                .Include(r => r.Election)
                .Include(r => r.Contestants).ThenInclude(rc => rc.Contestant).ThenInclude(c => c.Members).ThenInclude(m => m.Party)
                .Include(r => r.Contestants).ThenInclude(rc => rc.Contestant).ThenInclude(c => c.Party)
                .FirstOrDefaultAsync(r => r.Id == roundId, ct);
            if (round == null) return null;
            if (round.Source == ResultsSource.Imported) return await BuildImportedAsync(round, minimumStatus, ct);

            var byStatus = await db.ResultSheets.AsNoTracking()
                .Where(s => s.ElectionRoundId == roundId)
                .GroupBy(s => s.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync(ct);

            var counted = db.ResultSheets.AsNoTracking().Where(s => s.ElectionRoundId == roundId && s.Status >= minimumStatus && s.AnnulledAt == null);
            var sheetsCounted = await counted.CountAsync(ct);
            var blank = await counted.SumAsync(s => (long)s.BlankVotes, ct);
            var invalid = await counted.SumAsync(s => (long)s.InvalidVotes, ct);

            var votes = await db.ResultSheetEntries.AsNoTracking()
                .Where(e => e.ResultSheet.ElectionRoundId == roundId && e.ResultSheet.Status >= minimumStatus && e.ResultSheet.AnnulledAt == null)
                .GroupBy(e => e.ContestantId)
                .Select(g => new { ContestantId = g.Key, Votes = g.Sum(e => (long)e.Votes) })
                .ToDictionaryAsync(x => x.ContestantId, x => x.Votes, ct);

            var ballot = round.Contestants.OrderBy(rc => rc.BallotPosition).Select(rc => rc.Contestant).ToList();
            return Summarize(round, minimumStatus, (await rosters.GetForRoundAsync(roundId, ct)).Stations.Count, sheetsCounted,
                byStatus.ToDictionary(x => x.Status.ToString(), x => x.Count), ballot, votes, blank, invalid, null);
        }

        /// <summary>
        /// An imported round: the published unit results. Votes are summed over municipalities and countries
        /// abroad where those were published, otherwise taken from the national figures.
        /// </summary>
        private async Task<RoundSummary> BuildImportedAsync(ElectionRound round, ResultSheetStatus minimumStatus, CancellationToken ct)
        {
            var units = await db.ImportedResults.AsNoTracking().Include(u => u.Entries)
                .Where(u => u.ElectionRoundId == round.Id).ToListAsync(ct);
            var national = units.FirstOrDefault(u => u.Kind == ReportingUnitKind.National);
            var detail = units.Where(u => u.Kind != ReportingUnitKind.National).ToList();
            var source = detail.Count > 0 ? detail : units.Where(u => u.Kind == ReportingUnitKind.National).ToList();

            var votes = source.SelectMany(u => u.Entries).GroupBy(e => e.ContestantId)
                .ToDictionary(g => g.Key, g => g.Sum(e => (long)e.Votes));
            long Sum(Func<ImportedResult, int?> field) => national != null && field(national).HasValue
                ? field(national).Value : source.Sum(u => (long)(field(u) ?? 0));

            var figures = new ImportedFigures(round.SourceName, round.SourceUrl, round.SourceNote, round.VotingDate,
                national?.RegisteredVoters, national?.VotesCast, national?.BlankOrInvalidVotes, national?.RejectedVotes,
                national?.AbandonedVotes, national?.PollingCentres, national?.PollingStations,
                detail.Count > 0 ? ReportingUnitKind.Municipality : ReportingUnitKind.National);

            // Every published unit is complete: report as all units counted.
            var ballot = round.Contestants.OrderBy(rc => rc.BallotPosition).Select(rc => rc.Contestant).ToList();
            return Summarize(round, minimumStatus, source.Count, source.Count, new Dictionary<string, int>(), ballot, votes,
                Sum(u => u.BlankVotes), Sum(u => u.InvalidVotes), figures);
        }

        private RoundSummary Summarize(ElectionRound round, ResultSheetStatus minimumStatus, int stations, int sheetsCounted,
            IReadOnlyDictionary<string, int> byStatus, IReadOnlyList<Contestant> ballot, IReadOnlyDictionary<Guid, long> votes,
            long blank, long invalid, ImportedFigures imported)
        {
            var contestantVotes = ballot.Select(c => new ContestantVotes(c.Id, votes.TryGetValue(c.Id, out var v) ? v : 0)).ToList();
            long valid = contestantVotes.Sum(v => v.Votes);

            PresidentialResult presidentialResult = null;
            ParliamentaryResult parliamentaryResult = null;
            if (round.Election.Type == ElectionType.Presidential)
            {
                presidentialResult = presidential.Calculate(contestantVotes, isRunoffRound: round.Number > 1);
            }
            else
            {
                parliamentaryResult = parliamentary.Allocate(contestantVotes,
                    round.Election.TotalSeats ?? ParliamentarySeatAllocator.DefaultSeats,
                    round.Election.ThresholdPercent ?? ParliamentarySeatAllocator.DefaultThresholdPercent);
            }

            var seats = parliamentaryResult?.Parties.ToDictionary(p => p.ContestantId, p => p.Seats);
            var contestants = ballot
                .Select(c =>
                {
                    var v = votes.TryGetValue(c.Id, out var n) ? n : 0;
                    return new ContestantTotal(c.Id, c.Name, c.Acronym, v,
                        valid == 0 ? 0 : Math.Round(v * 100m / valid, 2),
                        seats != null && seats.TryGetValue(c.Id, out var s) ? s : (int?)null,
                        c.Type == ContestantType.Coalition,
                        c.Members.OrderBy(m => m.Order).Select(m => string.IsNullOrEmpty(m.Party.Acronym) ? m.Party.Name : m.Party.Acronym).ToList(),
                        // The registry's full name, when the ballot shows only an acronym.
                        c.Party != null && !string.Equals(c.Party.Name, c.Name, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(c.Party.Name, c.Party.Acronym, StringComparison.OrdinalIgnoreCase) ? c.Party.Name : null);
                })
                .OrderByDescending(c => c.Votes).ThenBy(c => c.Name)
                .ToList();

            return new RoundSummary(
                round.Id, round.ElectionId, round.Election.Name, round.Election.Type, round.Number, round.Status, minimumStatus,
                stations, sheetsCounted, byStatus,
                valid, blank, invalid,
                contestants, presidentialResult, parliamentaryResult, DateTime.UtcNow, imported);
        }
    }
}
