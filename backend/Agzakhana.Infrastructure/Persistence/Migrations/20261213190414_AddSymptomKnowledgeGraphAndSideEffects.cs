using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Agzakhana.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSymptomKnowledgeGraphAndSideEffects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SideEffectsMappedAtUtc",
                table: "ActiveIngredients",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Symptoms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    SynonymsEn = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    SynonymsAr = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    BodySystem = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    IsCriticalRedFlag = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Symptoms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ActiveIngredientSideEffects",
                columns: table => new
                {
                    ActiveIngredientId = table.Column<int>(type: "int", nullable: false),
                    SymptomId = table.Column<int>(type: "int", nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActiveIngredientSideEffects", x => new { x.ActiveIngredientId, x.SymptomId });
                    table.ForeignKey(
                        name: "FK_ActiveIngredientSideEffects_ActiveIngredients_ActiveIngredientId",
                        column: x => x.ActiveIngredientId,
                        principalTable: "ActiveIngredients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ActiveIngredientSideEffects_Symptoms_SymptomId",
                        column: x => x.SymptomId,
                        principalTable: "Symptoms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIngredients_SideEffectsMappedAtUtc",
                table: "ActiveIngredients",
                column: "SideEffectsMappedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIngredientSideEffects_ActiveIngredientId_Severity",
                table: "ActiveIngredientSideEffects",
                columns: new[] { "ActiveIngredientId", "Severity" });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveIngredientSideEffects_SymptomId",
                table: "ActiveIngredientSideEffects",
                column: "SymptomId");

            migrationBuilder.CreateIndex(
                name: "IX_Symptoms_BodySystem",
                table: "Symptoms",
                column: "BodySystem");

            migrationBuilder.CreateIndex(
                name: "IX_Symptoms_Code",
                table: "Symptoms",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Symptoms_IsCriticalRedFlag",
                table: "Symptoms",
                column: "IsCriticalRedFlag");

            migrationBuilder.CreateIndex(
                name: "IX_Symptoms_NameAr",
                table: "Symptoms",
                column: "NameAr");

            migrationBuilder.CreateIndex(
                name: "IX_Symptoms_NameEn",
                table: "Symptoms",
                column: "NameEn");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ActiveIngredientSideEffects");

            migrationBuilder.DropTable(
                name: "Symptoms");

            migrationBuilder.DropIndex(
                name: "IX_ActiveIngredients_SideEffectsMappedAtUtc",
                table: "ActiveIngredients");

            migrationBuilder.DropColumn(
                name: "SideEffectsMappedAtUtc",
                table: "ActiveIngredients");
        }
    }
}
