using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JudgeAllergies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "Allergens",
                schema: "organization",
                table: "Judges",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AllergiesConsentAt",
                schema: "organization",
                table: "Judges",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AllergiesConsentVersion",
                schema: "organization",
                table: "Judges",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OtherAllergies",
                schema: "organization",
                table: "Judges",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "Allergens",
                schema: "organization",
                table: "JudgeProfiles",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AllergiesConsentAt",
                schema: "organization",
                table: "JudgeProfiles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AllergiesConsentVersion",
                schema: "organization",
                table: "JudgeProfiles",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OtherAllergies",
                schema: "organization",
                table: "JudgeProfiles",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "Allergens",
                schema: "organization",
                table: "JudgeApplications",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AllergiesConsentAt",
                schema: "organization",
                table: "JudgeApplications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AllergiesConsentVersion",
                schema: "organization",
                table: "JudgeApplications",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OtherAllergies",
                schema: "organization",
                table: "JudgeApplications",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Allergens",
                schema: "organization",
                table: "Judges");

            migrationBuilder.DropColumn(
                name: "AllergiesConsentAt",
                schema: "organization",
                table: "Judges");

            migrationBuilder.DropColumn(
                name: "AllergiesConsentVersion",
                schema: "organization",
                table: "Judges");

            migrationBuilder.DropColumn(
                name: "OtherAllergies",
                schema: "organization",
                table: "Judges");

            migrationBuilder.DropColumn(
                name: "Allergens",
                schema: "organization",
                table: "JudgeProfiles");

            migrationBuilder.DropColumn(
                name: "AllergiesConsentAt",
                schema: "organization",
                table: "JudgeProfiles");

            migrationBuilder.DropColumn(
                name: "AllergiesConsentVersion",
                schema: "organization",
                table: "JudgeProfiles");

            migrationBuilder.DropColumn(
                name: "OtherAllergies",
                schema: "organization",
                table: "JudgeProfiles");

            migrationBuilder.DropColumn(
                name: "Allergens",
                schema: "organization",
                table: "JudgeApplications");

            migrationBuilder.DropColumn(
                name: "AllergiesConsentAt",
                schema: "organization",
                table: "JudgeApplications");

            migrationBuilder.DropColumn(
                name: "AllergiesConsentVersion",
                schema: "organization",
                table: "JudgeApplications");

            migrationBuilder.DropColumn(
                name: "OtherAllergies",
                schema: "organization",
                table: "JudgeApplications");
        }
    }
}
