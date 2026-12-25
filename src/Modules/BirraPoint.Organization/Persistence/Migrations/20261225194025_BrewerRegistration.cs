using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BrewerRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ConsentAt",
                schema: "organization",
                table: "Participants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConsentVersion",
                schema: "organization",
                table: "Participants",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KeycloakUserId",
                schema: "organization",
                table: "Participants",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                schema: "organization",
                table: "BeerEntries",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Registered");

            migrationBuilder.AddColumn<Guid>(
                name: "SubmissionId",
                schema: "organization",
                table: "BeerEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BrewerProfiles",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    KeycloakUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    FullName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AcceMemberNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrewerProfiles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Participants_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Participants",
                columns: new[] { "CompetitionId", "KeycloakUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BeerEntries_SubmissionId",
                schema: "organization",
                table: "BeerEntries",
                column: "SubmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_BrewerProfiles_KeycloakUserId",
                schema: "organization",
                table: "BrewerProfiles",
                column: "KeycloakUserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrewerProfiles",
                schema: "organization");

            migrationBuilder.DropIndex(
                name: "IX_Participants_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Participants");

            migrationBuilder.DropIndex(
                name: "IX_BeerEntries_SubmissionId",
                schema: "organization",
                table: "BeerEntries");

            migrationBuilder.DropColumn(
                name: "ConsentAt",
                schema: "organization",
                table: "Participants");

            migrationBuilder.DropColumn(
                name: "ConsentVersion",
                schema: "organization",
                table: "Participants");

            migrationBuilder.DropColumn(
                name: "KeycloakUserId",
                schema: "organization",
                table: "Participants");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "organization",
                table: "BeerEntries");

            migrationBuilder.DropColumn(
                name: "SubmissionId",
                schema: "organization",
                table: "BeerEntries");
        }
    }
}
