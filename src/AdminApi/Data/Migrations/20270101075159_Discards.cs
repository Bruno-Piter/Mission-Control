using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdminApi.Data.Migrations
{
    /// <inheritdoc />
    public partial class Discards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "discard_id",
                table: "failures",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "discards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    queue = table.Column<string>(type: "text", nullable: false),
                    error_type = table.Column<string>(type: "text", nullable: false),
                    count = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    discarded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    restored_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_discards", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_failures_discard_id",
                table: "failures",
                column: "discard_id");

            migrationBuilder.AddForeignKey(
                name: "FK_failures_discards_discard_id",
                table: "failures",
                column: "discard_id",
                principalTable: "discards",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_failures_discards_discard_id",
                table: "failures");

            migrationBuilder.DropTable(
                name: "discards");

            migrationBuilder.DropIndex(
                name: "IX_failures_discard_id",
                table: "failures");

            migrationBuilder.DropColumn(
                name: "discard_id",
                table: "failures");
        }
    }
}
