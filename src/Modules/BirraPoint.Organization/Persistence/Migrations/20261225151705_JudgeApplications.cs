using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JudgeApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JudgeApplications",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    KeycloakUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BjcpRank = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    BjcpId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    PreferredCategory = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Preferences = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JudgeApplications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JudgeApplications_Competitions_CompetitionId",
                        column: x => x.CompetitionId,
                        principalSchema: "organization",
                        principalTable: "Competitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JudgeProfiles",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    KeycloakUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    BjcpRank = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    BjcpId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    PreferredCategory = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Preferences = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JudgeProfiles", x => x.Id);
                });

            // The index below allows one record per account and competition. Today one account can hold two (it changed
            // its email and the organizer had added both). The last one linked keeps the account; the others stay as
            // judges without one, so no row, seat or evaluation is lost.
            migrationBuilder.Sql(
                """
                UPDATE organization."Judges" AS judge
                SET "KeycloakUserId" = NULL
                FROM (
                    SELECT "Id", row_number() OVER (
                        PARTITION BY "CompetitionId", "KeycloakUserId" ORDER BY "UpdatedAt" DESC, "Id" DESC) AS position
                    FROM organization."Judges"
                    WHERE "KeycloakUserId" IS NOT NULL
                ) AS ranked
                WHERE ranked."Id" = judge."Id" AND ranked.position > 1;
                """);

            // FR-226: the flag no longer depends on table seats. Competitions that are being tasted or have finished
            // keep the flags their results were built with.
            migrationBuilder.Sql(
                """
                UPDATE organization."BeerEntries" AS entry
                SET "NotValidForBos" = EXISTS (
                    SELECT 1
                    FROM organization."Judges" AS judge
                    WHERE judge."CompetitionId" = entry."CompetitionId"
                      AND (EXISTS (
                              SELECT 1 FROM organization."Participants" AS participant
                              WHERE participant."Id" = entry."ParticipantId" AND lower(participant."Email") = lower(judge."Email"))
                          OR EXISTS (
                              SELECT 1 FROM organization."EntryCollaborators" AS collaborator
                              WHERE collaborator."BeerEntryId" = entry."Id" AND lower(collaborator."Email") = lower(judge."Email"))))
                FROM organization."Competitions" AS competition
                WHERE competition."Id" = entry."CompetitionId" AND competition."State" IN ('Draft', 'Active');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Judges_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Judges",
                columns: new[] { "CompetitionId", "KeycloakUserId" },
                unique: true,
                filter: "\"KeycloakUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_JudgeApplications_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "JudgeApplications",
                columns: new[] { "CompetitionId", "KeycloakUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JudgeApplications_KeycloakUserId",
                schema: "organization",
                table: "JudgeApplications",
                column: "KeycloakUserId");

            migrationBuilder.CreateIndex(
                name: "IX_JudgeProfiles_KeycloakUserId",
                schema: "organization",
                table: "JudgeProfiles",
                column: "KeycloakUserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JudgeApplications",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "JudgeProfiles",
                schema: "organization");

            migrationBuilder.DropIndex(
                name: "IX_Judges_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Judges");
        }
    }
}
