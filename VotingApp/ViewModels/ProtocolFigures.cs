using System.Collections.Generic;
using System.Linq;
using VotingApp.Application.Elections;
using VotingApp.Domain.Elections;

namespace VotingApp.ViewModels
{
    /// <summary>The figures of one result sheet, in the order of the paper sheet, for the review and public pages.</summary>
    public sealed record ProtocolFigures(
        int? RegisteredVoters,
        int? BallotsReceived,
        int? BallotsUsed,
        int? BallotsSpoiled,
        int? BallotsUnused,
        IReadOnlyList<(string Name, string Acronym, int Votes)> Votes,
        int BlankVotes,
        int InvalidVotes)
    {
        public int ValidVotes => Votes.Sum(v => v.Votes);
        public int TotalVotes => ValidVotes + BlankVotes + InvalidVotes;

        public static ProtocolFigures From(ResultSheet sheet, IEnumerable<Contestant> ballot) => new(
            sheet.RegisteredVoters, sheet.BallotsReceived, sheet.BallotsUsed, sheet.BallotsSpoiled, sheet.BallotsUnused,
            ballot.Select(c => (c.Name, c.Acronym, sheet.Entries.FirstOrDefault(e => e.ContestantId == c.Id)?.Votes ?? 0)).ToList(),
            sheet.BlankVotes, sheet.InvalidVotes);

        public static ProtocolFigures From(StationProtocol p) => new(
            p.RegisteredVoters, p.BallotsReceived, p.BallotsUsed, p.BallotsSpoiled, p.BallotsUnused,
            p.Votes.Select(v => (v.Contestant.Name, v.Contestant.Acronym, v.Votes)).ToList(),
            p.BlankVotes ?? 0, p.InvalidVotes ?? 0);
    }
}
