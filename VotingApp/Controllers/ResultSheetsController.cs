using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VotingApp.Application.Common;
using VotingApp.Application.Elections;
using VotingApp.Application.Security;
using VotingApp.Infrastructure;
using VotingApp.Models;

namespace VotingApp.Controllers
{
    /// <summary>Polling station results sheets: entry, blind verification, approval, locking and formal correction.</summary>
    public class ResultSheetsController : BaseController
    {
        private const string AnyResultsRole =
            Permissions.EnterResults + "|" + Permissions.VerifyResults + "|" + Permissions.ApproveResults + "|" + Permissions.LockResults;

        private readonly ResultSheetService sheets;
        private readonly ElectionAdminService elections;
        private readonly ElectionResultsService results;
        private readonly SheetScanStorage scans;

        public ResultSheetsController(ResultSheetService sheets, ElectionAdminService elections,
            ElectionResultsService results, SheetScanStorage scans)
        {
            this.scans = scans;
            this.sheets = sheets;
            this.elections = elections;
            this.results = results;
        }

        /// <summary>Progress board for a round: every station in the user's scope with its sheet status.</summary>
        [Authorize(Policy = AnyResultsRole)]
        public async Task<IActionResult> Index(Guid roundId, string municipalityId = null, string show = null, string post = null, string q = null, int page = 1)
        {
            ViewData["Show"] = show;
            ViewData["Post"] = post;
            ViewData["Query"] = q?.Trim();
            ViewData["Page"] = Math.Max(1, page);
            var round = await elections.GetRoundAsync(roundId, HttpContext.RequestAborted);
            if (round == null) return NotFound();
            ViewData["Round"] = round;
            ViewData["MunicipalityId"] = municipalityId;
            ViewData["Summary"] = await results.GetSummaryAsync(roundId, Domain.Elections.ResultSheetStatus.Entered, HttpContext.RequestAborted);
            // The page narrows to the municipality itself, so its list of municipalities stays complete.
            return View(await sheets.ListStationsAsync(roundId, null, HttpContext.RequestAborted));
        }

        [Authorize(Policy = Permissions.EnterResults)]
        public async Task<IActionResult> Enter(Guid roundId, Guid stationId)
        {
            var form = await sheets.GetEntryFormAsync(roundId, stationId, HttpContext.RequestAborted);
            if (!form.Succeeded) return FailurePage(form, roundId);
            var model = form.Value.Sheet == null
                ? SheetFormModel.Blank(roundId, stationId, form.Value.Ballot)
                : SheetFormModel.From(form.Value.Sheet, form.Value.Ballot);
            return View("Sheet", new SheetPageModel { Context = form.Value, Form = model });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.EnterResults)]
        [RequestSizeLimit(SheetScanStorage.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> Enter([Bind(Prefix = "Form")] SheetFormModel model)
        {
            string scanExtension = null;
            if (model.Scan != null)
            {
                scanExtension = await SheetScanStorage.DetectAsync(model.Scan, HttpContext.RequestAborted);
                if (scanExtension == null) ModelState.AddModelError("Form.Scan", T.Message("The scan must be a JPEG, PNG or PDF file under 8 MB."));
            }
            if (ModelState.IsValid)
            {
                var result = await sheets.SubmitEntryAsync(model.RoundId, model.StationId, model.ToInput(), HttpContext.RequestAborted);
                if (result.Succeeded && scanExtension != null)
                {
                    var sheetId = await sheets.FindSheetIdAsync(model.RoundId, model.StationId, HttpContext.RequestAborted);
                    var path = await scans.SaveAsync(model.Scan, scanExtension, HttpContext.RequestAborted);
                    if (sheetId.HasValue) await sheets.AttachScanAsync(sheetId.Value, path, HttpContext.RequestAborted);
                }
                if (result.Succeeded)
                {
                    Flash(result.Value.HasErrors
                        ? "Saved, but the figures do not add up. Check the paper sheet; it cannot be approved until corrected."
                        : "Saved. A second clerk must now verify it.", error: result.Value.HasErrors);
                    return RedirectToAction(nameof(Index), new { roundId = model.RoundId });
                }
                if (result.Failure == FailureKind.Forbidden || result.Failure == FailureKind.NotFound) return FailurePage(result, model.RoundId);
                AddErrors(result);
            }
            return await RedisplayAsync(model, isVerification: false);
        }

        [Authorize(Policy = Permissions.VerifyResults)]
        public async Task<IActionResult> Verify(Guid roundId, Guid stationId)
        {
            var form = await sheets.GetEntryFormAsync(roundId, stationId, HttpContext.RequestAborted);
            if (!form.Succeeded) return FailurePage(form, roundId);
            if (form.Value.Sheet == null) return NotFound();
            // Blind entry: the first entry's figures are not shown.
            var model = SheetFormModel.Blank(roundId, stationId, form.Value.Ballot);
            model.SheetId = form.Value.Sheet.Id;
            return View("Sheet", new SheetPageModel { Context = form.Value, Form = model, IsVerification = true });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.VerifyResults)]
        public async Task<IActionResult> Verify([Bind(Prefix = "Form")] SheetFormModel model)
        {
            if (ModelState.IsValid && model.SheetId.HasValue)
            {
                var result = await sheets.SubmitVerificationAsync(model.SheetId.Value, model.ToInput(), HttpContext.RequestAborted);
                if (result.Succeeded)
                {
                    Flash(result.Value.Matched
                        ? "Verified: both entries match."
                        : $"The entries differ in: {result.Value.FieldList}. A supervisor must check the paper sheet.",
                        error: !result.Value.Matched);
                    return RedirectToAction(nameof(Index), new { roundId = model.RoundId });
                }
                if (result.Failure == FailureKind.Forbidden || result.Failure == FailureKind.NotFound) return FailurePage(result, model.RoundId);
                AddErrors(result);
            }
            return await RedisplayAsync(model, isVerification: true);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.ApproveResults)]
        public async Task<IActionResult> Approve(Guid roundId, Guid sheetId, Guid? stationId = null, string municipalityId = null)
        {
            var result = await sheets.ApproveAsync(sheetId, HttpContext.RequestAborted);
            Flash(result.Succeeded ? "Sheet approved and counted." : string.Join(" ", result.Errors), error: !result.Succeeded);
            // From the review page: back to it on failure, otherwise on to the rest of the approval queue.
            if (!result.Succeeded && stationId.HasValue) return RedirectToAction(nameof(Review), new { roundId, stationId });
            return RedirectToAction(nameof(Index), new { roundId, municipalityId, show = stationId.HasValue ? "approve" : null });
        }

        /// <summary>
        /// Approval review: the entered figures beside the scan of the signed paper sheet, which the approver
        /// compares before approving. A missing scan can be attached here without entering the figures again.
        /// </summary>
        [Authorize(Policy = Permissions.ApproveResults)]
        public async Task<IActionResult> Review(Guid roundId, Guid stationId)
        {
            var form = await sheets.GetEntryFormAsync(roundId, stationId, HttpContext.RequestAborted);
            if (!form.Succeeded) return FailurePage(form, roundId);
            if (form.Value.Sheet == null) return NotFound();
            return View(form.Value);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.ApproveResults)]
        [RequestSizeLimit(SheetScanStorage.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> AttachScan(Guid roundId, Guid stationId, Microsoft.AspNetCore.Http.IFormFile scan)
        {
            var sheetId = await sheets.FindSheetIdAsync(roundId, stationId, HttpContext.RequestAborted);
            if (sheetId == null) return NotFound();
            var extension = await SheetScanStorage.DetectAsync(scan, HttpContext.RequestAborted);
            if (extension == null)
            {
                Flash("The scan must be a JPEG, PNG or PDF file under 8 MB.", error: true);
            }
            else
            {
                var path = await scans.SaveAsync(scan, extension, HttpContext.RequestAborted);
                var result = await sheets.AttachScanAsync(sheetId.Value, path, HttpContext.RequestAborted);
                Flash(result.Succeeded ? "Scan attached." : result.Error, error: !result.Succeeded);
            }
            return RedirectToAction(nameof(Review), new { roundId, stationId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.ApproveResults)]
        public async Task<IActionResult> Reopen(Guid roundId, Guid sheetId, string reason)
        {
            var result = await sheets.ReopenAsync(sheetId, reason, HttpContext.RequestAborted);
            Flash(result.Succeeded ? "Sheet reopened for correction." : result.Error, error: !result.Succeeded);
            return RedirectToAction(nameof(Index), new { roundId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.LockResults)]
        public async Task<IActionResult> Lock(Guid roundId)
        {
            var result = await sheets.LockApprovedAsync(roundId, HttpContext.RequestAborted);
            Flash(result.Succeeded ? $"{result.Value} approved sheet(s) locked." : result.Error, error: !result.Succeeded);
            return RedirectToAction(nameof(Index), new { roundId });
        }

        // ---------- Formal corrections of locked sheets ----------

        [Authorize(Policy = Permissions.CorrectResults)]
        public async Task<IActionResult> Correct(Guid roundId, Guid sheetId)
        {
            var page = await sheets.GetCorrectionPageAsync(sheetId, HttpContext.RequestAborted);
            if (!page.Succeeded) return FailurePage(page, roundId);
            return View(new CorrectionPageModel { Page = page.Value, Form = SheetFormModel.From(page.Value.Sheet, page.Value.Ballot) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.CorrectResults)]
        public async Task<IActionResult> CorrectFigures([Bind(Prefix = "Form")] SheetFormModel form, [Bind(Prefix = "Meta")] CorrectionMetaModel meta)
        {
            if (ModelState.IsValid && form.SheetId.HasValue)
            {
                var result = await sheets.CorrectFiguresAsync(form.SheetId.Value, meta.ToInput(), form.ToInput(), HttpContext.RequestAborted);
                if (result.Succeeded)
                {
                    Flash("Correction recorded. The published results now use the corrected figures.");
                    return RedirectToAction(nameof(Correct), new { roundId = form.RoundId, sheetId = form.SheetId });
                }
                if (result.Failure == FailureKind.Forbidden || result.Failure == FailureKind.NotFound) return FailurePage(result, form.RoundId);
                AddErrors(result);
            }
            return await RedisplayCorrectionAsync(form.RoundId, form.SheetId ?? Guid.Empty, form, meta, "figures");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.CorrectResults)]
        public Task<IActionResult> Annul(Guid roundId, Guid sheetId, [Bind(Prefix = "Meta")] CorrectionMetaModel meta) =>
            AnnulmentAsync(roundId, sheetId, meta, "annul");

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.CorrectResults)]
        public Task<IActionResult> Reinstate(Guid roundId, Guid sheetId, [Bind(Prefix = "Meta")] CorrectionMetaModel meta) =>
            AnnulmentAsync(roundId, sheetId, meta, "reinstate");

        private async Task<IActionResult> AnnulmentAsync(Guid roundId, Guid sheetId, CorrectionMetaModel meta, string action)
        {
            if (ModelState.IsValid)
            {
                var result = action == "annul"
                    ? await sheets.AnnulAsync(sheetId, meta.ToInput(), HttpContext.RequestAborted)
                    : await sheets.ReinstateAsync(sheetId, meta.ToInput(), HttpContext.RequestAborted);
                if (result.Succeeded)
                {
                    Flash(action == "annul"
                        ? "The station's result is annulled and no longer counted."
                        : "The station's result is reinstated and counted again.");
                    return RedirectToAction(nameof(Correct), new { roundId, sheetId });
                }
                if (result.Failure == FailureKind.Forbidden || result.Failure == FailureKind.NotFound) return FailurePage(result, roundId);
                AddErrors(result);
            }
            return await RedisplayCorrectionAsync(roundId, sheetId, null, meta, action);
        }

        private async Task<IActionResult> RedisplayCorrectionAsync(Guid roundId, Guid sheetId, SheetFormModel form, CorrectionMetaModel meta, string submitted)
        {
            var page = await sheets.GetCorrectionPageAsync(sheetId, HttpContext.RequestAborted);
            if (!page.Succeeded) return FailurePage(page, roundId);
            if (form != null)
            {
                // Keep contestant names in sync with the ballot (only ids/votes are posted back).
                var names = page.Value.Ballot.ToDictionary(c => c.Id, c => c.Name);
                foreach (var v in form.Votes) v.Name = names.TryGetValue(v.ContestantId, out var n) ? n : v.Name;
            }
            return View("Correct", new CorrectionPageModel
            {
                Page = page.Value,
                Form = form ?? SheetFormModel.From(page.Value.Sheet, page.Value.Ballot),
                Meta = meta ?? new CorrectionMetaModel(),
                Submitted = submitted,
            });
        }

        private async Task<IActionResult> RedisplayAsync(SheetFormModel model, bool isVerification)
        {
            var form = await sheets.GetEntryFormAsync(model.RoundId, model.StationId, HttpContext.RequestAborted);
            if (!form.Succeeded) return FailurePage(form, model.RoundId);
            // Keep contestant names in sync with the ballot (only ids/votes are posted back).
            var names = form.Value.Ballot.ToDictionary(c => c.Id, c => c.Name);
            foreach (var v in model.Votes) v.Name = names.TryGetValue(v.ContestantId, out var n) ? n : v.Name;
            return View("Sheet", new SheetPageModel { Context = form.Value, Form = model, IsVerification = isVerification });
        }

        private IActionResult FailurePage(OperationResult result, Guid roundId)
        {
            if (result.Failure == FailureKind.NotFound) return NotFound();
            Flash(result.Error, error: true);
            return RedirectToAction(nameof(Index), new { roundId });
        }
    }
}
