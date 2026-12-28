using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRecipeTimeNotesCollectionPinAndFoodParent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ActiveTimeMinutes",
                table: "Recipes",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "PassiveTimeMinutes",
                table: "Recipes",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "StorageReheatNotes",
                table: "Recipes",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true
            );

            migrationBuilder.AddColumn<Guid>(
                name: "ParentFoodItemId",
                table: "FoodItems",
                type: "uniqueidentifier",
                nullable: true
            );

            migrationBuilder.AddColumn<bool>(
                name: "IsPinned",
                table: "Collections",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.CreateIndex(
                name: "IX_FoodItems_ParentFoodItemId",
                table: "FoodItems",
                column: "ParentFoodItemId"
            );

            migrationBuilder.AddForeignKey(
                name: "FK_FoodItems_FoodItems_ParentFoodItemId",
                table: "FoodItems",
                column: "ParentFoodItemId",
                principalTable: "FoodItems",
                principalColumn: "Id"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FoodItems_FoodItems_ParentFoodItemId",
                table: "FoodItems"
            );

            migrationBuilder.DropIndex(name: "IX_FoodItems_ParentFoodItemId", table: "FoodItems");

            migrationBuilder.DropColumn(name: "ActiveTimeMinutes", table: "Recipes");

            migrationBuilder.DropColumn(name: "PassiveTimeMinutes", table: "Recipes");

            migrationBuilder.DropColumn(name: "StorageReheatNotes", table: "Recipes");

            migrationBuilder.DropColumn(name: "ParentFoodItemId", table: "FoodItems");

            migrationBuilder.DropColumn(name: "IsPinned", table: "Collections");
        }
    }
}
