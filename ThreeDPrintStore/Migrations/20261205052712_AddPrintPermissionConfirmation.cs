using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ThreeDPrintStore.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintPermissionConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FilePermissionConfirmed",
                table: "PrintRequests",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FilePermissionConfirmedAtUtc",
                table: "PrintRequests",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FilePermissionConfirmed",
                table: "PrintRequests");

            migrationBuilder.DropColumn(
                name: "FilePermissionConfirmedAtUtc",
                table: "PrintRequests");
        }
    }
}
