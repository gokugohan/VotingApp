using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using VotingApp.Application.Common;
using VotingApp.Application.Geography;
using VotingApp.Application.PollingStations;
using VotingApp.Application.Security;
using VotingApp.Domain.Entities;
using VotingApp.Models;
using VotingApp.ViewModels;

namespace VotingApp.Controllers
{
    /// <summary>Polling stations placed in villages (the unit results are recorded against).</summary>
    public class PollingStationAreasController : BaseController
    {
        private readonly PollingStationService stations;
        private readonly AreaService areas;

        public PollingStationAreasController(PollingStationService stations, AreaService areas)
        {
            this.stations = stations;
            this.areas = areas;
        }

        /// <summary>
        /// The register: by municipality, then one municipality's stations under administrative post and suco.
        /// A search looks in every municipality, by station, suco or post name.
        /// </summary>
        [AllowAnonymous]
        public async Task<IActionResult> Index(string municipalityId, string post, string q, int page = 1)
        {
            var ct = HttpContext.RequestAborted;
            var municipalities = await areas.GetMunicipalitiesAsync(ct);
            var posts = (await areas.GetByLevelAsync(AreaHierarchy.AdministrativePost, ct)).ToDictionary(a => a.Id);
            var villages = (await areas.GetByLevelAsync(AreaHierarchy.Village, ct)).ToDictionary(a => a.Id);
            var names = municipalities.ToDictionary(m => m.Id, m => m.Name);

            var rows = (await stations.ListLocationsAsync(ct)).Select(l =>
            {
                villages.TryGetValue(l.AreaId ?? "", out var village);
                Area postArea = null;
                if (village?.ParentId != null) posts.TryGetValue(village.ParentId, out postArea);
                var muni = postArea?.ParentId;
                return new StationRow(l.Id, l.PollingStation?.Name ?? "", l.AreaId, village?.Name ?? l.AreaId, postArea?.Id, postArea?.Name ?? "",
                    muni, muni != null && names.TryGetValue(muni, out var n) ? n : "");
            }).OrderBy(r => r.Municipality).ThenBy(r => r.Post).ThenBy(r => r.Village).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList();

            var coverage = municipalities.OrderBy(m => m.Name).Select(m =>
            {
                var inMuni = rows.Where(r => r.MunicipalityId == m.Id).ToList();
                var mPosts = posts.Values.Where(p => p.ParentId == m.Id).Select(p => p.Id).ToHashSet();
                var mSucos = villages.Values.Count(v => v.ParentId != null && mPosts.Contains(v.ParentId));
                return new MunicipalityCoverage(m.Id, m.Name, mPosts.Count, mSucos, inMuni.Select(r => r.VillageId).Distinct().Count(), inMuni.Count);
            }).ToList();

            if (!string.IsNullOrEmpty(municipalityId) && !names.ContainsKey(municipalityId)) return NotFound();
            var query = q?.Trim();
            var matches = rows.Where(r => string.IsNullOrEmpty(municipalityId) || r.MunicipalityId == municipalityId)
                .Where(r => string.IsNullOrEmpty(post) || r.PostId == post)
                .Where(r => string.IsNullOrEmpty(query)
                    || r.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || r.Village.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || r.Post.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                .ToList();
            var pages = Math.Max(1, (matches.Count + StationRegisterPage.PageSize - 1) / StationRegisterPage.PageSize);
            page = Math.Clamp(page, 1, pages);

            var muniPosts = string.IsNullOrEmpty(municipalityId) ? new List<(string, string)>()
                : posts.Values.Where(p => p.ParentId == municipalityId).OrderBy(p => p.Name).Select(p => (p.Id, p.Name)).ToList();
            var withStation = rows.Select(r => r.VillageId).ToHashSet();
            var gaps = string.IsNullOrEmpty(municipalityId) ? new List<string>()
                : villages.Values.Where(v => v.ParentId != null && posts.TryGetValue(v.ParentId, out var p) && p.ParentId == municipalityId
                        && (string.IsNullOrEmpty(post) || v.ParentId == post) && !withStation.Contains(v.Id))
                    .OrderBy(v => v.Name).Select(v => v.Name).ToList();

            return View(new StationRegisterPage
            {
                Municipalities = coverage,
                MunicipalityId = string.IsNullOrEmpty(municipalityId) ? null : municipalityId,
                MunicipalityName = string.IsNullOrEmpty(municipalityId) ? null : names[municipalityId],
                Posts = muniPosts,
                PostId = post,
                Query = query,
                Matches = matches,
                Shown = matches.Skip((page - 1) * StationRegisterPage.PageSize).Take(StationRegisterPage.PageSize).ToList(),
                Page = page,
                SucosWithoutStation = gaps,
            });
        }

        [AllowAnonymous]
        public async Task<IActionResult> GetVotingAreasOfMunicipality(string id) =>
            Json(await stations.ListLocationsInMunicipalityAsync(id, HttpContext.RequestAborted));

        [AllowAnonymous]
        public async Task<IActionResult> GetPostAdministratives(string id) =>
            Json(await areas.GetChildrenAsync(AreaHierarchy.AdministrativePost, id, HttpContext.RequestAborted));

        [AllowAnonymous]
        public async Task<IActionResult> GetVillages(string id) =>
            Json(await areas.GetChildrenAsync(AreaHierarchy.Village, id, HttpContext.RequestAborted));

        [AllowAnonymous]
        public async Task<IActionResult> Details(Guid? id)
        {
            if (id == null) return NotFound();
            var location = await stations.GetLocationWithParentsAsync(id.Value, HttpContext.RequestAborted);
            return location == null ? NotFound() : View(location);
        }

        [Authorize(Policy = Permissions.ManagePollingStations)]
        public async Task<IActionResult> Create()
        {
            await LoadMunicipalitiesAsync();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.ManagePollingStations)]
        public async Task<IActionResult> Create([Bind("AreaId,StationName")] CreatePollingStationArea model)
        {
            if (ModelState.IsValid)
            {
                var result = await stations.CreateLocationAsync(model.AreaId, model.StationName, HttpContext.RequestAborted);
                if (result.Succeeded) return RedirectToAction(nameof(Index));
                AddErrors(result);
            }
            await LoadMunicipalitiesAsync();
            return View(model);
        }

        [Authorize(Policy = Permissions.ManagePollingStations)]
        public async Task<IActionResult> Edit(Guid? id)
        {
            if (id == null) return NotFound();
            var location = await stations.GetLocationWithParentsAsync(id.Value, HttpContext.RequestAborted);
            if (location == null) return NotFound();

            await LoadMunicipalitiesAsync(location.Municipality?.Id);
            return View(ToEditModel(location.Station));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.ManagePollingStations)]
        public async Task<IActionResult> Edit(Guid id, [Bind("Id,AreaId,StationName")] EditPollingStationArea model)
        {
            if (id != model.Id) return NotFound();
            if (ModelState.IsValid)
            {
                var result = await stations.UpdateLocationAsync(id, model.AreaId, model.StationName, HttpContext.RequestAborted);
                if (result.Succeeded) return RedirectToAction(nameof(Index));
                if (result.Failure == FailureKind.NotFound) return NotFound();
                AddErrors(result);
            }

            var location = await stations.GetLocationWithParentsAsync(id, HttpContext.RequestAborted);
            if (location == null) return NotFound();
            await LoadMunicipalitiesAsync(location.Municipality?.Id);
            var edit = ToEditModel(location.Station);
            edit.StationName = model.StationName;
            return View(edit);
        }

        [Authorize(Policy = Permissions.ManagePollingStations)]
        public async Task<IActionResult> Delete(Guid? id)
        {
            if (id == null) return NotFound();
            var location = await stations.GetLocationAsync(id.Value, HttpContext.RequestAborted);
            return location == null ? NotFound() : View(location);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.ManagePollingStations)]
        public async Task<IActionResult> DeleteConfirmed(Guid id)
        {
            var result = await stations.DeleteLocationAsync(id, HttpContext.RequestAborted);
            if (result.Succeeded) return RedirectToAction(nameof(Index));
            if (result.Failure == FailureKind.NotFound) return NotFound();
            Flash(result.Error, error: true);
            return RedirectToAction(nameof(Delete), new { id });
        }

        private async Task LoadMunicipalitiesAsync(string selected = null) =>
            ViewData["Municipalities"] = new SelectList(await areas.GetMunicipalitiesAsync(HttpContext.RequestAborted), "Id", "Name", selected);

        private static EditPollingStationArea ToEditModel(PollingStationArea station) => new()
        {
            Id = station.Id,
            PollingStationId = station.PollingStationId,
            PollingStation = station.PollingStation,
            AreaId = station.AreaId,
            Area = station.Area,
            StationName = station.PollingStation?.Name,
        };
    }
}
