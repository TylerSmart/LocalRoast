using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMealPlanCompletionPrepRemindersAndRecipeVariations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NotifyOnPrepReminder",
                table: "UserNotificationPreferences",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<int>(
                name: "PrepReminderLocalHour",
                table: "UserNotificationPreferences",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<Guid>(
                name: "ParentRecipeId",
                table: "Recipes",
                type: "uniqueidentifier",
                nullable: true
            );

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CompletedAt",
                table: "MealPlanEntries",
                type: "datetimeoffset",
                nullable: true
            );

            migrationBuilder.AddColumn<Guid>(
                name: "CookLogId",
                table: "MealPlanEntries",
                type: "uniqueidentifier",
                nullable: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_Recipes_ParentRecipeId",
                table: "Recipes",
                column: "ParentRecipeId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_MealPlanEntries_CookLogId",
                table: "MealPlanEntries",
                column: "CookLogId"
            );

            migrationBuilder.AddForeignKey(
                name: "FK_MealPlanEntries_CookLogs_CookLogId",
                table: "MealPlanEntries",
                column: "CookLogId",
                principalTable: "CookLogs",
                principalColumn: "Id"
            );

            migrationBuilder.AddForeignKey(
                name: "FK_Recipes_Recipes_ParentRecipeId",
                table: "Recipes",
                column: "ParentRecipeId",
                principalTable: "Recipes",
                principalColumn: "Id"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MealPlanEntries_CookLogs_CookLogId",
                table: "MealPlanEntries"
            );

            migrationBuilder.DropForeignKey(
                name: "FK_Recipes_Recipes_ParentRecipeId",
                table: "Recipes"
            );

            migrationBuilder.DropIndex(name: "IX_Recipes_ParentRecipeId", table: "Recipes");

            migrationBuilder.DropIndex(
                name: "IX_MealPlanEntries_CookLogId",
                table: "MealPlanEntries"
            );

            migrationBuilder.DropColumn(
                name: "NotifyOnPrepReminder",
                table: "UserNotificationPreferences"
            );

            migrationBuilder.DropColumn(
                name: "PrepReminderLocalHour",
                table: "UserNotificationPreferences"
            );

            migrationBuilder.DropColumn(name: "ParentRecipeId", table: "Recipes");

            migrationBuilder.DropColumn(name: "CompletedAt", table: "MealPlanEntries");

            migrationBuilder.DropColumn(name: "CookLogId", table: "MealPlanEntries");
        }
    }
}
