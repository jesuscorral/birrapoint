using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PaidEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PricePerBeerCents",
                schema: "organization",
                table: "Competitions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaymentId",
                schema: "organization",
                table: "BeerEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReservedUntil",
                schema: "organization",
                table: "BeerEntries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EntryPayments",
                schema: "organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParticipantId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmissionId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitPriceCents = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    StripeAccountId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CheckoutId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    CheckoutUrl = table.Column<string>(type: "text", nullable: true),
                    PayUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReservedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EntryPayments", x => x.Id);
                    table.CheckConstraint("CK_EntryPayments_Amount", "\"UnitPriceCents\" > 0 AND \"Quantity\" > 0");
                    table.ForeignKey(
                        name: "FK_EntryPayments_Competitions_CompetitionId",
                        column: x => x.CompetitionId,
                        principalSchema: "organization",
                        principalTable: "Competitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EntryPayments_Participants_ParticipantId",
                        column: x => x.ParticipantId,
                        principalSchema: "organization",
                        principalTable: "Participants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Competitions_PricePerBeerCents",
                schema: "organization",
                table: "Competitions",
                sql: "\"PricePerBeerCents\" IS NULL OR \"PricePerBeerCents\" BETWEEN 50 AND 50000");

            migrationBuilder.CreateIndex(
                name: "IX_BeerEntries_PaymentId",
                schema: "organization",
                table: "BeerEntries",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_EntryPayments_CheckoutId",
                schema: "organization",
                table: "EntryPayments",
                column: "CheckoutId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EntryPayments_CompetitionId",
                schema: "organization",
                table: "EntryPayments",
                column: "CompetitionId");

            migrationBuilder.CreateIndex(
                name: "IX_EntryPayments_ParticipantId_SubmissionId",
                schema: "organization",
                table: "EntryPayments",
                columns: new[] { "ParticipantId", "SubmissionId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_BeerEntries_EntryPayments_PaymentId",
                schema: "organization",
                table: "BeerEntries",
                column: "PaymentId",
                principalSchema: "organization",
                principalTable: "EntryPayments",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BeerEntries_EntryPayments_PaymentId",
                schema: "organization",
                table: "BeerEntries");

            migrationBuilder.DropTable(
                name: "EntryPayments",
                schema: "organization");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Competitions_PricePerBeerCents",
                schema: "organization",
                table: "Competitions");

            migrationBuilder.DropIndex(
                name: "IX_BeerEntries_PaymentId",
                schema: "organization",
                table: "BeerEntries");

            migrationBuilder.DropColumn(
                name: "PricePerBeerCents",
                schema: "organization",
                table: "Competitions");

            migrationBuilder.DropColumn(
                name: "PaymentId",
                schema: "organization",
                table: "BeerEntries");

            migrationBuilder.DropColumn(
                name: "ReservedUntil",
                schema: "organization",
                table: "BeerEntries");
        }
    }
}
