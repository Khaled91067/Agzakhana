using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Agzakhana.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDrugBrandsAndDosageLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BrandId",
                table: "Drugs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DosageLabel",
                table: "Drugs",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DrugBrands",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Slug = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DrugBrands", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DrugBrands_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Drugs_BrandId",
                table: "Drugs",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_DrugBrands_CategoryId_Name",
                table: "DrugBrands",
                columns: new[] { "CategoryId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_DrugBrands_Slug",
                table: "DrugBrands",
                column: "Slug",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Drugs_DrugBrands_BrandId",
                table: "Drugs",
                column: "BrandId",
                principalTable: "DrugBrands",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Drugs_DrugBrands_BrandId",
                table: "Drugs");

            migrationBuilder.DropTable(
                name: "DrugBrands");

            migrationBuilder.DropIndex(
                name: "IX_Drugs_BrandId",
                table: "Drugs");

            migrationBuilder.DropColumn(
                name: "BrandId",
                table: "Drugs");

            migrationBuilder.DropColumn(
                name: "DosageLabel",
                table: "Drugs");
        }
    }
}
