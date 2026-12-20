using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Common.Persistence.Messaging.Migrations
{
    /// <inheritdoc />
    public partial class DropLegacyJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Drops the legacy job queue and its schema (with the removed context's migration history). Refuses while the
            // queue still holds Pending/Running rows: they would be lost for good (FR-142). The lock, held by the migration
            // transaction until the drop commits, stops a row written after the check from being dropped unseen. Guarded by
            // to_regclass so a database that never had the schema passes.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF to_regclass('jobs."DispatchJobs"') IS NOT NULL THEN
                        LOCK TABLE jobs."DispatchJobs" IN ACCESS EXCLUSIVE MODE;
                        IF EXISTS (SELECT 1 FROM jobs."DispatchJobs" WHERE "Status" IN ('Pending', 'Running')) THEN
                            RAISE EXCEPTION 'The legacy job queue in schema jobs still has pending or running rows; let the previous release drain it before deploying this one (FR-142).';
                        END IF;
                    END IF;
                END $$;
                """);

            migrationBuilder.Sql("DROP SCHEMA IF EXISTS jobs CASCADE;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The queue is gone for good: its rows were already delivered by the consumers that replaced it.
        }
    }
}
