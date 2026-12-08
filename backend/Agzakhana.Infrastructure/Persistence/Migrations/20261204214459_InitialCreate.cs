using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Agzakhana.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ActiveIngredients",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActiveIngredients", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Drugs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CommercialNameEn = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    CommercialNameAr = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ScientificNameRaw = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Manufacturer = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    DrugClass = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    Route = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReferencePriceEgp = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Concentration = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NormalizedIngredientsKey = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    HasActiveIngredients = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Drugs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Pharmacies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ScraperKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    BaseUrl = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    DeliveryFeeEgp = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pharmacies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DrugIngredients",
                columns: table => new
                {
                    DrugId = table.Column<int>(type: "int", nullable: false),
                    ActiveIngredientId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DrugIngredients", x => new { x.DrugId, x.ActiveIngredientId });
                    table.ForeignKey(
                        name: "FK_DrugIngredients_ActiveIngredients_ActiveIngredientId",
                        column: x => x.ActiveIngredientId,
                        principalTable: "ActiveIngredients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DrugIngredients_Drugs_DrugId",
                        column: x => x.DrugId,
                        principalTable: "Drugs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PharmacyDrugStocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DrugId = table.Column<int>(type: "int", nullable: false),
                    PharmacyId = table.Column<int>(type: "int", nullable: false),
                    IsAvailable = table.Column<bool>(type: "bit", nullable: false),
                    LivePriceEgp = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    ProductUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    LastCheckedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PharmacyDrugStocks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PharmacyDrugStocks_Drugs_DrugId",
                        column: x => x.DrugId,
                        principalTable: "Drugs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PharmacyDrugStocks_Pharmacies_PharmacyId",
                        column: x => x.PharmacyId,
                        principalTable: "Pharmacies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIngredients_Name",
                table: "ActiveIngredients",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DrugIngredients_ActiveIngredientId",
                table: "DrugIngredients",
                column: "ActiveIngredientId");

            migrationBuilder.CreateIndex(
                name: "IX_Drugs_CommercialNameAr",
                table: "Drugs",
                column: "CommercialNameAr");

            migrationBuilder.CreateIndex(
                name: "IX_Drugs_CommercialNameEn",
                table: "Drugs",
                column: "CommercialNameEn");

            migrationBuilder.CreateIndex(
                name: "IX_Drugs_NormalizedIngredientsKey_Concentration_Route",
                table: "Drugs",
                columns: new[] { "NormalizedIngredientsKey", "Concentration", "Route" });

            migrationBuilder.CreateIndex(
                name: "IX_Pharmacies_ScraperKey",
                table: "Pharmacies",
                column: "ScraperKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PharmacyDrugStocks_DrugId_PharmacyId",
                table: "PharmacyDrugStocks",
                columns: new[] { "DrugId", "PharmacyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PharmacyDrugStocks_PharmacyId",
                table: "PharmacyDrugStocks",
                column: "PharmacyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DrugIngredients");

            migrationBuilder.DropTable(
                name: "PharmacyDrugStocks");

            migrationBuilder.DropTable(
                name: "ActiveIngredients");

            migrationBuilder.DropTable(
                name: "Drugs");

            migrationBuilder.DropTable(
                name: "Pharmacies");
        }
    }
}
