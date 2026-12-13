using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Geography;
using VotingApp.Application.Abstractions;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Entities;

namespace VotingApp.Application.Elections
{
    /// <summary>A round before counting: what voters will see on the ballot.</summary>
    public sealed record UpcomingRound(DateTime VotingDate, ElectionStatus Status, string Notes, IReadOnlyList<UpcomingContestant> Ballot);

    public sealed record UpcomingContestant(int Position, string Name, string Acronym, string Note, Guid? CandidateId);

    public sealed record BallotContestant(Guid Id, string Name, string Acronym, int BallotPosition);

    public sealed record MunicipalityResult(
        string MunicipalityId,
        string Name,
        string MapKey,
        int PollingStations,
        int SheetsCounted,
        long ValidVotes,
        IReadOnlyDictionary<Guid, long> Votes,
        UnitFigures Published = null)
    {
        /// <summary>Imported historical results: the unit's figures as published (no polling station detail).</summary>
        public bool IsImported => Published != null;

        public decimal ReportingPercent => PollingStations == 0 ? 0 : Math.Round(SheetsCounted * 100m / PollingStations, 1);

        /// <summary>The contestant with the most votes, or null if none or tied.</summary>
        public Guid? LeaderId
        {
            get
            {
                var top = Votes.Where(v => v.Value > 0).OrderByDescending(v => v.Value).Take(2).ToList();
                if (top.Count == 0 || (top.Count == 2 && top[0].Value == top[1].Value)) return null;
                return top[0].Key;
            }
        }
    }

    /// <summary>Published figures of a reporting unit in an imported round; null where the source gave none.</summary>
    public sealed record UnitFigures(
        ReportingUnitKind Kind, int? RegisteredVoters, int? VotesCast, int? BlankVotes, int? InvalidVotes,
        int? RejectedVotes, int? AbandonedVotes, int? PollingCentres, int? PollingStations)
    {
        public decimal? TurnoutPercent => RegisteredVoters > 0 && VotesCast.HasValue
            ? Math.Round(VotesCast.Value * 100m / RegisteredVoters.Value, 2) : null;
    }

    public sealed record PublishedRound(Guid RoundId, Guid ElectionId, string ElectionName, int RoundNumber, ElectionStatus Status, DateTime VotingDate)
    {
        public string Label => RoundNumber > 1 ? $"{ElectionName} (round {RoundNumber})" : ElectionName;
    }

    /// <summary>A polling station whose result was published (approved), for the "latest results" list.</summary>
    public sealed record LatestReport(DateTime ApprovedAtUtc, Guid StationId, string StationName, string VillageName, string MunicipalityId, string MunicipalityName);

    /// <summary>How many polling stations had a published result at a moment of the count.</summary>
    public sealed record ReportingPoint(DateTime AtUtc, int Stations);

    public sealed record RoundBreakdown(Guid RoundId, IReadOnlyList<BallotContestant> Ballot, IReadOnlyList<MunicipalityResult> Municipalities);

    /// <summary>
    /// The published protocol of one polling station: every figure of its approved sheet, with the scan of
    /// the signed paper sheet. Figures are null until the sheet is approved, and for an annulled station.
    /// </summary>
    public sealed record StationProtocol(
        Guid RoundId,
        Guid PollingStationAreaId,
        string Station,
        string Village,
        string AdministrativePost,
        string MunicipalityId,
        string Municipality,
        ResultSheetStatus? Status,
        bool IsAnnulled,
        bool IsCorrected,
        DateTime? ApprovedAtUtc,
        DateTime? CorrectedAtUtc,
        int? RegisteredVoters,
        int? BallotsReceived,
        int? BallotsUsed,
        int? BallotsSpoiled,
        int? BallotsUnused,
        int? BlankVotes,
        int? InvalidVotes,
        IReadOnlyList<(BallotContestant Contestant, int Votes)> Votes,
        string ScanPath)
    {
        public bool IsPublished => Status >= ResultSheetStatus.Approved && !IsAnnulled;
        public int ValidVotes => Votes.Sum(v => v.Votes);
        public int? TotalVotes => IsPublished ? ValidVotes + (BlankVotes ?? 0) + (InvalidVotes ?? 0) : null;
    }

    public sealed record StationResult(
        Guid PollingStationAreaId,
        string AdministrativePost,
        string Village,
        string Station,
        ResultSheetStatus? Status,
        int? RegisteredVoters,
        int? BallotsUsed,
        int BlankVotes,
        int InvalidVotes,
        IReadOnlyDictionary<Guid, int> Votes,
        string ScanPath,
        bool IsAnnulled = false,
        bool IsCorrected = false)
    {
        public bool IsCounted => Status >= ResultSheetStatus.Approved && !IsAnnulled;
    }

    /// <summary>
    /// Public, read-only views of a round below the national level: per municipality, per polling
    /// station, and a station-level CSV for open data. Only approved and locked sheets are published;
    /// stations without a counted sheet are listed as not yet reported.
    /// </summary>
    public class PublicResultsService
    {
        private const int CodeLength = AreaHierarchy.MunicipalityCodeLength;
        private readonly IAppDbContext db;
        private readonly RoundResultsCache cache;
        private readonly StationRosterService rosters;

        public PublicResultsService(IAppDbContext db, RoundResultsCache cache, StationRosterService rosters)
        {
            this.db = db;
            this.cache = cache;
            this.rosters = rosters;
        }

        /// <summary>Cache scope for data that is not tied to one round (the list of published rounds).</summary>
        public static readonly Guid AllRounds = Guid.Empty;

        /// <summary>
        /// Rounds the public dashboard can show (counting or later), newest first. The first one is the
        /// default ("featured") round.
        /// </summary>
        public Task<IReadOnlyList<PublishedRound>> ListPublishedRoundsAsync(CancellationToken ct = default) =>
            cache.GetOrBuildAsync<IReadOnlyList<PublishedRound>>(AllRounds, "published-rounds", async () => await db.ElectionRounds.AsNoTracking()
                .Where(r => r.Status >= ElectionStatus.Counting)
                .OrderByDescending(r => r.VotingDate).ThenByDescending(r => r.Number)
                .Select(r => new PublishedRound(r.Id, r.ElectionId, r.Election.Name, r.Number, r.Status, r.VotingDate))
                .ToListAsync());

        /// <summary>
        /// A round that has not been counted yet (set-up or voting): its date, the election's notes and the ballot
        /// with each contestant's note. Null once counting starts or for imported history.
        /// </summary>
        public async Task<UpcomingRound> GetUpcomingAsync(Guid roundId, CancellationToken ct = default)
        {
            var round = await db.ElectionRounds.AsNoTracking()
                .Where(r => r.Id == roundId && r.Status < ElectionStatus.Counting)
                .Select(r => new { r.VotingDate, r.Status, r.Election.Notes })
                .FirstOrDefaultAsync(ct);
            if (round == null) return null;
            var ballot = await db.RoundContestants.AsNoTracking()
                .Where(rc => rc.ElectionRoundId == roundId)
                .OrderBy(rc => rc.BallotPosition)
                .Select(rc => new UpcomingContestant(rc.BallotPosition, rc.Contestant.Name, rc.Contestant.Acronym, rc.Contestant.Description, rc.Contestant.CandidateId))
                .ToListAsync(ct);
            return new UpcomingRound(round.VotingDate, round.Status, round.Notes, ballot);
        }

        public Task<IReadOnlyList<BallotContestant>> GetBallotAsync(Guid roundId, CancellationToken ct = default) =>
            cache.GetOrBuildAsync<IReadOnlyList<BallotContestant>>(roundId, "ballot", async () => await db.RoundContestants.AsNoTracking()
                .Where(rc => rc.ElectionRoundId == roundId)
                .OrderBy(rc => rc.BallotPosition)
                .Select(rc => new BallotContestant(rc.ContestantId, rc.Contestant.Name, rc.Contestant.Acronym, rc.BallotPosition))
                .ToListAsync());

        /// <summary>
        /// Short fingerprint of the round's published state (counted sheets, last approval/lock, round status).
        /// Live pages poll it and only re-fetch when it changes.
        /// </summary>
        public Task<string> GetSignatureAsync(Guid roundId, CancellationToken ct = default) =>
            cache.GetOrBuildAsync(roundId, "signature", async () =>
            {
                var published = db.ResultSheets.Where(s => s.ElectionRoundId == roundId && s.Status >= ResultSheetStatus.Approved);
                var count = await published.CountAsync(s => s.AnnulledAt == null);
                var approved = await published.MaxAsync(s => (DateTime?)s.ApprovedAt);
                var locked = await published.MaxAsync(s => (DateTime?)s.LockedAt);
                var corrected = await published.MaxAsync(s => (DateTime?)s.LastCorrectedAt);
                var status = await db.ElectionRounds.Where(r => r.Id == roundId).Select(r => (int?)r.Status).FirstOrDefaultAsync();
                return string.Join("-", count, approved?.Ticks ?? 0, locked?.Ticks ?? 0, corrected?.Ticks ?? 0, status ?? -1);
            });

        /// <summary>The most recently published polling station results of a round, newest first (cached with the round).</summary>
        public Task<IReadOnlyList<LatestReport>> GetLatestReportsAsync(Guid roundId, int count = 8, CancellationToken ct = default) =>
            cache.GetOrBuildAsync<IReadOnlyList<LatestReport>>(roundId, "latest:" + count, async () =>
            {
                var recent = await db.ResultSheets.AsNoTracking()
                    .Where(s => s.ElectionRoundId == roundId && s.Status >= ResultSheetStatus.Approved && s.AnnulledAt == null && s.ApprovedAt != null)
                    .OrderByDescending(s => s.ApprovedAt)
                    .Take(count)
                    .Select(s => new { s.PollingStationAreaId, ApprovedAt = s.ApprovedAt.Value })
                    .ToListAsync();
                if (recent.Count == 0) return Array.Empty<LatestReport>();
                var roster = await rosters.GetForRoundAsync(roundId, CancellationToken.None);
                return recent
                    .Where(r => roster.ById.ContainsKey(r.PollingStationAreaId))
                    .Select(r =>
                    {
                        var st = roster.ById[r.PollingStationAreaId];
                        return new LatestReport(r.ApprovedAt, st.PollingStationAreaId, st.StationName, st.VillageName, st.MunicipalityId, st.MunicipalityName);
                    })
                    .ToList();
            });

        /// <summary>
        /// Stations with a published (approved, not annulled) result over time, as at most <paramref name="points"/>
        /// steps from the first approval to the last. Cached with the round.
        /// </summary>
        public Task<IReadOnlyList<ReportingPoint>> GetReportingTimelineAsync(Guid roundId, int points = 48, CancellationToken ct = default) =>
            cache.GetOrBuildAsync<IReadOnlyList<ReportingPoint>>(roundId, "timeline:" + points, async () =>
            {
                var times = await db.ResultSheets.AsNoTracking()
                    .Where(s => s.ElectionRoundId == roundId && s.Status >= ResultSheetStatus.Approved && s.AnnulledAt == null && s.ApprovedAt != null)
                    .Select(s => s.ApprovedAt.Value)
                    .ToListAsync();
                return Timeline(times, points);
            });

        /// <summary>Cumulative counts at evenly spaced moments between the first and the last time (both included).</summary>
        public static IReadOnlyList<ReportingPoint> Timeline(IReadOnlyList<DateTime> times, int points)
        {
            if (times.Count == 0) return Array.Empty<ReportingPoint>();
            var sorted = times.OrderBy(t => t).ToList();
            var first = sorted[0];
            var last = sorted[^1];
            if (last == first) return new[] { new ReportingPoint(first, sorted.Count) };
            var steps = Math.Max(2, points);
            var result = new List<ReportingPoint>(steps);
            var index = 0;
            for (var i = 0; i < steps; i++)
            {
                var at = i == steps - 1 ? last : first + TimeSpan.FromTicks((last - first).Ticks * i / (steps - 1));
                while (index < sorted.Count && sorted[index] <= at) index++;
                result.Add(new ReportingPoint(at, index));
            }
            return result;
        }

        /// <summary>Counted votes and reporting progress per municipality (cached briefly).</summary>
        public Task<RoundBreakdown> GetBreakdownAsync(Guid roundId, CancellationToken ct = default) =>
            cache.GetOrBuildAsync(roundId, "breakdown", () => BuildBreakdownAsync(roundId, CancellationToken.None));

        /// <summary>A round's sheets, read once per change and shared by the breakdown, station pages and CSV.</summary>
        private sealed record SheetSnapshot(
            ResultSheetStatus Status, int? RegisteredVoters, int? BallotsReceived, int? BallotsUsed, int? BallotsSpoiled,
            int? BallotsUnused, int BlankVotes, int InvalidVotes, string ScanPath, IReadOnlyDictionary<Guid, int> Votes,
            bool IsAnnulled, bool IsCorrected, DateTime? ApprovedAt = null, DateTime? CorrectedAt = null)
        {
            public bool IsCounted => Status >= ResultSheetStatus.Approved && !IsAnnulled;
        }

        private Task<IReadOnlyDictionary<Guid, SheetSnapshot>> GetSheetIndexAsync(Guid roundId) =>
            cache.GetOrBuildAsync<IReadOnlyDictionary<Guid, SheetSnapshot>>(roundId, "sheets", async () =>
            {
                var sheets = await db.ResultSheets.AsNoTracking()
                    .Where(s => s.ElectionRoundId == roundId)
                    .Include(s => s.Entries)
                    .ToListAsync();
                return sheets.ToDictionary(s => s.PollingStationAreaId, s => new SheetSnapshot(
                    s.Status, s.RegisteredVoters, s.BallotsReceived, s.BallotsUsed, s.BallotsSpoiled, s.BallotsUnused,
                    s.BlankVotes, s.InvalidVotes, s.ScanPath, s.Entries.ToDictionary(e => e.ContestantId, e => e.Votes),
                    s.AnnulledAt.HasValue, s.LastCorrectedAt.HasValue, s.ApprovedAt, s.LastCorrectedAt));
            });

        private async Task<RoundBreakdown> BuildBreakdownAsync(Guid roundId, CancellationToken ct)
        {
            var source = await db.ElectionRounds.Where(r => r.Id == roundId).Select(r => (ResultsSource?)r.Source).FirstOrDefaultAsync(ct);
            if (source == null) return null;

            var ballot = await GetBallotAsync(roundId, ct);
            if (source == ResultsSource.Imported) return new RoundBreakdown(roundId, ballot, await ImportedUnitsAsync(roundId, ballot, ct));

            var roster = await rosters.GetForRoundAsync(roundId, ct);
            var sheets = await GetSheetIndexAsync(roundId);

            var rows = roster.Stations
                .GroupBy(st => new { st.MunicipalityId, st.MunicipalityName })
                .OrderBy(g => g.Key.MunicipalityName)
                .Select(g =>
                {
                    var counted = g.Select(st => sheets.TryGetValue(st.PollingStationAreaId, out var sh) ? sh : null)
                        .Where(sh => sh != null && sh.IsCounted).ToList();
                    var perContestant = ballot.ToDictionary(c => c.Id,
                        c => counted.Sum(sh => sh.Votes.TryGetValue(c.Id, out var v) ? (long)v : 0));
                    return new MunicipalityResult(g.Key.MunicipalityId, g.Key.MunicipalityName, MapKeys.ForMunicipality(g.Key.MunicipalityId),
                        g.Count(), counted.Count, perContestant.Values.Sum(), perContestant);
                })
                .ToList();

            return new RoundBreakdown(roundId, ballot, rows);
        }

        /// <summary>
        /// Municipalities, then countries abroad, of an imported round, as published. Empty when only national
        /// figures were published.
        /// </summary>
        private async Task<List<MunicipalityResult>> ImportedUnitsAsync(Guid roundId, IReadOnlyList<BallotContestant> ballot, CancellationToken ct)
        {
            var units = await db.ImportedResults.AsNoTracking().Include(u => u.Entries)
                .Where(u => u.ElectionRoundId == roundId && u.Kind != ReportingUnitKind.National)
                .ToListAsync(ct);
            return units
                .OrderBy(u => u.Kind).ThenBy(u => u.UnitName, StringComparer.Ordinal)
                .Select(u =>
                {
                    var votes = ballot.ToDictionary(c => c.Id, c => (long)(u.Entries.FirstOrDefault(e => e.ContestantId == c.Id)?.Votes ?? 0));
                    return new MunicipalityResult(u.UnitCode, u.UnitName, MapKeys.ForMunicipality(u.UnitCode), 1, 1, votes.Values.Sum(), votes,
                        new UnitFigures(u.Kind, u.RegisteredVoters, u.VotesCast, u.BlankVotes, u.InvalidVotes, u.RejectedVotes,
                            u.AbandonedVotes, u.PollingCentres, u.PollingStations));
                })
                .ToList();
        }

        /// <summary>
        /// Every polling station of the election in a municipality with its published figures. Sheets that
        /// are not yet approved show only their status, never their figures.
        /// </summary>
        public async Task<IReadOnlyList<StationResult>> GetStationsAsync(Guid roundId, string municipalityId, CancellationToken ct = default)
        {
            if (municipalityId?.Length != CodeLength) return new List<StationResult>();
            return await cache.GetOrBuildAsync<IReadOnlyList<StationResult>>(roundId, "stations:" + municipalityId,
                async () => await BuildStationsAsync(roundId, municipalityId, CancellationToken.None));
        }

        private async Task<List<StationResult>> BuildStationsAsync(Guid roundId, string municipalityId, CancellationToken ct)
        {
            var roster = await rosters.GetForRoundAsync(roundId, ct);
            var sheets = await GetSheetIndexAsync(roundId);
            return roster.Stations
                .Where(st => st.MunicipalityId == municipalityId)
                .Select(st =>
                {
                    sheets.TryGetValue(st.PollingStationAreaId, out var sheet);
                    var published = sheet != null && sheet.IsCounted;
                    return new StationResult(st.PollingStationAreaId, st.AdministrativePostName, st.VillageName, st.StationName, sheet?.Status,
                        published ? sheet.RegisteredVoters : null,
                        published ? sheet.BallotsUsed : null,
                        published ? sheet.BlankVotes : 0,
                        published ? sheet.InvalidVotes : 0,
                        published ? sheet.Votes : new Dictionary<Guid, int>(),
                        published ? sheet.ScanPath : null,
                        sheet?.IsAnnulled ?? false,
                        published && sheet.IsCorrected);
                })
                .OrderBy(s => s.AdministrativePost).ThenBy(s => s.Village).ThenBy(s => s.Station)
                .ToList();
        }

        /// <summary>
        /// One polling station's published protocol, or null if the station is not part of the round. Only an
        /// approved or locked sheet shows its figures and scan; otherwise only its stage.
        /// </summary>
        public async Task<StationProtocol> GetStationProtocolAsync(Guid roundId, Guid stationId, CancellationToken ct = default)
        {
            var station = (await rosters.GetForRoundAsync(roundId, ct)).Find(stationId);
            if (station == null) return null;
            var ballot = await GetBallotAsync(roundId, ct);
            var sheets = await GetSheetIndexAsync(roundId);
            sheets.TryGetValue(stationId, out var sheet);
            var published = sheet != null && sheet.IsCounted;
            return new StationProtocol(roundId, stationId, station.StationName, station.VillageName, station.AdministrativePostName,
                station.MunicipalityId, station.MunicipalityName, sheet?.Status, sheet?.IsAnnulled ?? false,
                published && sheet.IsCorrected,
                published ? sheet.ApprovedAt : null,
                published ? sheet.CorrectedAt : null,
                published ? sheet.RegisteredVoters : null,
                published ? sheet.BallotsReceived : null,
                published ? sheet.BallotsUsed : null,
                published ? sheet.BallotsSpoiled : null,
                published ? sheet.BallotsUnused : null,
                published ? sheet.BlankVotes : null,
                published ? sheet.InvalidVotes : null,
                published ? ballot.Select(c => (c, sheet.Votes.TryGetValue(c.Id, out var v) ? v : 0)).ToList() : new List<(BallotContestant, int)>(),
                published ? sheet.ScanPath : null);
        }

        /// <summary>
        /// Open data: one CSV row per counted (approved or locked) sheet, one column per contestant. A sheet
        /// changed by a formal correction has status "Corrected"; an annulled station is listed with status
        /// "Annulled" and no figures.
        /// </summary>
        public Task<string> ExportCountedSheetsCsvAsync(Guid roundId, CancellationToken ct = default) =>
            cache.GetOrBuildAsync(roundId, "csv", () => BuildCsvAsync(roundId, CancellationToken.None));

        /// <summary>
        /// The CSV exactly as it is downloaded: UTF-8 with a byte-order mark so spreadsheet software reads
        /// accented names correctly. The official results record carries a fingerprint of these bytes.
        /// </summary>
        public async Task<byte[]> ExportCountedSheetsFileAsync(Guid roundId, CancellationToken ct = default)
        {
            var csv = await ExportCountedSheetsCsvAsync(roundId, ct);
            return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        }

        private async Task<string> BuildCsvAsync(Guid roundId, CancellationToken ct)
        {
            var ballot = await GetBallotAsync(roundId, ct);
            var round = await db.ElectionRounds.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roundId, ct);
            if (round?.Source == ResultsSource.Imported) return await BuildImportedCsvAsync(round, ballot, ct);
            var roster = await rosters.GetForRoundAsync(roundId, ct);
            var sheets = await GetSheetIndexAsync(roundId);

            var csv = new StringBuilder();
            var header = new List<string>
            {
                "municipality_id", "municipality", "administrative_post", "village", "polling_station", "status",
                "registered_voters", "ballots_received", "ballots_used", "ballots_spoiled", "ballots_unused",
                "blank_votes", "invalid_votes",
            };
            header.AddRange(ballot.Select(c => c.Name));
            csv.AppendLine(string.Join(",", header.Select(Escape)));

            foreach (var st in roster.Stations.OrderBy(st => st.AreaId).ThenBy(st => st.StationName))
            {
                if (!sheets.TryGetValue(st.PollingStationAreaId, out var s) || s.Status < ResultSheetStatus.Approved) continue;
                if (s.IsAnnulled)
                {
                    var annulled = new List<string> { st.MunicipalityId, st.MunicipalityName, st.AdministrativePostName, st.VillageName, st.StationName, "Annulled" };
                    annulled.AddRange(Enumerable.Repeat(string.Empty, header.Count - annulled.Count));
                    csv.AppendLine(string.Join(",", annulled.Select(Escape)));
                    continue;
                }
                var row = new List<string>
                {
                    st.MunicipalityId, st.MunicipalityName, st.AdministrativePostName, st.VillageName, st.StationName,
                    s.IsCorrected ? "Corrected" : s.Status.ToString(),
                    N(s.RegisteredVoters), N(s.BallotsReceived), N(s.BallotsUsed), N(s.BallotsSpoiled), N(s.BallotsUnused),
                    N(s.BlankVotes), N(s.InvalidVotes),
                };
                row.AddRange(ballot.Select(c => s.Votes.TryGetValue(c.Id, out var v) ? N(v) : "0"));
                csv.AppendLine(string.Join(",", row.Select(Escape)));
            }
            return csv.ToString();
        }

        /// <summary>
        /// Open data of an imported round: one row per published unit (the national row first), as published.
        /// Empty cells are figures the source did not publish.
        /// </summary>
        private async Task<string> BuildImportedCsvAsync(ElectionRound round, IReadOnlyList<BallotContestant> ballot, CancellationToken ct)
        {
            var units = await db.ImportedResults.AsNoTracking().Include(u => u.Entries)
                .Where(u => u.ElectionRoundId == round.Id)
                .ToListAsync(ct);
            var detail = units.Any(u => u.Kind != ReportingUnitKind.National);

            var csv = new StringBuilder();
            var header = new List<string>
            {
                "unit_code", "unit", "level", "registered_voters", "votes_cast", "blank_votes", "invalid_votes",
                "blank_or_invalid_votes", "rejected_votes", "abandoned_votes", "polling_centres", "polling_stations",
            };
            header.AddRange(ballot.Select(c => c.Name));
            csv.AppendLine(string.Join(",", header.Select(Escape)));
            foreach (var u in units.OrderBy(u => u.Kind).ThenBy(u => u.SortOrder))
            {
                var row = new List<string>
                {
                    u.UnitCode, u.UnitName, u.Kind.ToString(), N(u.RegisteredVoters), N(u.VotesCast), N(u.BlankVotes), N(u.InvalidVotes),
                    N(u.BlankOrInvalidVotes), N(u.RejectedVotes), N(u.AbandonedVotes), N(u.PollingCentres), N(u.PollingStations),
                };
                // Where units below the national level were published, the national row carries totals only.
                var votes = u.Kind == ReportingUnitKind.National && detail
                    ? units.Where(x => x.Kind != ReportingUnitKind.National).SelectMany(x => x.Entries)
                        .GroupBy(e => e.ContestantId).ToDictionary(g => g.Key, g => g.Sum(e => e.Votes))
                    : u.Entries.ToDictionary(e => e.ContestantId, e => e.Votes);
                row.AddRange(ballot.Select(c => votes.TryGetValue(c.Id, out var v) ? N(v) : string.Empty));
                csv.AppendLine(string.Join(",", row.Select(Escape)));
            }
            return csv.ToString();
        }

        private static string N(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        /// <summary>RFC 4180 quoting, plus a guard against spreadsheet formula injection.</summary>
        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if ("=+-@".Contains(value[0]) && !int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            {
                value = "'" + value;
            }
            return value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0
                ? "\"" + value.Replace("\"", "\"\"") + "\""
                : value;
        }
    }
}
