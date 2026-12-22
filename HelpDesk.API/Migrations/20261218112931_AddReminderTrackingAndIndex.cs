using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.API.Migrations
{
    /// <inheritdoc />
    public partial class AddReminderTrackingAndIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastAssigneeReminderAtUtc",
                table: "Tickets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastRequesterReminderAtUtc",
                table: "Tickets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastReminderAtUtc",
                table: "Approvals",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_Status_UpdatedAtUtc",
                table: "Tickets",
                columns: new[] { "Status", "UpdatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tickets_Status_UpdatedAtUtc",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "LastAssigneeReminderAtUtc",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "LastRequesterReminderAtUtc",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "LastReminderAtUtc",
                table: "Approvals");
        }
    }
}
