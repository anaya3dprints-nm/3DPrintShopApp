using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ThreeDPrintStore.Migrations
{
    /// <inheritdoc />
    public partial class AddDimensionsToPrintRequest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DimensionX",
                table: "PrintRequests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DimensionY",
                table: "PrintRequests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DimensionZ",
                table: "PrintRequests",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DimensionX",
                table: "PrintRequests");

            migrationBuilder.DropColumn(
                name: "DimensionY",
                table: "PrintRequests");

            migrationBuilder.DropColumn(
                name: "DimensionZ",
                table: "PrintRequests");
        }
    }
}
