using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Geography;
using VotingApp.Domain.Entities;
using Xunit;

namespace VotingApp.Tests
{
    /// <summary>The administrative areas shipped with the application: a sound tree, loaded without deleting anything.</summary>
    public class AreaImportTests
    {
        [Fact]
        public void Dataset_is_the_full_tree_of_municipalities_posts_and_sucos()
        {
            var areas = AreaImporter.Dataset().Areas;
            Assert.Equal(13, areas.Count(a => a.Level == AreaHierarchy.Municipality));
            Assert.Equal(65, areas.Count(a => a.Level == AreaHierarchy.AdministrativePost));
            Assert.Equal(442, areas.Count(a => a.Level == AreaHierarchy.Village));
            Assert.Equal(areas.Count, areas.Select(a => a.Code).Distinct().Count());

            var byCode = areas.ToDictionary(a => a.Code);
            Assert.All(areas.Where(a => a.Level == AreaHierarchy.Municipality), m => Assert.Null(m.Parent));
            Assert.All(areas.Where(a => a.Level > AreaHierarchy.Municipality), a =>
            {
                Assert.True(byCode.TryGetValue(a.Parent, out var parent), a.Code + " has no parent");
                Assert.Equal(a.Level - 1, parent.Level);
                Assert.StartsWith(a.Parent, a.Code);
            });
            Assert.All(areas, a => Assert.False(string.IsNullOrWhiteSpace(a.Name) || a.Name.Contains('\\'), a.Code));

            // The same codes as the results map and the published results.
            Assert.Equal("Ainaro", byCode["TLS001"].Name);
            Assert.Equal("Aileu", byCode["TLS002"].Name);
            Assert.Equal("Dili", byCode["TLS006"].Name);
            Assert.Equal("Oe-Cusse Ambeno (RAEOA)", byCode["TLS012"].Name);
            Assert.Equal("Bado-Ho'o", byCode["TLS003006001"].Name);
        }

        [Fact]
        public async Task Import_adds_missing_areas_corrects_names_and_deletes_nothing()
        {
            var f = new Fixture();
            // The fixture numbers municipalities alphabetically (TLS001 "Aileu", TLS002 "Ainaro") and has its own posts.
            f.Db.Areas.Add(new Area { Id = "TLS001001", Name = "Wrong level", ParentId = "TLS001", Level = AreaHierarchy.Village });
            await f.Db.SaveChangesAsync();
            var kept = await f.Db.Areas.Select(a => a.Id).ToListAsync();

            var importer = new AreaImporter(f.Db, f.Results);
            var result = await importer.ImportAsync();

            var dataset = AreaImporter.Dataset().Areas;
            Assert.Equal("Ainaro", (await f.Db.Areas.FindAsync("TLS001")).Name);
            Assert.Equal("Aileu", (await f.Db.Areas.FindAsync("TLS002")).Name);
            Assert.True(result.Renamed >= 2);
            var conflict = Assert.Single(result.Conflicts);
            Assert.StartsWith("TLS001001:", conflict);
            Assert.Equal("Wrong level", (await f.Db.Areas.FindAsync("TLS001001")).Name);

            var codes = await f.Db.Areas.Select(a => a.Id).ToListAsync();
            Assert.All(dataset, a => Assert.Contains(a.Code, codes));
            Assert.All(kept, id => Assert.Contains(id, codes));
            Assert.Equal(dataset.Count, result.Added + result.Renamed + result.Unchanged + result.Conflicts.Count);

            var again = await importer.ImportAsync();
            Assert.Equal(0, again.Added + again.Renamed);
        }
    }
}
