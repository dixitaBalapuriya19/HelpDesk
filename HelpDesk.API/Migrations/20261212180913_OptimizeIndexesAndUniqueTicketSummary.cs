using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HelpDesk.API.Migrations
{
    /// <inheritdoc />
    public partial class OptimizeIndexesAndUniqueTicketSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TicketSummaries_TicketId",
                table: "TicketSummaries");

            migrationBuilder.DropIndex(
                name: "IX_TicketStatusHistories_TicketId",
                table: "TicketStatusHistories");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_AssignedToId",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_RequesterId",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_TicketComments_TicketId",
                table: "TicketComments");

            migrationBuilder.DropIndex(
                name: "IX_TicketAssignmentHistories_TicketId",
                table: "TicketAssignmentHistories");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_UserId_IsRead",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_AIPriorityRecommendations_TicketId",
                table: "AIPriorityRecommendations");

            migrationBuilder.CreateIndex(
                name: "IX_TicketSummaries_TicketId",
                table: "TicketSummaries",
                column: "TicketId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TicketStatusHistories_TicketId_ChangedAtUtc_Id",
                table: "TicketStatusHistories",
                columns: new[] { "TicketId", "ChangedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_AssignedToId_Status",
                table: "Tickets",
                columns: new[] { "AssignedToId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_CreatedAtUtc_Id",
                table: "Tickets",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_RequesterId_CreatedAtUtc_Id",
                table: "Tickets",
                columns: new[] { "RequesterId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_ResolvedAtUtc",
                table: "Tickets",
                column: "ResolvedAtUtc",
                filter: "[Status] = 'Resolved' AND [ResolvedAtUtc] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketComments_TicketId_IsInternal_CreatedAtUtc_Id",
                table: "TicketComments",
                columns: new[] { "TicketId", "IsInternal", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketAssignmentHistories_TicketId_AssignedAtUtc_Id",
                table: "TicketAssignmentHistories",
                columns: new[] { "TicketId", "AssignedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserId_IsRead_CreatedAtUtc_Id",
                table: "Notifications",
                columns: new[] { "UserId", "IsRead", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_ApprovalStatus_RequestedAtUtc_Id",
                table: "Approvals",
                columns: new[] { "ApprovalStatus", "RequestedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_TicketId_RequestedAtUtc_Id",
                table: "Approvals",
                columns: new[] { "TicketId", "RequestedAtUtc", "Id" })
                .Annotation("SqlServer:Include", new[] { "ApprovalStatus", "DecidedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AIPriorityRecommendations_TicketId_CreatedAtUtc_Id",
                table: "AIPriorityRecommendations",
                columns: new[] { "TicketId", "CreatedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TicketSummaries_TicketId",
                table: "TicketSummaries");

            migrationBuilder.DropIndex(
                name: "IX_TicketStatusHistories_TicketId_ChangedAtUtc_Id",
                table: "TicketStatusHistories");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_AssignedToId_Status",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_CreatedAtUtc_Id",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_RequesterId_CreatedAtUtc_Id",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_ResolvedAtUtc",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_TicketComments_TicketId_IsInternal_CreatedAtUtc_Id",
                table: "TicketComments");

            migrationBuilder.DropIndex(
                name: "IX_TicketAssignmentHistories_TicketId_AssignedAtUtc_Id",
                table: "TicketAssignmentHistories");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_UserId_IsRead_CreatedAtUtc_Id",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_Approvals_ApprovalStatus_RequestedAtUtc_Id",
                table: "Approvals");

            migrationBuilder.DropIndex(
                name: "IX_Approvals_TicketId_RequestedAtUtc_Id",
                table: "Approvals");

            migrationBuilder.DropIndex(
                name: "IX_AIPriorityRecommendations_TicketId_CreatedAtUtc_Id",
                table: "AIPriorityRecommendations");

            migrationBuilder.CreateIndex(
                name: "IX_TicketSummaries_TicketId",
                table: "TicketSummaries",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketStatusHistories_TicketId",
                table: "TicketStatusHistories",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_AssignedToId",
                table: "Tickets",
                column: "AssignedToId");

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_RequesterId",
                table: "Tickets",
                column: "RequesterId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketComments_TicketId",
                table: "TicketComments",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketAssignmentHistories_TicketId",
                table: "TicketAssignmentHistories",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserId_IsRead",
                table: "Notifications",
                columns: new[] { "UserId", "IsRead" });

            migrationBuilder.CreateIndex(
                name: "IX_AIPriorityRecommendations_TicketId",
                table: "AIPriorityRecommendations",
                column: "TicketId");
        }
    }
}
