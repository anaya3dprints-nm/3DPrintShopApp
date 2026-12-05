using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ThreeDPrintStore.Migrations
{
    /// <inheritdoc />
    public partial class AddQuoteSponsorDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SocialHandle",
                table: "PrintRequests",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SponsorMessage",
                table: "PrintRequests",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SponsorName",
                table: "PrintRequests",
                type: "TEXT",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SocialHandle",
                table: "PrintRequests");

            migrationBuilder.DropColumn(
                name: "SponsorMessage",
                table: "PrintRequests");

            migrationBuilder.DropColumn(
                name: "SponsorName",
                table: "PrintRequests");
        }
    }
}
