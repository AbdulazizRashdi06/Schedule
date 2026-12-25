using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniSchedule.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class WinterSemester : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "AppSettings"
                SET "Value" = replace("Value", 'Fall ', 'Winter ')
                WHERE "Key" = 'push.publish.pending'
                  AND "Value" IN (SELECT "Name" FROM "Semesters"
                                  WHERE "Term" = 'Fall' AND "Name" = 'Fall ' || "Year");

                UPDATE "Semesters"
                SET "Term" = 'Winter',
                    "Name" = CASE WHEN "Name" = 'Fall ' || "Year" THEN 'Winter ' || "Year" ELSE "Name" END
                WHERE "Term" = 'Fall';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "AppSettings"
                SET "Value" = replace("Value", 'Winter ', 'Fall ')
                WHERE "Key" = 'push.publish.pending'
                  AND "Value" IN (SELECT "Name" FROM "Semesters"
                                  WHERE "Term" = 'Winter' AND "Name" = 'Winter ' || "Year");

                UPDATE "Semesters"
                SET "Term" = 'Fall',
                    "Name" = CASE WHEN "Name" = 'Winter ' || "Year" THEN 'Fall ' || "Year" ELSE "Name" END
                WHERE "Term" = 'Winter';
                """);
        }
    }
}
