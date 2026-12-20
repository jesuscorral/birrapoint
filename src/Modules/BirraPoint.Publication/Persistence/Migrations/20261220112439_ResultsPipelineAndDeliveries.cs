using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Publication.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResultsPipelineAndDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ResultEmailDeliveries",
                schema: "publication",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParticipantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResultEmailDeliveries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ResultsPipelines",
                schema: "publication",
                columns: table => new
                {
                    CompetitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SheetsStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ArchiveStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PendingRefreshEntryIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResultsPipelines", x => x.CompetitionId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResultEmailDeliveries_CompetitionId_ParticipantId",
                schema: "publication",
                table: "ResultEmailDeliveries",
                columns: new[] { "CompetitionId", "ParticipantId" },
                unique: true);

            // Dispatch history of finalized competitions stays visible and work pending in the legacy queue keeps its place
            // (FR-137, FR-142): one delivery per participant from its SendResultEmail job (a Running job is copied as Pending,
            // the forwarder republishes it) and one pipeline row per competition from its GeneratePdfs and BundleZip jobs. The
            // table exists only while the legacy queue does, so the statements run only then; rerunning inserts nothing twice.
            migrationBuilder.Sql(
                """
                DO $backfill$
                BEGIN
                    IF to_regclass('jobs."DispatchJobs"') IS NOT NULL THEN
                        EXECUTE $sql$
                            INSERT INTO publication."ResultEmailDeliveries"
                                ("Id", "CompetitionId", "ParticipantId", "Status", "Attempts", "LastError", "SentAt", "CreatedAt", "UpdatedAt")
                            SELECT gen_random_uuid(), latest."CompetitionId", latest."ParticipantId",
                                   CASE WHEN latest."Status" = 'Running' THEN 'Pending' ELSE latest."Status" END,
                                   latest."Attempts", latest."LastError",
                                   CASE WHEN latest."Status" = 'Completed' THEN latest."UpdatedAt" END,
                                   now(), now()
                            FROM (
                                SELECT DISTINCT ON (j."CompetitionId", p."ParticipantId")
                                       j."CompetitionId", p."ParticipantId", j."Status", j."Attempts", j."LastError", j."UpdatedAt"
                                FROM jobs."DispatchJobs" AS j
                                CROSS JOIN LATERAL (
                                    SELECT CASE WHEN j."Type" = 'SendResultEmail' THEN (j."PayloadJson" ->> 'ParticipantId')::uuid END AS "ParticipantId"
                                ) AS p
                                WHERE j."Type" = 'SendResultEmail' AND p."ParticipantId" IS NOT NULL
                                ORDER BY j."CompetitionId", p."ParticipantId", j."CreatedAt" DESC
                            ) AS latest
                            ON CONFLICT ("CompetitionId", "ParticipantId") DO NOTHING
                        $sql$;

                        EXECUTE $sql$
                            INSERT INTO publication."ResultsPipelines"
                                ("CompetitionId", "SheetsStatus", "ArchiveStatus", "PendingRefreshEntryIds", "CreatedAt", "UpdatedAt")
                            SELECT g."CompetitionId",
                                   CASE WHEN g."Status" = 'Running' THEN 'Pending' ELSE g."Status" END,
                                   COALESCE(
                                       (SELECT CASE WHEN b."Status" = 'Running' THEN 'Pending' ELSE b."Status" END
                                        FROM jobs."DispatchJobs" AS b
                                        WHERE b."Type" = 'BundleZip' AND b."CompetitionId" = g."CompetitionId"
                                        ORDER BY b."CreatedAt" DESC
                                        LIMIT 1),
                                       'Pending'),
                                   '{}', now(), now()
                            FROM (
                                SELECT DISTINCT ON (j."CompetitionId") j."CompetitionId", j."Status"
                                FROM jobs."DispatchJobs" AS j
                                WHERE j."Type" = 'GeneratePdfs'
                                ORDER BY j."CompetitionId", j."CreatedAt" DESC
                            ) AS g
                            ON CONFLICT ("CompetitionId") DO NOTHING
                        $sql$;
                    END IF;
                END
                $backfill$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResultEmailDeliveries",
                schema: "publication");

            migrationBuilder.DropTable(
                name: "ResultsPipelines",
                schema: "publication");
        }
    }
}
