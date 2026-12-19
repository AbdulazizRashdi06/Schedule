using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniSchedule.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReusableFriendInvites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReusableInvites",
                columns: table => new
                {
                    StudentId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProtectedToken = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReusableInvites", x => x.StudentId);
                    table.ForeignKey(
                        name: "FK_ReusableInvites_FriendProfiles_StudentId",
                        column: x => x.StudentId,
                        principalTable: "FriendProfiles",
                        principalColumn: "StudentId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FriendInviteUses",
                columns: table => new
                {
                    OwnerId = table.Column<int>(type: "INTEGER", nullable: false),
                    RequesterId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FriendInviteUses", x => new { x.OwnerId, x.RequesterId });
                    table.ForeignKey(
                        name: "FK_FriendInviteUses_ReusableInvites_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "ReusableInvites",
                        principalColumn: "StudentId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FriendInviteUses_Students_RequesterId",
                        column: x => x.RequesterId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FriendInviteUses_RequesterId",
                table: "FriendInviteUses",
                column: "RequesterId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FriendInviteUses");

            migrationBuilder.DropTable(
                name: "ReusableInvites");
        }
    }
}
