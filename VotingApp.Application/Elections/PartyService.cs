using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Abstractions;
using VotingApp.Application.Common;
using VotingApp.Domain.Elections;

namespace VotingApp.Application.Elections
{
    public sealed record PartyInput(string Name, string Acronym, PartyKind Kind, string Notes);

    /// <summary>A registry record; for a coalition, the member parties of the latest election it stood in.</summary>
    public sealed record PartySummary(Party Party, int Elections, IReadOnlyList<MemberParty> Members = null);

    public sealed record MemberParty(Guid PartyId, string Name, string Acronym)
    {
        public string Label => string.IsNullOrEmpty(Acronym) ? Name : Acronym;
    }

    /// <summary>A coalition in one election, with its member parties and where that list comes from.</summary>
    public sealed record CoalitionInElection(
        Guid ElectionId, string ElectionName, DateTime ElectionDate, Guid ContestantId, string CoalitionName, Guid? CoalitionPartyId,
        IReadOnlyList<MemberParty> Members, string Source, string SourceUrl);

    /// <summary>One election a party contested, with its published (approved) result.</summary>
    public sealed record PartyHistoryRow(
        Guid ElectionId, string ElectionName, DateTime ElectionDate, Guid RoundId, ElectionStatus RoundStatus,
        string NameOnBallot, long Votes, decimal PercentOfValid, int? Seats, decimal ReportingPercent);

    /// <summary>
    /// Lasting records of parties and coalitions, so each election's contestant can be linked to the
    /// same party as in earlier elections and results compared over time.
    /// </summary>
    public class PartyService
    {
        private readonly IAppDbContext db;
        private readonly ElectionResultsService results;

        public PartyService(IAppDbContext db, ElectionResultsService results)
        {
            this.db = db;
            this.results = results;
        }

        public async Task<List<PartySummary>> ListAsync(CancellationToken ct = default)
        {
            var parties = await db.Parties.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);
            var counts = await db.Contestants.Where(c => c.PartyId != null)
                .GroupBy(c => c.PartyId)
                .Select(g => new { PartyId = g.Key.Value, Count = g.Select(c => c.ElectionId).Distinct().Count() })
                .ToDictionaryAsync(x => x.PartyId, x => x.Count, ct);
            var members = (await CoalitionsAsync(db.Contestants.Where(c => c.PartyId != null && c.Members.Any()), ct))
                .GroupBy(c => c.CoalitionPartyId.Value)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.ElectionDate).First().Members);
            return parties.Select(p => new PartySummary(p, counts.TryGetValue(p.Id, out var n) ? n : 0,
                members.TryGetValue(p.Id, out var m) ? m : null)).ToList();
        }

        /// <summary>The coalition's member parties in each election it stood in, newest first.</summary>
        public Task<List<CoalitionInElection>> GetMembershipsAsync(Guid coalitionPartyId, CancellationToken ct = default) =>
            CoalitionsAsync(db.Contestants.Where(c => c.PartyId == coalitionPartyId && c.Members.Any()), ct);

        /// <summary>The coalitions this party stood in, newest first.</summary>
        public Task<List<CoalitionInElection>> GetCoalitionsJoinedAsync(Guid partyId, CancellationToken ct = default) =>
            CoalitionsAsync(db.Contestants.Where(c => c.Members.Any(m => m.PartyId == partyId)), ct);

        /// <summary>The member parties of each election's coalition contestants.</summary>
        public async Task<Dictionary<Guid, IReadOnlyList<MemberParty>>> GetMembersByContestantAsync(Guid electionId, CancellationToken ct = default) =>
            (await CoalitionsAsync(db.Contestants.Where(c => c.ElectionId == electionId && c.Members.Any()), ct))
                .ToDictionary(c => c.ContestantId, c => c.Members);

        private async Task<List<CoalitionInElection>> CoalitionsAsync(IQueryable<Contestant> contestants, CancellationToken ct)
        {
            var rows = await contestants.AsNoTracking()
                .Select(c => new
                {
                    c.ElectionId, ElectionName = c.Election.Name, c.Election.ElectionDate, c.Id, c.Name, c.PartyId, c.MembersSource, c.MembersSourceUrl,
                    Members = c.Members.OrderBy(m => m.Order).Select(m => new MemberParty(m.PartyId, m.Party.Name, m.Party.Acronym)).ToList(),
                })
                .ToListAsync(ct);
            return rows.Select(r => new CoalitionInElection(r.ElectionId, r.ElectionName, r.ElectionDate, r.Id, r.Name, r.PartyId,
                    r.Members, r.MembersSource, r.MembersSourceUrl))
                .OrderByDescending(r => r.ElectionDate).ThenBy(r => r.CoalitionName).ToList();
        }

        /// <summary>
        /// Sets the member parties of a coalition on an election's ballot. Members are registry parties, not coalitions;
        /// the list of an imported election is the published one and cannot be changed here.
        /// </summary>
        public async Task<OperationResult> SetMembersAsync(Guid contestantId, IReadOnlyList<Guid> partyIds, CancellationToken ct = default)
        {
            var contestant = await db.Contestants.Include(c => c.Election).Include(c => c.Members)
                .FirstOrDefaultAsync(c => c.Id == contestantId, ct);
            if (contestant == null) return OperationResult.NotFound("Contestant not found.");
            if (contestant.Type != ContestantType.Coalition)
                return OperationResult.Fail(FailureKind.Validation, "Only a coalition has member parties.");
            if (contestant.Election.ImportKey != null)
                return OperationResult.Fail(FailureKind.Validation, "Imported results are read-only.");
            var ids = (partyIds ?? Array.Empty<Guid>()).Distinct().ToList();
            var found = await db.Parties.Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Kind }).ToListAsync(ct);
            if (found.Count != ids.Count) return OperationResult.NotFound("Party not found.");
            if (found.Any(p => p.Kind == PartyKind.Coalition))
                return OperationResult.Fail(FailureKind.Validation, "A coalition's members are parties, not other coalitions.");
            if (contestant.PartyId.HasValue && ids.Contains(contestant.PartyId.Value))
                return OperationResult.Fail(FailureKind.Validation, "A coalition cannot be its own member.");

            db.CoalitionMembers.RemoveRange(contestant.Members);
            var order = 0;
            foreach (var id in ids)
                db.CoalitionMembers.Add(new CoalitionMember { Id = Guid.NewGuid(), ContestantId = contestant.Id, PartyId = id, Order = ++order });
            await db.SaveChangesAsync(ct);
            foreach (var roundId in await db.ElectionRounds.Where(r => r.ElectionId == contestant.ElectionId).Select(r => r.Id).ToListAsync(ct))
                results.Invalidate(roundId);
            return OperationResult.Success();
        }

        public Task<Party> GetAsync(Guid id, CancellationToken ct = default) =>
            db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);

        public async Task<OperationResult<Guid>> CreateAsync(PartyInput input, CancellationToken ct = default)
        {
            var error = await CheckAsync(null, input, ct);
            if (error != null) return OperationResult<Guid>.Fail(FailureKind.Validation, error);
            var party = New(input);
            db.Parties.Add(party);
            await db.SaveChangesAsync(ct);
            return OperationResult<Guid>.Success(party.Id);
        }

        public async Task<OperationResult> UpdateAsync(Guid id, PartyInput input, CancellationToken ct = default)
        {
            var party = await db.Parties.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (party == null) return OperationResult.NotFound("Party not found.");
            var error = await CheckAsync(id, input, ct);
            if (error != null) return OperationResult.Fail(FailureKind.Validation, error);
            party.Name = input.Name.Trim();
            party.Acronym = string.IsNullOrWhiteSpace(input.Acronym) ? null : input.Acronym.Trim();
            party.Kind = input.Kind;
            party.Notes = input.Notes;
            await db.SaveChangesAsync(ct);
            return OperationResult.Success();
        }

        /// <summary>Deletes a party that has never been on a ballot.</summary>
        public async Task<OperationResult> DeleteAsync(Guid id, CancellationToken ct = default)
        {
            var party = await db.Parties.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (party == null) return OperationResult.NotFound("Party not found.");
            if (await db.Contestants.AnyAsync(c => c.PartyId == id, ct))
                return OperationResult.Fail(FailureKind.Conflict, "This party has been on a ballot; its record is kept for the results history.");
            db.Parties.Remove(party);
            await db.SaveChangesAsync(ct);
            return OperationResult.Success();
        }

        /// <summary>
        /// The registry record for a name, matched ignoring case and surrounding spaces; created if missing.
        /// The caller saves the changes.
        /// </summary>
        public async Task<Party> FindOrCreateAsync(string name, string acronym, PartyKind kind, CancellationToken ct = default)
        {
            var normalized = (name ?? string.Empty).Trim();
            var existing = await db.Parties.FirstOrDefaultAsync(p => p.Name.ToUpper() == normalized.ToUpper(), ct);
            if (existing != null) return existing;
            var party = New(new PartyInput(normalized, acronym, kind, null));
            db.Parties.Add(party);
            return party;
        }

        /// <summary>Links (or unlinks) an election's contestant to a party record, e.g. to fix a name spelled differently.</summary>
        public async Task<OperationResult> LinkContestantAsync(Guid contestantId, Guid? partyId, CancellationToken ct = default)
        {
            var contestant = await db.Contestants.Include(c => c.Election).FirstOrDefaultAsync(c => c.Id == contestantId, ct);
            if (contestant == null) return OperationResult.NotFound("Contestant not found.");
            if (contestant.Type == ContestantType.Candidate)
                return OperationResult.Fail(FailureKind.Validation, "Presidential candidates are linked through their candidate profile.");
            if (partyId.HasValue && !await db.Parties.AnyAsync(p => p.Id == partyId, ct))
                return OperationResult.NotFound("Party not found.");
            contestant.PartyId = partyId;
            await db.SaveChangesAsync(ct);
            foreach (var roundId in await db.ElectionRounds.Where(r => r.ElectionId == contestant.ElectionId).Select(r => r.Id).ToListAsync(ct))
            {
                results.Invalidate(roundId);
            }
            return OperationResult.Success();
        }

        /// <summary>Every election the party contested (newest first) with its approved result.</summary>
        public async Task<List<PartyHistoryRow>> GetHistoryAsync(Guid partyId, CancellationToken ct = default)
        {
            var appearances = await db.RoundContestants.AsNoTracking()
                .Where(rc => rc.Contestant.PartyId == partyId && rc.ElectionRound.Status >= ElectionStatus.Counting)
                .Select(rc => new
                {
                    rc.ContestantId,
                    rc.ElectionRoundId,
                    NameOnBallot = rc.Contestant.Name,
                    rc.ElectionRound.ElectionId,
                    ElectionName = rc.ElectionRound.Election.Name,
                    rc.ElectionRound.Election.ElectionDate,
                })
                .ToListAsync(ct);

            var rows = new List<PartyHistoryRow>();
            foreach (var a in appearances)
            {
                var summary = await results.GetSummaryAsync(a.ElectionRoundId, ResultSheetStatus.Approved, ct);
                var mine = summary?.Contestants.FirstOrDefault(c => c.ContestantId == a.ContestantId);
                if (summary == null || mine == null) continue;
                rows.Add(new PartyHistoryRow(a.ElectionId, a.ElectionName, a.ElectionDate, a.ElectionRoundId, summary.RoundStatus,
                    a.NameOnBallot, mine.Votes, mine.PercentOfValid, mine.Seats, summary.ReportingPercent));
            }
            return rows.OrderByDescending(r => r.ElectionDate).ToList();
        }

        private async Task<string> CheckAsync(Guid? id, PartyInput input, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(input.Name)) return "Name is required.";
            var name = input.Name.Trim();
            if (await db.Parties.AnyAsync(p => p.Id != id && p.Name.ToUpper() == name.ToUpper(), ct))
                return "A party with this name already exists.";
            return null;
        }

        private static Party New(PartyInput input) => new()
        {
            Id = Guid.NewGuid(),
            Name = input.Name.Trim(),
            Acronym = string.IsNullOrWhiteSpace(input.Acronym) ? null : input.Acronym.Trim(),
            Kind = input.Kind,
            Notes = input.Notes,
            CreatedAt = DateTime.UtcNow,
        };
    }
}
