using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Abstractions;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Entities;

namespace VotingApp.Application.Elections.Historical
{
    // ---------- Dataset format (Historical/Data/*.json) ----------

    public sealed record HistoricalElection(
        string Key, string Name, ElectionType Type, DateTime Date, int? Seats, decimal? ThresholdPercent,
        IReadOnlyList<HistoricalRound> Rounds);

    public sealed record HistoricalRound(
        int Number, DateTime Date, string SourceName, string SourceUrl, string SourceNote,
        IReadOnlyList<HistoricalContestant> Contestants, IReadOnlyList<HistoricalUnit> Units);

    /// <param name="Party">Acronym of the lasting party or coalition record (parliamentary).</param>
    /// <param name="Candidate">Name of the lasting candidate profile (presidential), the same person across elections.</param>
    public sealed record HistoricalContestant(int Ballot, string Name, string Acronym, ContestantType Type, string Party, string Candidate,
        IReadOnlyList<string> Members = null, string MembersSource = null, string MembersSourceUrl = null);

    /// <param name="Votes">Votes per contestant, keyed by ballot number.</param>
    public sealed record HistoricalUnit(
        string Code, string Name, ReportingUnitKind Kind, int SortOrder,
        int? Registered, int? VotesCast, int? Blank, int? Invalid, int? BlankOrInvalid, int? Rejected, int? Abandoned,
        int? PollingCentres, int? PollingStations, IReadOnlyDictionary<string, int> Votes);

    /// <summary>A party's or coalition's full name as published, with an English name where the source gives one.</summary>
    public sealed record PartyName(string Acronym, string Name, string EnglishName, string Source, string SourceUrl)
    {
        public string Notes => (EnglishName == null ? "" : $"In English: {EnglishName}. ") + $"Name as published in {Source}.";
    }

    public sealed record PartyNameList(string Note, IReadOnlyList<PartyName> Parties);

    public sealed record ImportOutcome(string Key, string Name, bool Imported, string Reason, int CoalitionsUpdated = 0);

    /// <summary>
    /// Imports the published results of past Timor-Leste elections (shipped with the application, with their
    /// sources) as read-only elections. Repeatable: an election already imported is left as it is.
    /// </summary>
    public class HistoricalResultsImporter
    {
        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        };

        private readonly IAppDbContext db;
        private readonly RoundResultsCache cache;

        public HistoricalResultsImporter(IAppDbContext db, RoundResultsCache cache)
        {
            this.db = db;
            this.cache = cache;
        }

        /// <summary>The datasets shipped with the application, oldest first.</summary>
        public static IReadOnlyList<HistoricalElection> Datasets() => LazyDatasets.Value;

        public const string PlaceholderNotes = "Created by the import of historical results; add the full name.";

        /// <summary>Full names of the parties and coalitions in the historical datasets, by acronym.</summary>
        public static IReadOnlyDictionary<string, PartyName> PartyNames() => LazyPartyNames.Value;

        private static readonly Lazy<IReadOnlyDictionary<string, PartyName>> LazyPartyNames = new(() =>
        {
            using var stream = typeof(HistoricalResultsImporter).Assembly.GetManifestResourceStream("VotingApp.Application.Elections.Historical.Parties.tl-parties.json");
            return JsonSerializer.Deserialize<PartyNameList>(stream, Json).Parties.ToDictionary(p => p.Acronym, StringComparer.OrdinalIgnoreCase);
        });

        /// <summary>
        /// Gives the published full name to each registry record still named by its acronym (as the import created it).
        /// A name a manager has already changed is kept. Returns how many records were renamed.
        /// </summary>
        public async Task<int> ApplyPartyNamesAsync(CancellationToken ct = default)
        {
            var names = PartyNames();
            var renamed = 0;
            foreach (var party in await db.Parties.Where(p => p.Acronym != null).ToListAsync(ct))
            {
                if (!names.TryGetValue(party.Acronym, out var known) || !string.Equals(party.Name, party.Acronym, StringComparison.OrdinalIgnoreCase)
                    || party.Name == known.Name) continue;
                if (await db.Parties.AnyAsync(p => p.Id != party.Id && p.Name == known.Name, ct)) continue;
                party.Name = known.Name;
                if (string.IsNullOrWhiteSpace(party.Notes) || party.Notes == PlaceholderNotes) party.Notes = known.Notes;
                renamed++;
            }
            if (renamed == 0) return 0;
            await db.SaveChangesAsync(ct);
            cache.Invalidate(PublicResultsService.AllRounds);
            foreach (var roundId in await db.ElectionRounds.Where(r => r.Source == ResultsSource.Imported).Select(r => r.Id).ToListAsync(ct))
                cache.Invalidate(roundId);
            return renamed;
        }

        private static readonly Lazy<IReadOnlyList<HistoricalElection>> LazyDatasets = new(() =>
        {
            var assembly = typeof(HistoricalResultsImporter).Assembly;
            return assembly.GetManifestResourceNames()
                .Where(n => n.Contains(".Historical.Data.") && n.EndsWith(".json", StringComparison.Ordinal))
                .Select(n =>
                {
                    using var stream = assembly.GetManifestResourceStream(n);
                    return JsonSerializer.Deserialize<HistoricalElection>(stream, Json);
                })
                .OrderBy(e => e.Date)
                .ToList();
        });

        /// <summary>Each shipped dataset with the election it was imported as, if it was.</summary>
        public async Task<IReadOnlyList<(HistoricalElection Dataset, Guid? ElectionId)>> ListAsync(CancellationToken ct = default)
        {
            var imported = await db.Elections.AsNoTracking().Where(e => e.ImportKey != null)
                .Select(e => new { e.ImportKey, e.Id }).ToDictionaryAsync(e => e.ImportKey, e => e.Id, ct);
            return Datasets().Select(d => (d, imported.TryGetValue(d.Key, out var id) ? id : (Guid?)null)).ToList();
        }

        public async Task<IReadOnlyList<ImportOutcome>> ImportAllAsync(CancellationToken ct = default)
        {
            var outcomes = new List<ImportOutcome>();
            foreach (var dataset in Datasets())
            {
                var outcome = await ImportAsync(dataset, ct);
                if (!outcome.Imported && await db.Elections.AnyAsync(e => e.ImportKey == dataset.Key, ct))
                {
                    outcome = outcome with { CoalitionsUpdated = await AddMissingCoalitionsAsync(dataset, ct) };
                }
                outcomes.Add(outcome);
            }
            cache.Invalidate(PublicResultsService.AllRounds);
            return outcomes;
        }

        public async Task<ImportOutcome> ImportAsync(HistoricalElection data, CancellationToken ct = default)
        {
            if (await db.Elections.AnyAsync(e => e.ImportKey == data.Key, ct))
                return new ImportOutcome(data.Key, data.Name, false, "Already imported.");
            if (await db.Elections.AnyAsync(e => e.Name == data.Name, ct))
                return new ImportOutcome(data.Key, data.Name, false, "An election with this name already exists.");

            var election = new Election
            {
                Id = Guid.NewGuid(),
                Name = data.Name,
                Type = data.Type,
                Status = ElectionStatus.Certified,
                ElectionDate = data.Date.Date,
                TotalSeats = data.Type == ElectionType.Parliamentary ? data.Seats : null,
                ThresholdPercent = data.Type == ElectionType.Parliamentary ? data.ThresholdPercent : null,
                Notes = "Historical results imported from published sources (see each round).",
                CreatedAt = DateTime.UtcNow,
                ImportKey = data.Key,
            };

            // One contestant per name across rounds (a runoff repeats first-round candidates).
            var contestants = new Dictionary<string, Contestant>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in data.Rounds.OrderBy(r => r.Number))
            {
                var round = new ElectionRound
                {
                    Id = Guid.NewGuid(),
                    ElectionId = election.Id,
                    Number = r.Number,
                    VotingDate = r.Date.Date,
                    Status = ElectionStatus.Certified,
                    Source = ResultsSource.Imported,
                    SourceName = r.SourceName,
                    SourceUrl = r.SourceUrl,
                    SourceNote = r.SourceNote,
                };
                var byBallot = new Dictionary<string, Guid>();
                foreach (var c in r.Contestants.OrderBy(c => c.Ballot))
                {
                    if (!contestants.TryGetValue(c.Name, out var contestant))
                    {
                        contestant = new Contestant
                        {
                            Id = Guid.NewGuid(),
                            ElectionId = election.Id,
                            Type = c.Type,
                            Name = c.Name,
                            Acronym = c.Acronym,
                            CandidateId = c.Candidate == null ? null : (await CandidateAsync(c.Candidate, ct)).Id,
                            PartyId = c.Party == null ? null : (await PartyAsync(c.Party, c.Type, ct)).Id,
                        };
                        await AddMembersAsync(contestant, c, ct);
                        contestants[c.Name] = contestant;
                        election.Contestants.Add(contestant);
                    }
                    round.Contestants.Add(new RoundContestant { ElectionRoundId = round.Id, ContestantId = contestant.Id, BallotPosition = c.Ballot });
                    byBallot[c.Ballot.ToString(System.Globalization.CultureInfo.InvariantCulture)] = contestant.Id;
                }

                foreach (var u in r.Units)
                {
                    var unit = new ImportedResult
                    {
                        Id = Guid.NewGuid(),
                        ElectionRoundId = round.Id,
                        UnitCode = u.Code,
                        UnitName = u.Name,
                        Kind = u.Kind,
                        SortOrder = u.SortOrder,
                        RegisteredVoters = u.Registered,
                        VotesCast = u.VotesCast,
                        BlankVotes = u.Blank,
                        InvalidVotes = u.Invalid,
                        BlankOrInvalidVotes = u.BlankOrInvalid,
                        RejectedVotes = u.Rejected,
                        AbandonedVotes = u.Abandoned,
                        PollingCentres = u.PollingCentres,
                        PollingStations = u.PollingStations,
                    };
                    foreach (var (ballot, votes) in u.Votes ?? new Dictionary<string, int>())
                    {
                        if (!byBallot.TryGetValue(ballot, out var contestantId))
                            throw new InvalidDataException($"{data.Key} round {r.Number}, {u.Code}: no contestant with ballot number {ballot}.");
                        unit.Entries.Add(new ImportedResultEntry { Id = Guid.NewGuid(), ImportedResultId = unit.Id, ContestantId = contestantId, Votes = votes });
                    }
                    round.ImportedResults.Add(unit);
                }
                election.Rounds.Add(round);
            }

            db.Elections.Add(election);
            await db.SaveChangesAsync(ct);
            foreach (var round in election.Rounds) cache.Invalidate(round.Id);
            return new ImportOutcome(data.Key, data.Name, true, null);
        }

        private readonly Dictionary<string, Party> parties = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Candidate> candidates = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The registry record with this acronym or name; created if missing.</summary>
        private async Task<Party> PartyAsync(string acronym, ContestantType type, CancellationToken ct)
        {
            if (parties.TryGetValue(acronym, out var cached)) return cached;
            var key = acronym.ToUpper();
            var party = await db.Parties.FirstOrDefaultAsync(p => p.Acronym.ToUpper() == key || p.Name.ToUpper() == key, ct);
            if (party == null)
            {
                PartyNames().TryGetValue(acronym, out var known);
                party = new Party
                {
                    Id = Guid.NewGuid(),
                    Name = known?.Name ?? acronym,
                    Acronym = acronym,
                    Kind = type == ContestantType.Coalition ? PartyKind.Coalition : PartyKind.Party,
                    Notes = known?.Notes ?? PlaceholderNotes,
                    CreatedAt = DateTime.UtcNow,
                };
                db.Parties.Add(party);
            }
            parties[acronym] = party;
            return party;
        }

        /// <summary>A coalition's member parties, as the dataset lists them; each party is created in the registry if missing.</summary>
        private async Task AddMembersAsync(Contestant contestant, HistoricalContestant c, CancellationToken ct)
        {
            if (c.Type != ContestantType.Coalition || c.Members == null) return;
            contestant.MembersSource = c.MembersSource;
            contestant.MembersSourceUrl = c.MembersSourceUrl;
            var order = 0;
            foreach (var acronym in c.Members)
            {
                var party = await PartyAsync(acronym, ContestantType.Party, ct);
                // Added explicitly: reached only through a tracked contestant, a row with its key set would be taken as existing.
                var member = new CoalitionMember { Id = Guid.NewGuid(), ContestantId = contestant.Id, PartyId = party.Id, Order = ++order };
                db.CoalitionMembers.Add(member);
                contestant.Members.Add(member);
            }
        }

        /// <summary>
        /// An election imported before its dataset listed coalition members: marks those contestants as coalitions and
        /// adds their members. Nothing is changed for a coalition that already has members. Returns how many were updated.
        /// </summary>
        private async Task<int> AddMissingCoalitionsAsync(HistoricalElection data, CancellationToken ct)
        {
            var coalitions = data.Rounds.SelectMany(r => r.Contestants)
                .Where(c => c.Type == ContestantType.Coalition && c.Members != null && c.Members.Count > 0)
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (coalitions.Count == 0) return 0;

            var election = await db.Elections.Include(e => e.Contestants).ThenInclude(c => c.Members)
                .FirstAsync(e => e.ImportKey == data.Key, ct);
            var updated = 0;
            foreach (var c in coalitions)
            {
                var contestant = election.Contestants.FirstOrDefault(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase));
                if (contestant == null || contestant.Members.Count > 0) continue;
                contestant.Type = ContestantType.Coalition;
                if (contestant.PartyId.HasValue)
                {
                    var record = await db.Parties.FirstAsync(p => p.Id == contestant.PartyId, ct);
                    record.Kind = PartyKind.Coalition;
                }
                await AddMembersAsync(contestant, c, ct);
                updated++;
            }
            if (updated == 0) return 0;
            await db.SaveChangesAsync(ct);
            foreach (var roundId in await db.ElectionRounds.Where(r => r.ElectionId == election.Id).Select(r => r.Id).ToListAsync(ct))
                cache.Invalidate(roundId);
            return updated;
        }

        /// <summary>The candidate profile with this name; created if missing.</summary>
        private async Task<Candidate> CandidateAsync(string name, CancellationToken ct)
        {
            if (candidates.TryGetValue(name, out var cached)) return cached;
            var key = name.ToUpper();
            var candidate = await db.Candidates.FirstOrDefaultAsync(c => c.Name.ToUpper() == key, ct);
            if (candidate == null)
            {
                candidate = new Candidate { Id = Guid.NewGuid(), Name = name };
                db.Candidates.Add(candidate);
            }
            candidates[name] = candidate;
            return candidate;
        }
    }
}
