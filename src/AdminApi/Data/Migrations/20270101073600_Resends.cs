using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdminApi.Data.Migrations
{
    /// <inheritdoc />
    public partial class Resends : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "times_resent",
                table: "failure_events",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "resends",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    queue = table.Column<string>(type: "text", nullable: false),
                    error_type = table.Column<string>(type: "text", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resends", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "resend_items",
                columns: table => new
                {
                    resend_id = table.Column<Guid>(type: "uuid", nullable: false),
                    failure_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    times_resent = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resend_items", x => new { x.resend_id, x.failure_id });
                    table.ForeignKey(
                        name: "FK_resend_items_failures_failure_id",
                        column: x => x.failure_id,
                        principalTable: "failures",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_resend_items_resends_resend_id",
                        column: x => x.resend_id,
                        principalTable: "resends",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_resend_items_failure_id",
                table: "resend_items",
                column: "failure_id");

            migrationBuilder.CreateIndex(
                name: "IX_resend_items_position_resend_id",
                table: "resend_items",
                columns: new[] { "position", "resend_id" },
                filter: "state = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_resends_queue_error_type",
                table: "resends",
                columns: new[] { "queue", "error_type" },
                unique: true,
                filter: "finished_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resend_items");

            migrationBuilder.DropTable(
                name: "resends");

            migrationBuilder.DropColumn(
                name: "times_resent",
                table: "failure_events");
        }
    }
}
