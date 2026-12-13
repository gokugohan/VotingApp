using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VotingApp.Application.Geography;
using VotingApp.Application.Security;
using VotingApp.Domain.Entities;
using VotingApp.Models;

namespace VotingApp.Controllers
{
    public class AreasController : BaseController
    {
        private readonly AreaService areas;

        public AreasController(AreaService areas) => this.areas = areas;

        [AllowAnonymous]
        public async Task<IActionResult> Index()
        {
            var ct = HttpContext.RequestAborted;
            return View(new IndexAreaModel
            {
                Municipalities = await areas.GetByLevelAsync(AreaHierarchy.Municipality, ct),
                AdministrativePosts = await areas.GetByLevelAsync(AreaHierarchy.AdministrativePost, ct),
                Villages = await areas.GetByLevelAsync(AreaHierarchy.Village, ct),
            });
        }

        /// <summary>Loads the administrative areas shipped with the application: adds missing ones, corrects names.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Policy = Permissions.ManageAreas)]
        public async Task<IActionResult> Import([FromServices] AreaImporter importer)
        {
            var result = await importer.ImportAsync(HttpContext.RequestAborted);
            var added = result.Added;
            var renamed = result.Renamed;
            if (added + renamed == 0)
                Flash("Nothing to import: every administrative area is already there.");
            else
                Flash($"Administrative areas imported: {added} added, {renamed} names corrected.");
            if (result.Conflicts.Count > 0)
            {
                var conflicts = result.Conflicts.Count;
                Flash($"{conflicts} areas were left unchanged because they are placed differently here: check them before using them.", error: true);
            }
            return RedirectToAction(nameof(Index));
        }

        [AllowAnonymous]
        public async Task<IActionResult> GetMunicipalities() =>
            Json(new { data = await areas.GetMunicipalitiesAsync(HttpContext.RequestAborted) });

        [AllowAnonymous]
        public async Task<IActionResult> GetArea(int level, string parentId) =>
            Json(new { data = await areas.GetChildrenAsync(level, parentId, HttpContext.RequestAborted) });

        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id)) return NotFound();
            var area = await areas.GetAsync(id, HttpContext.RequestAborted);
            return area == null ? NotFound() : View(area);
        }
    }
}
