using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VotingApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HistoricalResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ImportKey",
                table: "Elections",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "ElectionRounds",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SourceName",
                table: "ElectionRounds",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceNote",
                table: "ElectionRounds",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceUrl",
                table: "ElectionRounds",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ImportedResults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ElectionRoundId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    UnitName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    RegisteredVoters = table.Column<int>(type: "int", nullable: true),
                    VotesCast = table.Column<int>(type: "int", nullable: true),
                    BlankVotes = table.Column<int>(type: "int", nullable: true),
                    InvalidVotes = table.Column<int>(type: "int", nullable: true),
                    BlankOrInvalidVotes = table.Column<int>(type: "int", nullable: true),
                    RejectedVotes = table.Column<int>(type: "int", nullable: true),
                    AbandonedVotes = table.Column<int>(type: "int", nullable: true),
                    PollingCentres = table.Column<int>(type: "int", nullable: true),
                    PollingStations = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportedResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ImportedResults_ElectionRounds_ElectionRoundId",
                        column: x => x.ElectionRoundId,
                        principalTable: "ElectionRounds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ImportedResultEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ImportedResultId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContestantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Votes = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportedResultEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ImportedResultEntries_Contestants_ContestantId",
                        column: x => x.ContestantId,
                        principalTable: "Contestants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ImportedResultEntries_ImportedResults_ImportedResultId",
                        column: x => x.ImportedResultId,
                        principalTable: "ImportedResults",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Elections_ImportKey",
                table: "Elections",
                column: "ImportKey",
                unique: true,
                filter: "[ImportKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ImportedResultEntries_ContestantId",
                table: "ImportedResultEntries",
                column: "ContestantId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportedResultEntries_ImportedResultId_ContestantId",
                table: "ImportedResultEntries",
                columns: new[] { "ImportedResultId", "ContestantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportedResults_ElectionRoundId_UnitCode",
                table: "ImportedResults",
                columns: new[] { "ElectionRoundId", "UnitCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ImportedResultEntries");

            migrationBuilder.DropTable(
                name: "ImportedResults");

            migrationBuilder.DropIndex(
                name: "IX_Elections_ImportKey",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "ImportKey",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "ElectionRounds");

            migrationBuilder.DropColumn(
                name: "SourceName",
                table: "ElectionRounds");

            migrationBuilder.DropColumn(
                name: "SourceNote",
                table: "ElectionRounds");

            migrationBuilder.DropColumn(
                name: "SourceUrl",
                table: "ElectionRounds");
        }
    }
}
