using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniSchedule.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SelectedCampusFriends : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CampusShares",
                columns: table => new
                {
                    StudentId = table.Column<int>(type: "INTEGER", nullable: false),
                    FriendLinkId = table.Column<int>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    ExpiresAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampusShares", x => new { x.StudentId, x.FriendLinkId });
                    table.ForeignKey(
                        name: "FK_CampusShares_FriendLinks_FriendLinkId",
                        column: x => x.FriendLinkId,
                        principalTable: "FriendLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CampusShares_FriendProfiles_StudentId",
                        column: x => x.StudentId,
                        principalTable: "FriendProfiles",
                        principalColumn: "StudentId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CampusShares_ExpiresAt",
                table: "CampusShares",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_CampusShares_FriendLinkId",
                table: "CampusShares",
                column: "FriendLinkId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CampusShares");
        }
    }
}
