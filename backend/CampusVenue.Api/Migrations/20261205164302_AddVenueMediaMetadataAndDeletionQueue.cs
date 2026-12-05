using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CampusVenue.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddVenueMediaMetadataAndDeletionQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "alt_text",
                table: "venue_media",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "caption",
                table: "venue_media",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "category",
                table: "venue_media",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Interior");

            migrationBuilder.AddColumn<string>(
                name: "publication_status",
                table: "venue_media",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Published");

            migrationBuilder.CreateTable(
                name: "pending_media_deletions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    storage_key = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    reason = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    last_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_attempted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    next_retry_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pending_media_deletions", x => x.id);
                    table.CheckConstraint("ck_pending_media_deletions_attempt_nonnegative", "attempt_count >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "ix_venue_media_venue_publication_status",
                table: "venue_media",
                columns: new[] { "venue_id", "publication_status" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_venue_media_category",
                table: "venue_media",
                sql: "category IN ('General', 'Exterior', 'Interior', 'Stage', 'Seating', 'Equipment', 'Accessibility', 'FloorPlan')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_venue_media_publication_status",
                table: "venue_media",
                sql: "publication_status IN ('Draft', 'Published')");

            migrationBuilder.CreateIndex(
                name: "ix_pending_media_deletions_next_retry_at_utc",
                table: "pending_media_deletions",
                column: "next_retry_at_utc");

            migrationBuilder.CreateIndex(
                name: "ux_pending_media_deletions_storage_key",
                table: "pending_media_deletions",
                column: "storage_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pending_media_deletions");

            migrationBuilder.DropIndex(
                name: "ix_venue_media_venue_publication_status",
                table: "venue_media");

            migrationBuilder.DropCheckConstraint(
                name: "ck_venue_media_category",
                table: "venue_media");

            migrationBuilder.DropCheckConstraint(
                name: "ck_venue_media_publication_status",
                table: "venue_media");

            migrationBuilder.DropColumn(
                name: "alt_text",
                table: "venue_media");

            migrationBuilder.DropColumn(
                name: "caption",
                table: "venue_media");

            migrationBuilder.DropColumn(
                name: "category",
                table: "venue_media");

            migrationBuilder.DropColumn(
                name: "publication_status",
                table: "venue_media");
        }
    }
}
