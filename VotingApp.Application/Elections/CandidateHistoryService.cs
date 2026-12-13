using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Abstractions;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Elections.Rules;
using VotingApp.Domain.Entities;

namespace VotingApp.Application.Elections
{
    /// <summary>How a candidate's election ended (or stands, while counting).</summary>
    public enum CandidateOutcome
    {
        /// <summary>Results are still being counted.</summary>
        Counting,
        /// <summary>Elected, in the first round or the runoff.</summary>
        Elected,
        /// <summary>Among the two leading candidates; the second round has not been counted yet.</summary>
        Runoff,
        /// <summary>Took part in the second round and lost it.</summary>
        LostRunoff,
        /// <summary>Not elected and not in a second round.</summary>
        NotElected,
        /// <summary>On the ballot of an election that has not been voted on yet.</summary>
        Upcoming,
    }

    /// <summary>One round a candidate stood in: votes, share of valid votes and place.</summary>
    public sealed record CandidateRoundResult(Guid RoundId, int RoundNumber, DateTime VotingDate, long Votes, decimal PercentOfValid, int Place);

    /// <summary>A candidate on the ballot of one presidential election, linked to their profile when there is one.</summary>
    public sealed record CandidateEntry(
        Guid ContestantId, string NameOnBallot, Candidate Profile,
        IReadOnlyList<CandidateRoundResult> Rounds, CandidateOutcome Outcome, string Note = null)
    {
        public CandidateRoundResult FirstRound => Rounds.FirstOrDefault(r => r.RoundNumber == 1);
        public CandidateRoundResult SecondRound => Rounds.FirstOrDefault(r => r.RoundNumber == 2);
    }

    /// <summary>
    /// A presidential election with the term it elects for and everyone on its ballot, by first-round place;
    /// before voting (<see cref="IsUpcoming"/>), in ballot order with no figures.
    /// </summary>
    public sealed record PresidentialElectionCandidates(
        Guid ElectionId, string ElectionName, DateTime ElectionDate, int TermStartYear, int TermEndYear,
        bool IsImported, bool IsFinal, decimal ReportingPercent, Guid FirstRoundId, IReadOnlyList<CandidateEntry> Candidates,
        bool IsUpcoming = false);

    /// <summary>A candidate profile with every presidential election the person stood in, newest first.</summary>
    public sealed record CandidateRecord(PresidentialElectionCandidates Election, CandidateEntry Entry);

    /// <summary>
    /// Who stood in which presidential election, for which term, and how it ended: built from the ballots and the
    /// published results (approved sheets, or the imported figures of past elections).
    /// </summary>
    public class CandidateHistoryService
    {
        /// <summary>The President of the Republic is elected for five years (Constitution, art. 75).</summary>
        public const int TermYears = 5;

        private readonly IAppDbContext db;
        private readonly ElectionResultsService results;

        public CandidateHistoryService(IAppDbContext db, ElectionResultsService results)
        {
            this.db = db;
            this.results = results;
        }

        /// <summary>
        /// Every presidential election with a ballot, newest first: counted ones with their results, and ones not yet
        /// voted on with their ballot only.
        /// </summary>
        public async Task<List<PresidentialElectionCandidates>> GetElectionsAsync(CancellationToken ct = default)
        {
            var rounds = await db.ElectionRounds.AsNoTracking()
                .Where(r => r.Election.Type == ElectionType.Presidential)
                .Select(r => new { r.Id, r.ElectionId, r.Number, r.VotingDate, r.Status, r.Election.Name, r.Election.ElectionDate, Imported = r.Election.ImportKey != null })
                .ToListAsync(ct);

            var ballot = await db.RoundContestants.AsNoTracking()
                .Where(rc => rc.ElectionRound.Election.Type == ElectionType.Presidential)
                .Select(rc => new { rc.ElectionRoundId, rc.ContestantId, rc.BallotPosition, rc.Contestant.Name, rc.Contestant.CandidateId, rc.Contestant.Description })
                .ToListAsync(ct);

            var profileIds = ballot.Where(b => b.CandidateId != null).Select(b => b.CandidateId.Value).Distinct().ToList();
            var profiles = await db.Candidates.AsNoTracking().Where(c => profileIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);

            var elections = new List<PresidentialElectionCandidates>();
            foreach (var election in rounds.GroupBy(r => r.ElectionId))
            {
                var ordered = election.OrderBy(r => r.Number).ToList();
                if (ordered[0].Status < ElectionStatus.Counting)
                {
                    // Not voted on yet: the ballot in its order, no figures. An election with an empty ballot is not listed.
                    var upcoming = ballot.Where(b => b.ElectionRoundId == ordered[0].Id).OrderBy(b => b.BallotPosition)
                        .Select(b => new CandidateEntry(b.ContestantId, b.Name,
                            b.CandidateId != null && profiles.TryGetValue(b.CandidateId.Value, out var pr) ? pr : null,
                            Array.Empty<CandidateRoundResult>(), CandidateOutcome.Upcoming, b.Description))
                        .ToList();
                    if (upcoming.Count == 0) continue;
                    var e0 = ordered[0];
                    elections.Add(new PresidentialElectionCandidates(e0.ElectionId, e0.Name, e0.ElectionDate, e0.ElectionDate.Year, e0.ElectionDate.Year + TermYears,
                        false, false, 0, e0.Id, upcoming, IsUpcoming: true));
                    continue;
                }
                ordered = ordered.Where(r => r.Status >= ElectionStatus.Counting).ToList();
                var summaries = new Dictionary<Guid, RoundSummary>();
                foreach (var round in ordered)
                {
                    var summary = await results.GetSummaryAsync(round.Id, ResultSheetStatus.Approved, ct);
                    if (summary != null) summaries[round.Id] = summary;
                }
                var first = ordered[0];
                var last = ordered[^1];
                if (!summaries.TryGetValue(first.Id, out var firstSummary)) continue;
                summaries.TryGetValue(last.Id, out var lastSummary);
                var final = lastSummary != null && (lastSummary.IsImported || lastSummary.RoundStatus == ElectionStatus.Certified);

                var entries = new List<CandidateEntry>();
                foreach (var onBallot in ballot.Where(b => b.ElectionRoundId == first.Id))
                {
                    var roundResults = new List<CandidateRoundResult>();
                    foreach (var round in ordered)
                    {
                        if (!summaries.TryGetValue(round.Id, out var s) || ballot.All(b => b.ElectionRoundId != round.Id || b.ContestantId != onBallot.ContestantId)) continue;
                        var standing = s.Presidential?.Standings.FirstOrDefault(p => p.ContestantId == onBallot.ContestantId);
                        if (standing != null)
                            roundResults.Add(new CandidateRoundResult(round.Id, round.Number, round.VotingDate, standing.Votes, standing.PercentOfValid, standing.Rank));
                    }
                    var profile = onBallot.CandidateId != null && profiles.TryGetValue(onBallot.CandidateId.Value, out var p) ? p : null;
                    entries.Add(new CandidateEntry(onBallot.ContestantId, onBallot.Name, profile, roundResults,
                        OutcomeOf(onBallot.ContestantId, ordered.Count, summaries.GetValueOrDefault(last.Id), final, ballot.Any(b => b.ElectionRoundId == last.Id && b.ContestantId == onBallot.ContestantId))));
                }

                elections.Add(new PresidentialElectionCandidates(
                    first.ElectionId, first.Name, first.ElectionDate, first.ElectionDate.Year, first.ElectionDate.Year + TermYears,
                    first.Imported, final, (lastSummary ?? firstSummary).ReportingPercent, first.Id,
                    entries.OrderBy(e => e.FirstRound?.Place ?? int.MaxValue).ThenBy(e => e.NameOnBallot).ToList()));
            }
            return elections.OrderByDescending(e => e.ElectionDate).ToList();
        }

        /// <summary>The presidential elections a profile stood in, newest first.</summary>
        public async Task<List<CandidateRecord>> GetRecordAsync(Guid candidateId, CancellationToken ct = default) =>
            (await GetElectionsAsync(ct))
                .SelectMany(e => e.Candidates.Where(c => c.Profile?.Id == candidateId).Select(c => new CandidateRecord(e, c)))
                .ToList();

        private static CandidateOutcome OutcomeOf(Guid contestantId, int rounds, RoundSummary last, bool final, bool inLastRound)
        {
            if (last?.Presidential == null) return CandidateOutcome.Counting;
            var result = last.Presidential;
            if (!inLastRound) return rounds > 1 ? CandidateOutcome.NotElected : final ? CandidateOutcome.NotElected : CandidateOutcome.Counting;
            if (!final) return CandidateOutcome.Counting;
            if (result.WinnerId == contestantId) return CandidateOutcome.Elected;
            if (rounds > 1) return CandidateOutcome.LostRunoff;
            if (result.Outcome == PresidentialOutcome.Runoff && result.RunoffContestantIds.Contains(contestantId)) return CandidateOutcome.Runoff;
            return CandidateOutcome.NotElected;
        }
    }
}
