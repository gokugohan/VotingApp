using System;
using System.Collections.Generic;

namespace VotingApp.ViewModels
{
    /// <summary>A polling station with the municipality, administrative post and village (suco) it is in.</summary>
    public sealed record StationRow(Guid Id, string Name, string VillageId, string Village, string PostId, string Post, string MunicipalityId, string Municipality);

    /// <summary>How many posts, sucos and polling stations a municipality has, and how many sucos have a station.</summary>
    public sealed record MunicipalityCoverage(string Id, string Name, int Posts, int Sucos, int SucosWithStations, int Stations);

    /// <summary>
    /// The register of polling stations: an overview by municipality, then one municipality with its stations
    /// under administrative post and suco, or the stations that match a search; 100 stations a page.
    /// </summary>
    public sealed class StationRegisterPage
    {
        public const int PageSize = 100;
        public IReadOnlyList<MunicipalityCoverage> Municipalities { get; init; }
        public string MunicipalityId { get; init; }
        public string MunicipalityName { get; init; }
        public IReadOnlyList<(string Id, string Name)> Posts { get; init; }
        public string PostId { get; init; }
        public string Query { get; init; }
        /// <summary>Every station that matches; the page shows <see cref="Shown"/>.</summary>
        public IReadOnlyList<StationRow> Matches { get; init; }
        public IReadOnlyList<StationRow> Shown { get; init; }
        public int Page { get; init; }
        public int Pages => Math.Max(1, (Matches.Count + PageSize - 1) / PageSize);
        /// <summary>Sucos of the municipality (or post) with no polling station, for staff who manage the register.</summary>
        public IReadOnlyList<string> SucosWithoutStation { get; init; }
        public bool IsOverview => MunicipalityId == null && string.IsNullOrEmpty(Query);
    }
}
