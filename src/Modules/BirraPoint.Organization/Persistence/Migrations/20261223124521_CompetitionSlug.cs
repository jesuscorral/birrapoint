using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirraPoint.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompetitionSlug : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                schema: "organization",
                table: "Competitions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // Competitions already published get a generic link before the constraints apply. The end of the id is used:
            // its start is the creation time (GUID v7), shared by rows created together.
            migrationBuilder.Sql(
                """
                UPDATE organization."Competitions"
                SET "Slug" = 'concurso-' || right("Id"::text, 8)
                WHERE "State" <> 'Draft';
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Competitions_Slug",
                schema: "organization",
                table: "Competitions",
                column: "Slug",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Competitions_Slug",
                schema: "organization",
                table: "Competitions",
                sql: "\"State\" = 'Draft' OR \"Slug\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Competitions_Slug",
                schema: "organization",
                table: "Competitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Competitions_Slug",
                schema: "organization",
                table: "Competitions");

            migrationBuilder.DropColumn(
                name: "Slug",
                schema: "organization",
                table: "Competitions");
        }
    }
}
