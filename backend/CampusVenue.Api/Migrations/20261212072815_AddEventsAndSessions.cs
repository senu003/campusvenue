using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace CampusVenue.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddEventsAndSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    coordinator_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "General"),
                    organizing_unit = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, defaultValue: "Draft"),
                    banner_storage_key = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: true),
                    banner_original_file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    banner_content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    banner_size_bytes = table.Column<long>(type: "bigint", nullable: true),
                    banner_width = table.Column<int>(type: "integer", nullable: true),
                    banner_height = table.Column<int>(type: "integer", nullable: true),
                    banner_alt_text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    published_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_events", x => x.id);
                    table.CheckConstraint("ck_events_banner_consistency", "(banner_storage_key IS NULL AND banner_original_file_name IS NULL AND banner_content_type IS NULL AND banner_size_bytes IS NULL AND banner_width IS NULL AND banner_height IS NULL) OR (banner_storage_key IS NOT NULL AND banner_original_file_name IS NOT NULL AND banner_content_type IS NOT NULL AND banner_size_bytes > 0 AND banner_width > 0 AND banner_height > 0)");
                    table.CheckConstraint("ck_events_category", "category IN ('Academic', 'Conference', 'Workshop', 'Seminar', 'Cultural', 'StudentClub', 'Sports', 'General')");
                    table.CheckConstraint("ck_events_status", "status IN ('Draft', 'Published')");
                    table.ForeignKey(
                        name: "fk_events_users_coordinator_id",
                        column: x => x.coordinator_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_events_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "event_reservations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    confirmed_reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attached_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_reservations", x => x.id);
                    table.UniqueConstraint("ux_event_reservations_event_reservation", x => new { x.event_id, x.confirmed_reservation_id });
                    table.ForeignKey(
                        name: "fk_event_reservations_confirmed_reservations_confirmed_reservation_id",
                        column: x => x.confirmed_reservation_id,
                        principalTable: "confirmed_reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_reservations_events_event_id",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "event_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    confirmed_reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    start_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    end_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    session_range = table.Column<NpgsqlRange<DateTime>>(type: "tstzrange", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_sessions", x => x.id);
                    table.CheckConstraint("ck_event_sessions_dates", "end_utc > start_utc");
                    table.CheckConstraint("ck_event_sessions_range_bounds", "lower(session_range) = start_utc AND upper(session_range) = end_utc AND lower_inc(session_range) AND NOT upper_inc(session_range)");
                    table.ForeignKey(
                        name: "fk_event_sessions_confirmed_reservations_confirmed_reservation_id",
                        column: x => x.confirmed_reservation_id,
                        principalTable: "confirmed_reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_sessions_event_reservations_event_id_confirmed_reservation_id",
                        columns: x => new { x.event_id, x.confirmed_reservation_id },
                        principalTable: "event_reservations",
                        principalColumns: new[] { "event_id", "confirmed_reservation_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_event_sessions_events_event_id",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ux_event_reservations_confirmed_reservation_id",
                table: "event_reservations",
                column: "confirmed_reservation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_event_sessions_confirmed_reservation_id",
                table: "event_sessions",
                column: "confirmed_reservation_id");

            migrationBuilder.CreateIndex(
                name: "ix_event_sessions_event_id_confirmed_reservation_id",
                table: "event_sessions",
                columns: new[] { "event_id", "confirmed_reservation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_event_sessions_event_id_start_utc",
                table: "event_sessions",
                columns: new[] { "event_id", "start_utc", "end_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_event_sessions_start_utc_end_utc",
                table: "event_sessions",
                columns: new[] { "start_utc", "end_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_events_category",
                table: "events",
                column: "category");

            migrationBuilder.CreateIndex(
                name: "ix_events_coordinator_id",
                table: "events",
                column: "coordinator_id");

            migrationBuilder.CreateIndex(
                name: "ix_events_created_by_user_id",
                table: "events",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_events_status_published_at_utc",
                table: "events",
                columns: new[] { "status", "published_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ux_events_banner_storage_key",
                table: "events",
                column: "banner_storage_key",
                unique: true,
                filter: "banner_storage_key IS NOT NULL");

            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");

            migrationBuilder.Sql(@"
                ALTER TABLE event_sessions
                ADD CONSTRAINT ex_event_sessions_reservation_range
                EXCLUDE USING gist (
                    confirmed_reservation_id WITH =,
                    session_range WITH &&
                );
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE event_sessions DROP CONSTRAINT IF EXISTS ex_event_sessions_reservation_range;");

            migrationBuilder.DropTable(
                name: "event_sessions");

            migrationBuilder.DropTable(
                name: "event_reservations");

            migrationBuilder.DropTable(
                name: "events");
        }
    }
}
