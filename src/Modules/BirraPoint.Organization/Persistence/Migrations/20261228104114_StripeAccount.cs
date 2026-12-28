using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StripeAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StripeAccountId",
                schema: "organization",
                table: "Organizers",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "StripeChargesEnabled",
                schema: "organization",
                table: "Organizers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "StripeDetailsSubmitted",
                schema: "organization",
                table: "Organizers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "StripeWebhookEvents",
                schema: "organization",
                columns: table => new
                {
                    EventId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StripeWebhookEvents", x => x.EventId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Organizers_StripeAccountId",
                schema: "organization",
                table: "Organizers",
                column: "StripeAccountId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StripeWebhookEvents",
                schema: "organization");

            migrationBuilder.DropIndex(
                name: "IX_Organizers_StripeAccountId",
                schema: "organization",
                table: "Organizers");

            migrationBuilder.DropColumn(
                name: "StripeAccountId",
                schema: "organization",
                table: "Organizers");

            migrationBuilder.DropColumn(
                name: "StripeChargesEnabled",
                schema: "organization",
                table: "Organizers");

            migrationBuilder.DropColumn(
                name: "StripeDetailsSubmitted",
                schema: "organization",
                table: "Organizers");
        }
    }
}
