using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Agzakhana.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceDeliveryFeeWithOnlineFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeliveryFeeEgp",
                table: "Pharmacies");

            migrationBuilder.AddColumn<bool>(
                name: "IsOnlineOnly",
                table: "Pharmacies",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE Pharmacies SET IsOnlineOnly = 1 WHERE ScraperKey IN ('chefaa', 'vezeeta');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsOnlineOnly",
                table: "Pharmacies");

            migrationBuilder.AddColumn<decimal>(
                name: "DeliveryFeeEgp",
                table: "Pharmacies",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);
        }
    }
}
