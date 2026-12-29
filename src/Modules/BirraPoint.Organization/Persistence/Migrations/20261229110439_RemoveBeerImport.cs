using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveBeerImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A participant without an account can no longer exist (FR-335). There is nothing to link one to, so the upgrade
            // stops here, before any change, instead of deleting data on its own (FR-336).
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM organization."Participants" WHERE "KeycloakUserId" IS NULL) THEN
                        RAISE EXCEPTION 'This version cannot upgrade a database that holds participants without an account.'
                            USING HINT = 'Reset the database: in the Aspire dashboard, the "db" resource, "Reset database". It deletes its data.';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropTable(
                name: "ImportRows",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "ImportBatches",
                schema: "organization");

            migrationBuilder.AlterColumn<string>(
                name: "KeycloakUserId",
                schema: "organization",
                table: "Participants",
                type: "character varying(255)",
                maxLength: 255,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "KeycloakUserId",
                schema: "organization",
                table: "Participants",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(255)",
                oldMaxLength: 255);

            migrationBuilder.CreateTable(
                name: "ImportBatches",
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
                    table.PrimaryKey("PK_ImportBatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ImportBatches_Competitions_CompetitionId",
                        column: x => x.CompetitionId,
                        principalSchema: "organization",
                        principalTable: "Competitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ImportRows",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AbvPercent = table.Column<decimal>(type: "numeric(4,2)", nullable: true),
                    AcceMemberNumberText = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ImportBatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    BeerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    BottlingDate = table.Column<DateOnly>(type: "date", nullable: true),
                    BrewDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CategoryText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    EntryInstructions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Hops = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Malts = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    OtherIngredients = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ParticipantEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    ParticipantName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ResolvedCompetitionCategoryId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedStyleCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    RowNumber = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    StyleText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Yeast = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportRows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ImportRows_ImportBatches_ImportBatchId",
                        column: x => x.ImportBatchId,
                        principalSchema: "organization",
                        principalTable: "ImportBatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ImportBatches_CompetitionId",
                schema: "organization",
                table: "ImportBatches",
                column: "CompetitionId",
                unique: true,
                filter: "\"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_ImportRows_ImportBatchId_RowNumber",
                schema: "organization",
                table: "ImportRows",
                columns: new[] { "ImportBatchId", "RowNumber" },
                unique: true);
        }
    }
}
