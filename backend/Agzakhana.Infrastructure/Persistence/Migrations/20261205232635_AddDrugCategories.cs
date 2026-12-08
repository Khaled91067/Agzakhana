using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Agzakhana.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDrugCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "Drugs",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Categories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Slug = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Icon = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Categories", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "Categories",
                columns: new[] { "Id", "DisplayOrder", "Icon", "NameAr", "NameEn", "Slug" },
                values: new object[,]
                {
                    { 1, 1, "pain", "مسكنات وخافض حرارة", "Pain & Fever", "pain-fever" },
                    { 2, 2, "antibiotic", "مضادات حيوية", "Antibiotics", "antibiotics" },
                    { 3, 3, "cold", "برد وإنفلونزا", "Cold & Flu", "cold-flu" },
                    { 4, 4, "heart", "القلب والضغط", "Heart & Blood Pressure", "cardiovascular" },
                    { 5, 5, "diabetes", "السكر", "Diabetes", "diabetes" },
                    { 6, 6, "stomach", "المعدة والهضم", "Stomach & Digestion", "gastrointestinal" },
                    { 7, 7, "vitamins", "فيتامينات ومكملات", "Vitamins & Supplements", "vitamins" },
                    { 8, 8, "skin", "جلدية", "Skin & Dermatology", "dermatology" },
                    { 9, 9, "respiratory", "صدر وحساسية", "Respiratory & Allergy", "respiratory" },
                    { 10, 10, "eye", "عيون وأذن", "Eye & Ear", "eye-ear" },
                    { 11, 11, "neurology", "مخ وأعصاب", "Neurology & Mental Health", "neurology" },
                    { 12, 12, "other", "أخرى", "Other", "other" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Drugs_CategoryId",
                table: "Drugs",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Categories_Slug",
                table: "Categories",
                column: "Slug",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Drugs_Categories_CategoryId",
                table: "Drugs",
                column: "CategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Drugs_Categories_CategoryId",
                table: "Drugs");

            migrationBuilder.DropTable(
                name: "Categories");

            migrationBuilder.DropIndex(
                name: "IX_Drugs_CategoryId",
                table: "Drugs");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "Drugs");
        }
    }
}
