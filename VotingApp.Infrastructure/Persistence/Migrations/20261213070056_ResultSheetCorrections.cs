using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VotingApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResultSheetCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AnnulledAt",
                table: "ResultSheets",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastCorrectedAt",
                table: "ResultSheets",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ResultSheetCorrections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResultSheetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Basis = table.Column<int>(type: "int", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Before = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    After = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrectedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CorrectedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResultSheetCorrections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResultSheetCorrections_ResultSheets_ResultSheetId",
                        column: x => x.ResultSheetId,
                        principalTable: "ResultSheets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResultSheetCorrections_ResultSheetId_CorrectedAt",
                table: "ResultSheetCorrections",
                columns: new[] { "ResultSheetId", "CorrectedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResultSheetCorrections");

            migrationBuilder.DropColumn(
                name: "AnnulledAt",
                table: "ResultSheets");

            migrationBuilder.DropColumn(
                name: "LastCorrectedAt",
                table: "ResultSheets");
        }
    }
}
