using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvitationSendQueuedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SendQueuedAt",
                schema: "organization",
                table: "Invitations",
                type: "timestamp with time zone",
                nullable: true);

            // A SendInvitation job still Pending or Running in the legacy queue means the send was queued: mark it, so
            // Notify does not queue it again and the consumer sends it once the old worker forwards the job (FR-142).
            // The table only exists while the legacy queue does, so the statement runs only then.
            migrationBuilder.Sql(
                """
                DO $backfill$
                BEGIN
                    IF to_regclass('jobs."DispatchJobs"') IS NOT NULL THEN
                        EXECUTE $sql$
                            UPDATE organization."Invitations" AS i
                            SET "SendQueuedAt" = now()
                            WHERE i."SendQueuedAt" IS NULL
                              AND EXISTS (
                                  SELECT 1 FROM jobs."DispatchJobs" AS j
                                  WHERE j."Type" = 'SendInvitation'
                                    AND j."Status" IN ('Pending', 'Running')
                                    AND CASE WHEN j."Type" = 'SendInvitation' THEN (j."PayloadJson" ->> 'JudgeId')::uuid END = i."JudgeId")
                        $sql$;
                    END IF;
                END
                $backfill$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SendQueuedAt",
                schema: "organization",
                table: "Invitations");
        }
    }
}
