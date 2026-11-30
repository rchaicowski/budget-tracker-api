using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetTrackerApi.Migrations
{
    /// <inheritdoc />
    public partial class SyncBudgetSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                table: "Budget");

            migrationBuilder.DropColumn(
                name: "Month",
                table: "Budget");

            migrationBuilder.RenameColumn(
                name: "Year",
                table: "Budget",
                newName: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Budget_CategoryId",
                table: "Budget",
                column: "CategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Budget_Categories_CategoryId",
                table: "Budget",
                column: "CategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Budget_Categories_CategoryId",
                table: "Budget");

            migrationBuilder.DropIndex(
                name: "IX_Budget_CategoryId",
                table: "Budget");

            migrationBuilder.RenameColumn(
                name: "CategoryId",
                table: "Budget",
                newName: "Year");

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Budget",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Month",
                table: "Budget",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
