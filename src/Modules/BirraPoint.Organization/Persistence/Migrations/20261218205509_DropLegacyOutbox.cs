using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropLegacyOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Refuse to drop a legacy outbox that still holds undelivered rows: they would be lost for good (FR-128).
            // The lock, held by the migration transaction until the drop commits, stops a row written after the check
            // from being dropped unseen.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    LOCK TABLE organization."OutboxMessages" IN ACCESS EXCLUSIVE MODE;
                    IF EXISTS (SELECT 1 FROM organization."OutboxMessages" WHERE "Status" IN ('Pending', 'Delivering')) THEN
                        RAISE EXCEPTION 'The legacy outbox in schema organization still has pending or in-flight rows; let the previous release drain it before deploying this one (FR-128).';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "InboxMessages",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "OutboxMessages",
                schema: "organization");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InboxMessages",
                schema: "organization",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Handler = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organization_InboxMessages", x => new { x.EventId, x.Handler });
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LeaseOwner = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organization_OutboxMessages", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_organization_InboxMessages_ProcessedAt",
                schema: "organization",
                table: "InboxMessages",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_organization_OutboxMessages_Status_LeaseExpiresAt",
                schema: "organization",
                table: "OutboxMessages",
                columns: new[] { "Status", "LeaseExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_organization_OutboxMessages_Status_NextAttemptAt",
                schema: "organization",
                table: "OutboxMessages",
                columns: new[] { "Status", "NextAttemptAt" });
        }
    }
}
