using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PSMPE.Portal.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacyImportFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LegacyFullName",
                table: "Members",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyMemberClass",
                table: "Members",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyNotes",
                table: "Members",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsLegacyImport",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LegacyClaimedAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyImportBatch",
                table: "AspNetUsers",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_LegacyImportBatch",
                table: "AspNetUsers",
                column: "LegacyImportBatch");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_LegacyImportBatch",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LegacyFullName",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "LegacyMemberClass",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "LegacyNotes",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "IsLegacyImport",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LegacyClaimedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "LegacyImportBatch",
                table: "AspNetUsers");
        }
    }
}
