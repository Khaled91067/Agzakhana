using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Agzakhana.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OptimizeQueryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PharmacyDrugStocks_DrugId_PharmacyId",
                table: "PharmacyDrugStocks");

            migrationBuilder.DropIndex(
                name: "IX_Drugs_NormalizedIngredientsKey_Concentration_Route",
                table: "Drugs");

            migrationBuilder.DropIndex(
                name: "IX_ActiveIngredientSideEffects_ActiveIngredientId_Severity",
                table: "ActiveIngredientSideEffects");

            migrationBuilder.CreateIndex(
                name: "IX_PharmacyDrugStocks_DrugId_PharmacyId",
                table: "PharmacyDrugStocks",
                columns: new[] { "DrugId", "PharmacyId" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "IsAvailable" });

            migrationBuilder.CreateIndex(
                name: "IX_Drugs_NormalizedIngredientsKey_Route_Concentration",
                table: "Drugs",
                columns: new[] { "NormalizedIngredientsKey", "Route", "Concentration" })
                .Annotation("SqlServer:Include", new[] { "BrandId", "ReferencePriceEgp", "HasActiveIngredients" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PharmacyDrugStocks_DrugId_PharmacyId",
                table: "PharmacyDrugStocks");

            migrationBuilder.DropIndex(
                name: "IX_Drugs_NormalizedIngredientsKey_Route_Concentration",
                table: "Drugs");

            migrationBuilder.CreateIndex(
                name: "IX_PharmacyDrugStocks_DrugId_PharmacyId",
                table: "PharmacyDrugStocks",
                columns: new[] { "DrugId", "PharmacyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Drugs_NormalizedIngredientsKey_Concentration_Route",
                table: "Drugs",
                columns: new[] { "NormalizedIngredientsKey", "Concentration", "Route" });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIngredientSideEffects_ActiveIngredientId_Severity",
                table: "ActiveIngredientSideEffects",
                columns: new[] { "ActiveIngredientId", "Severity" });
        }
    }
}
