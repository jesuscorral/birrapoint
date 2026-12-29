using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveJudgeProvisioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A judge without an account can no longer exist (FR-328). There is nothing to link one to, so the upgrade
            // stops here, before any change, instead of deleting data on its own (FR-329).
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM organization."Judges" WHERE "KeycloakUserId" IS NULL) THEN
                        RAISE EXCEPTION 'This version cannot upgrade a database that holds judges without an account.'
                            USING HINT = 'Reset the database: in the Aspire dashboard, the "db" resource, "Reset database". It deletes its data.';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropTable(
                name: "Invitations",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "JudgeImportRows",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "JudgeImportBatches",
                schema: "organization");

            migrationBuilder.DropIndex(
                name: "IX_Judges_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Judges");

            migrationBuilder.AlterColumn<string>(
                name: "KeycloakUserId",
                schema: "organization",
                table: "Judges",
                type: "character varying(255)",
                maxLength: 255,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Judges_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Judges",
                columns: new[] { "CompetitionId", "KeycloakUserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Judges_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Judges");

            migrationBuilder.AlterColumn<string>(
                name: "KeycloakUserId",
                schema: "organization",
                table: "Judges",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255);

            migrationBuilder.CreateTable(
                name: "Invitations",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    JudgeId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SendQueuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Invitations_Judges_JudgeId",
                        column: x => x.JudgeId,
                        principalSchema: "organization",
                        principalTable: "Judges",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JudgeImportBatches",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JudgeImportBatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JudgeImportBatches_Competitions_CompetitionId",
                        column: x => x.CompetitionId,
                        principalSchema: "organization",
                        principalTable: "Competitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JudgeImportRows",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BjcpId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    BjcpRank = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    JudgeImportBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Preferences = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PreferredCategory = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RowNumber = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JudgeImportRows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JudgeImportRows_JudgeImportBatches_JudgeImportBatchId",
                        column: x => x.JudgeImportBatchId,
                        principalSchema: "organization",
                        principalTable: "JudgeImportBatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Judges_CompetitionId_KeycloakUserId",
                schema: "organization",
                table: "Judges",
                columns: new[] { "CompetitionId", "KeycloakUserId" },
                unique: true,
                filter: "\"KeycloakUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_JudgeId",
                schema: "organization",
                table: "Invitations",
                column: "JudgeId");

            migrationBuilder.CreateIndex(
                name: "IX_JudgeImportBatches_CompetitionId",
                schema: "organization",
                table: "JudgeImportBatches",
                column: "CompetitionId",
                unique: true,
                filter: "\"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_JudgeImportRows_JudgeImportBatchId_RowNumber",
                schema: "organization",
                table: "JudgeImportRows",
                columns: new[] { "JudgeImportBatchId", "RowNumber" },
                unique: true);
        }
    }
}
