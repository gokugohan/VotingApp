using Microsoft.EntityFrameworkCore;
using VotingApp.Domain.Elections;
using VotingApp.Domain.Entities;

namespace VotingApp.Infrastructure.Persistence.Configurations
{
    /// <summary>
    /// EF mapping for the election model. Delete behaviour avoids SQL Server's "multiple cascade paths"
    /// error: an Election cascades to its Rounds and Contestants, a Round to its ResultSheets,
    /// a ResultSheet to its Entries; links back to Contestant/PollingStationArea are Restrict.
    /// </summary>
    public static class ElectionConfiguration
    {
        public static void ConfigureElections(this ModelBuilder builder)
        {
            builder.Entity<Election>(e =>
            {
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.Property(x => x.Notes).HasMaxLength(2000);
                e.Property(x => x.ElectionDate).HasColumnType("date");
                e.Property(x => x.ThresholdPercent).HasPrecision(5, 2);
                e.HasMany(x => x.Rounds).WithOne(r => r.Election).HasForeignKey(r => r.ElectionId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(x => x.Contestants).WithOne(c => c.Election).HasForeignKey(c => c.ElectionId).OnDelete(DeleteBehavior.Cascade);
                e.Property(x => x.ImportKey).HasMaxLength(100);
                e.HasIndex(x => x.ImportKey).IsUnique().HasFilter("[ImportKey] IS NOT NULL");
                e.Ignore(x => x.IsImported);
            });

            builder.Entity<ElectionRound>(e =>
            {
                e.Property(x => x.VotingDate).HasColumnType("date");
                e.HasIndex(x => new { x.ElectionId, x.Number }).IsUnique();
                e.HasMany(x => x.ResultSheets).WithOne(s => s.ElectionRound).HasForeignKey(s => s.ElectionRoundId).OnDelete(DeleteBehavior.Cascade);
                e.Property(x => x.SourceName).HasMaxLength(300);
                e.Property(x => x.SourceUrl).HasMaxLength(500);
                e.Property(x => x.SourceNote).HasMaxLength(2000);
            });

            builder.Entity<Contestant>(e =>
            {
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.Property(x => x.Acronym).HasMaxLength(30);
                e.Property(x => x.LogoPath).HasMaxLength(300);
                e.Property(x => x.Description).HasMaxLength(2000);
                e.Property(x => x.MembersSource).HasMaxLength(300);
                e.Property(x => x.MembersSourceUrl).HasMaxLength(500);
                e.HasIndex(x => new { x.ElectionId, x.Name }).IsUnique();
                e.HasOne(x => x.Candidate).WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Party).WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Restrict);
                e.HasMany(x => x.ListCandidates).WithOne(l => l.Contestant).HasForeignKey(l => l.ContestantId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(x => x.Members).WithOne(m => m.Contestant).HasForeignKey(m => m.ContestantId).OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<CoalitionMember>(e =>
            {
                e.HasOne(x => x.Party).WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Restrict);
                e.HasIndex(x => new { x.ContestantId, x.PartyId }).IsUnique();
                e.HasIndex(x => x.PartyId);
            });

            builder.Entity<RoundContestant>(e =>
            {
                e.HasKey(x => new { x.ElectionRoundId, x.ContestantId });
                e.HasOne(x => x.ElectionRound).WithMany(r => r.Contestants).HasForeignKey(x => x.ElectionRoundId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Contestant).WithMany().HasForeignKey(x => x.ContestantId).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<PartyListCandidate>(e =>
            {
                e.Property(x => x.FullName).IsRequired().HasMaxLength(200);
                e.Property(x => x.StepDownNote).HasMaxLength(500);
                e.Ignore(x => x.HasSteppedDown);
                e.HasIndex(x => new { x.ContestantId, x.Position, x.IsSubstitute }).IsUnique();
            });

            builder.Entity<ResultSheet>(e =>
            {
                e.Property(x => x.RowVersion).IsRowVersion();
                e.Property(x => x.ScanPath).HasMaxLength(300);
                e.Property(x => x.Notes).HasMaxLength(2000);
                e.Property(x => x.EnteredByUserId).HasMaxLength(450);
                e.Property(x => x.VerifiedByUserId).HasMaxLength(450);
                e.Property(x => x.ApprovedByUserId).HasMaxLength(450);
                e.Property(x => x.LockedByUserId).HasMaxLength(450);
                e.Property(x => x.LastMismatchFields).HasMaxLength(1000);
                // One sheet per polling station per round.
                e.HasIndex(x => new { x.ElectionRoundId, x.PollingStationAreaId }).IsUnique();
                e.HasIndex(x => new { x.ElectionRoundId, x.Status });
                e.HasOne(x => x.PollingStationArea).WithMany().HasForeignKey(x => x.PollingStationAreaId).OnDelete(DeleteBehavior.Restrict);
                e.HasMany(x => x.Entries).WithOne(en => en.ResultSheet).HasForeignKey(en => en.ResultSheetId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(x => x.Corrections).WithOne(c => c.ResultSheet).HasForeignKey(c => c.ResultSheetId).OnDelete(DeleteBehavior.Restrict);
                e.Ignore(x => x.IsAnnulled);
                e.Ignore(x => x.IsCounted);
            });

            builder.Entity<ImportedResult>(e =>
            {
                e.Property(x => x.UnitCode).IsRequired().HasMaxLength(20);
                e.Property(x => x.UnitName).IsRequired().HasMaxLength(100);
                e.HasIndex(x => new { x.ElectionRoundId, x.UnitCode }).IsUnique();
                e.HasOne(x => x.ElectionRound).WithMany(r => r.ImportedResults).HasForeignKey(x => x.ElectionRoundId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(x => x.Entries).WithOne(en => en.ImportedResult).HasForeignKey(en => en.ImportedResultId).OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<ImportedResultEntry>(e =>
            {
                e.HasIndex(x => new { x.ImportedResultId, x.ContestantId }).IsUnique();
                e.HasOne(x => x.Contestant).WithMany().HasForeignKey(x => x.ContestantId).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<ResultSheetCorrection>(e =>
            {
                e.Property(x => x.Reference).IsRequired().HasMaxLength(200);
                e.Property(x => x.Reason).IsRequired().HasMaxLength(1000);
                e.Property(x => x.Before).IsRequired();
                e.Property(x => x.After).IsRequired();
                e.Property(x => x.CorrectedByUserId).HasMaxLength(450);
                e.HasIndex(x => new { x.ResultSheetId, x.CorrectedAt });
            });

            builder.Entity<ResultSheetEntry>(e =>
            {
                e.HasIndex(x => new { x.ResultSheetId, x.ContestantId }).IsUnique();
                e.HasOne(x => x.Contestant).WithMany().HasForeignKey(x => x.ContestantId).OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<SheetSubmission>(e =>
            {
                e.HasKey(x => x.Id);
                e.Property(x => x.Id).ValueGeneratedNever(); // id comes from the device
                e.Property(x => x.UserId).IsRequired().HasMaxLength(450);
                e.Property(x => x.Outcome).IsRequired().HasMaxLength(20);
                e.Property(x => x.Message).HasMaxLength(1000);
                e.HasIndex(x => new { x.ElectionRoundId, x.PollingStationAreaId });
            });

            builder.Entity<Party>(e =>
            {
                e.Property(x => x.Name).IsRequired().HasMaxLength(200);
                e.Property(x => x.Acronym).HasMaxLength(30);
                e.Property(x => x.Notes).HasMaxLength(2000);
                e.HasIndex(x => x.Name).IsUnique();
            });

            builder.Entity<ElectionStation>(e =>
            {
                e.Property(x => x.StationName).IsRequired().HasMaxLength(200);
                e.Property(x => x.AreaId).IsRequired().HasMaxLength(450);
                e.Property(x => x.VillageName).HasMaxLength(200);
                e.Property(x => x.AdministrativePostId).HasMaxLength(450);
                e.Property(x => x.AdministrativePostName).HasMaxLength(200);
                e.Property(x => x.MunicipalityId).IsRequired().HasMaxLength(450);
                e.Property(x => x.MunicipalityName).HasMaxLength(200);
                e.HasIndex(x => new { x.ElectionId, x.PollingStationAreaId }).IsUnique();
                e.HasIndex(x => x.PollingStationAreaId);
                e.HasOne(x => x.Election).WithMany().HasForeignKey(x => x.ElectionId).OnDelete(DeleteBehavior.Cascade);
            });

            builder.Entity<UserAreaAssignment>(e =>
            {
                e.Property(x => x.UserId).IsRequired().HasMaxLength(450);
                e.Property(x => x.MunicipalityId).IsRequired();
                e.HasIndex(x => new { x.UserId, x.MunicipalityId }).IsUnique();
                e.HasOne(x => x.Municipality).WithMany().HasForeignKey(x => x.MunicipalityId).OnDelete(DeleteBehavior.Cascade);
            });

            // Legacy table: one row per candidate per polling station. Enforced so concurrent
            // SaveVote calls can't create duplicates (the second insert fails and is reported).
            builder.Entity<Vote>().HasIndex(x => new { x.CandidateId, x.PollingStationAreaId }).IsUnique();
        }
    }
}
