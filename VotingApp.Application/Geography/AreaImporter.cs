using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VotingApp.Application.Abstractions;
using VotingApp.Application.Elections;
using VotingApp.Domain.Entities;

namespace VotingApp.Application.Geography
{
    public sealed record AreaRecord(string Code, string Name, string Parent, int Level);

    public sealed record AreaDataset(string Source, IReadOnlyList<AreaRecord> Areas);

    /// <summary>What an import did. A conflict is an existing code at another level or under another parent: left as it is.</summary>
    public sealed record AreaImportResult(int Added, int Renamed, int Unchanged, IReadOnlyList<string> Conflicts);

    /// <summary>
    /// Loads the administrative areas of Timor-Leste shipped with the application (13 municipalities, 65 administrative
    /// posts, 442 sucos; built by ops/areas/build_areas.py). Adds what is missing and corrects names of existing codes;
    /// never deletes, because polling stations and staff assignments point at areas. Running it again changes nothing.
    /// </summary>
    public class AreaImporter
    {
        private const string ResourceName = "VotingApp.Application.Geography.Data.tl-areas.json";

        private readonly IAppDbContext db;
        private readonly ElectionResultsService results;

        public AreaImporter(IAppDbContext db, ElectionResultsService results)
        {
            this.db = db;
            this.results = results;
        }

        public static AreaDataset Dataset()
        {
            using var stream = typeof(AreaImporter).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"Embedded resource {ResourceName} not found.");
            using var json = JsonDocument.Parse(stream);
            var root = json.RootElement;
            var areas = root.GetProperty("areas").EnumerateArray()
                .Select(a => new AreaRecord(
                    a.GetProperty("code").GetString(),
                    a.GetProperty("name").GetString(),
                    a.GetProperty("parent").ValueKind == JsonValueKind.Null ? null : a.GetProperty("parent").GetString(),
                    a.GetProperty("level").GetInt32()))
                .ToList();
            return new AreaDataset(root.GetProperty("source").GetString(), areas);
        }

        public async Task<AreaImportResult> ImportAsync(CancellationToken ct = default)
        {
            var dataset = Dataset();
            var existing = await db.Areas.ToDictionaryAsync(a => a.Id, ct);
            int added = 0, renamed = 0, unchanged = 0;
            var conflicts = new List<string>();

            // Parents first, so every new area's parent exists when it is added.
            foreach (var record in dataset.Areas.OrderBy(a => a.Level))
            {
                if (existing.TryGetValue(record.Code, out var area))
                {
                    if (area.Level != record.Level || !string.Equals(area.ParentId, record.Parent, StringComparison.Ordinal))
                    {
                        conflicts.Add($"{record.Code}: level {area.Level} under {area.ParentId ?? "-"} here, level {record.Level} under {record.Parent ?? "-"} in the dataset");
                    }
                    else if (area.Name != record.Name)
                    {
                        area.Name = record.Name;
                        renamed++;
                    }
                    else
                    {
                        unchanged++;
                    }
                    continue;
                }
                var created = new Area { Id = record.Code, Name = record.Name, ParentId = record.Parent, Level = record.Level };
                db.Areas.Add(created);
                existing[record.Code] = created;
                added++;
            }

            if (added + renamed > 0)
            {
                await db.SaveChangesAsync(ct);
            }
            if (renamed > 0)
            {
                // Results show municipality names: rebuild them.
                foreach (var roundId in await db.ElectionRounds.Select(r => r.Id).ToListAsync(ct))
                {
                    results.Invalidate(roundId);
                }
            }
            return new AreaImportResult(added, renamed, unchanged, conflicts);
        }
    }
}
