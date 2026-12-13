using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Common;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Elections.Rules;

namespace VotingApp.Application.Elections
{
    /// <summary>Why and on what authority a locked sheet is being corrected.</summary>
    public sealed record CorrectionInput(CorrectionBasis Basis, string Reference, string Reason);

    /// <summary>One figure that a correction changed.</summary>
    public sealed record FigureChange(string Field, int? Before, int? After);

    public sealed record CorrectionRecord(ResultSheetCorrection Correction, IReadOnlyList<FigureChange> Changes);

    public sealed record CorrectionPage(
        ElectionRound Round,
        RosterStation Station,
        IReadOnlyList<Contestant> Ballot,
        ResultSheet Sheet,
        IReadOnlyList<CorrectionRecord> History);

    /// <summary>
    /// Formal corrections of locked sheets: a recount, an annulled station, or a court or CNE decision.
    /// Locked sheets are never reopened into the normal workflow; instead each change is recorded with its
    /// legal basis, the decision it comes from, and the figures before and after. Corrections are national
    /// tabulation work and stop once the round is certified.
    /// </summary>
    public partial class ResultSheetService
    {
        private static readonly ElectionStatus[] CorrectionOpenStatuses = { ElectionStatus.Counting, ElectionStatus.Provisional };

        /// <summary>The figures stored with each correction (before and after).</summary>
        private sealed record FiguresSnapshot(
            int? RegisteredVoters, int? BallotsReceived, int? BallotsUsed, int? BallotsSpoiled, int? BallotsUnused,
            int BlankVotes, int InvalidVotes, bool Annulled, Dictionary<Guid, int> Votes);

        public async Task<OperationResult<CorrectionPage>> GetCorrectionPageAsync(Guid sheetId, CancellationToken ct = default)
        {
            var sheet = await db.ResultSheets.AsNoTracking()
                .Include(s => s.Entries)
                .Include(s => s.Corrections)
                .FirstOrDefaultAsync(s => s.Id == sheetId, ct);
            if (sheet == null) return OperationResult<CorrectionPage>.NotFound("Result sheet not found.");

            var round = await db.ElectionRounds.AsNoTracking().Include(r => r.Election)
                .FirstOrDefaultAsync(r => r.Id == sheet.ElectionRoundId, ct);
            var station = (await rosters.GetForRoundAsync(sheet.ElectionRoundId, ct)).Find(sheet.PollingStationAreaId);
            if (round == null || station == null) return OperationResult<CorrectionPage>.NotFound("Result sheet not found.");

            var ballot = await BallotAsync(sheet.ElectionRoundId, ct);
            var history = sheet.Corrections
                .OrderBy(c => c.CorrectedAt)
                .Select(c => new CorrectionRecord(c, Changes(Parse(c.Before), Parse(c.After), ballot)))
                .ToList();
            return OperationResult<CorrectionPage>.Success(new CorrectionPage(round, station, ballot, sheet, history));
        }

        /// <summary>Replaces a locked sheet's figures, e.g. after a recount. The new figures must add up.</summary>
        public async Task<OperationResult> CorrectFiguresAsync(Guid sheetId, CorrectionInput correction, SheetFiguresInput input, CancellationToken ct = default)
        {
            var loaded = await LoadForCorrectionAsync(sheetId, correction, ct);
            if (!loaded.Succeeded) return loaded;
            var s = loaded.Value;
            if (s.IsAnnulled)
                return OperationResult.Fail(FailureKind.Conflict, "This station's result is annulled. Reinstate it before correcting its figures.");

            var ballot = await BallotAsync(s.ElectionRoundId, ct);
            var inputError = CheckInput(input, ballot);
            if (inputError != null) return OperationResult.Fail(FailureKind.Validation, inputError);
            if (Compare(s, input, ballot).Count == 0)
                return OperationResult.Fail(FailureKind.Validation, "The figures are the same as on the locked sheet: nothing to correct.");

            var candidate = new ResultSheetFigures
            {
                RegisteredVoters = input.RegisteredVoters,
                BallotsReceived = input.BallotsReceived,
                BallotsUsed = input.BallotsUsed,
                BallotsSpoiled = input.BallotsSpoiled,
                BallotsUnused = input.BallotsUnused,
                BlankVotes = input.BlankVotes,
                InvalidVotes = input.InvalidVotes,
                ContestantVotes = input.ContestantVotes,
            };
            var validation = validator.Validate(candidate, ballot.Select(c => c.Id));
            if (validation.HasErrors)
                return OperationResult.Fail(FailureKind.Validation,
                    validation.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message).ToArray());

            var before = Snapshot(s);
            Apply(s, input);
            return await RecordAsync(s, CorrectionKind.Figures, correction, before, ct);
        }

        /// <summary>Annuls a station's result: the sheet stays on record but is no longer counted.</summary>
        public async Task<OperationResult> AnnulAsync(Guid sheetId, CorrectionInput correction, CancellationToken ct = default)
        {
            var loaded = await LoadForCorrectionAsync(sheetId, correction, ct);
            if (!loaded.Succeeded) return loaded;
            var s = loaded.Value;
            if (s.IsAnnulled) return OperationResult.Fail(FailureKind.Conflict, "This station's result is already annulled.");

            var before = Snapshot(s);
            s.AnnulledAt = DateTime.UtcNow;
            return await RecordAsync(s, CorrectionKind.Annulment, correction, before, ct);
        }

        /// <summary>Undoes an annulment (for example when a court overturns it): the sheet counts again.</summary>
        public async Task<OperationResult> ReinstateAsync(Guid sheetId, CorrectionInput correction, CancellationToken ct = default)
        {
            var loaded = await LoadForCorrectionAsync(sheetId, correction, ct);
            if (!loaded.Succeeded) return loaded;
            var s = loaded.Value;
            if (!s.IsAnnulled) return OperationResult.Fail(FailureKind.Conflict, "This station's result is not annulled.");

            var before = Snapshot(s);
            s.AnnulledAt = null;
            return await RecordAsync(s, CorrectionKind.Reinstatement, correction, before, ct);
        }

        private async Task<OperationResult<ResultSheet>> LoadForCorrectionAsync(Guid sheetId, CorrectionInput correction, CancellationToken ct)
        {
            if (correction == null || !Enum.IsDefined(correction.Basis))
                return OperationResult<ResultSheet>.Fail(FailureKind.Validation, "Choose the legal basis of the correction.");
            if (string.IsNullOrWhiteSpace(correction.Reference))
                return OperationResult<ResultSheet>.Fail(FailureKind.Validation, "Give the reference of the decision or record (for example its number and date).");
            if (correction.Reference.Trim().Length > 200)
                return OperationResult<ResultSheet>.Fail(FailureKind.Validation, "The reference is longer than 200 characters.");
            if (string.IsNullOrWhiteSpace(correction.Reason))
                return OperationResult<ResultSheet>.Fail(FailureKind.Validation, "Explain the reason for the correction.");
            if (correction.Reason.Trim().Length > 1000)
                return OperationResult<ResultSheet>.Fail(FailureKind.Validation, "The reason is longer than 1000 characters.");

            if (!(await scopes.GetCurrentScopeAsync(nationalWhenUnassigned: true, ct)).IsNational)
                return OperationResult<ResultSheet>.Fail(FailureKind.Forbidden, "Locked sheets are corrected at national level.");

            var sheet = await db.ResultSheets.Include(s => s.Entries).FirstOrDefaultAsync(s => s.Id == sheetId, ct);
            if (sheet == null) return OperationResult<ResultSheet>.NotFound("Result sheet not found.");
            if (sheet.Status != ResultSheetStatus.Locked)
                return OperationResult<ResultSheet>.Fail(FailureKind.Conflict, "Only locked sheets are corrected this way. Sheets not yet locked are reopened by a supervisor.");

            var roundStatus = await db.ElectionRounds.Where(r => r.Id == sheet.ElectionRoundId).Select(r => r.Status).FirstAsync(ct);
            if (!CorrectionOpenStatuses.Contains(roundStatus))
                return OperationResult<ResultSheet>.Fail(FailureKind.Conflict, "The round is certified: its results can no longer be corrected.");
            return OperationResult<ResultSheet>.Success(sheet);
        }

        private async Task<OperationResult> RecordAsync(ResultSheet sheet, CorrectionKind kind, CorrectionInput correction, FiguresSnapshot before, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            db.ResultSheetCorrections.Add(new ResultSheetCorrection
            {
                Id = Guid.NewGuid(),
                ResultSheetId = sheet.Id,
                Kind = kind,
                Basis = correction.Basis,
                Reference = correction.Reference.Trim(),
                Reason = correction.Reason.Trim(),
                Before = JsonSerializer.Serialize(before),
                After = JsonSerializer.Serialize(Snapshot(sheet)),
                CorrectedByUserId = currentUser.UserId,
                CorrectedAt = now,
            });
            sheet.LastCorrectedAt = now;

            var saved = await SaveAsync(ct);
            if (saved.Succeeded) results.Invalidate(sheet.ElectionRoundId);
            return saved;
        }

        private static FiguresSnapshot Snapshot(ResultSheet s) => new(
            s.RegisteredVoters, s.BallotsReceived, s.BallotsUsed, s.BallotsSpoiled, s.BallotsUnused,
            s.BlankVotes, s.InvalidVotes, s.IsAnnulled, s.Entries.ToDictionary(e => e.ContestantId, e => e.Votes));

        private static FiguresSnapshot Parse(string json) => JsonSerializer.Deserialize<FiguresSnapshot>(json);

        /// <summary>The figures that differ between two snapshots, named as on the entry form.</summary>
        private static List<FigureChange> Changes(FiguresSnapshot before, FiguresSnapshot after, IEnumerable<Contestant> ballot)
        {
            var changes = new List<FigureChange>();
            void Check(string name, int? b, int? a) { if (b != a) changes.Add(new FigureChange(name, b, a)); }
            Check("Registered voters", before.RegisteredVoters, after.RegisteredVoters);
            Check("Ballots received", before.BallotsReceived, after.BallotsReceived);
            Check("Ballots used", before.BallotsUsed, after.BallotsUsed);
            Check("Spoiled ballots", before.BallotsSpoiled, after.BallotsSpoiled);
            Check("Unused ballots", before.BallotsUnused, after.BallotsUnused);
            Check("Blank votes", before.BlankVotes, after.BlankVotes);
            Check("Invalid votes", before.InvalidVotes, after.InvalidVotes);
            foreach (var c in ballot)
            {
                Check(c.Name,
                    before.Votes != null && before.Votes.TryGetValue(c.Id, out var b) ? b : null,
                    after.Votes != null && after.Votes.TryGetValue(c.Id, out var a) ? a : null);
            }
            return changes;
        }
    }
}
