using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUserRolesAndUserManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "Users",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "User"
            );

            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "UserInvites",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "User"
            );

            migrationBuilder.Sql("UPDATE [Users] SET [Role] = N'Admin' WHERE [IsAdmin] = 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Role", table: "Users");

            migrationBuilder.DropColumn(name: "Role", table: "UserInvites");
        }
    }
}
