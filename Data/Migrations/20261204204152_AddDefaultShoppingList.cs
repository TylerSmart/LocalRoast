using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDefaultShoppingList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ShoppingLists_IsPinned_ModifiedAt",
                table: "ShoppingLists"
            );

            migrationBuilder.AddColumn<bool>(
                name: "IsDefault",
                table: "ShoppingLists",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingLists_IsDefault",
                table: "ShoppingLists",
                column: "IsDefault",
                unique: true,
                filter: "[IsDefault] = 1"
            );

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingLists_IsDefault_IsPinned_ModifiedAt",
                table: "ShoppingLists",
                columns: new[] { "IsDefault", "IsPinned", "ModifiedAt" }
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_ShoppingLists_IsDefault", table: "ShoppingLists");

            migrationBuilder.DropIndex(
                name: "IX_ShoppingLists_IsDefault_IsPinned_ModifiedAt",
                table: "ShoppingLists"
            );

            migrationBuilder.DropColumn(name: "IsDefault", table: "ShoppingLists");

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingLists_IsPinned_ModifiedAt",
                table: "ShoppingLists",
                columns: new[] { "IsPinned", "ModifiedAt" }
            );
        }
    }
}
