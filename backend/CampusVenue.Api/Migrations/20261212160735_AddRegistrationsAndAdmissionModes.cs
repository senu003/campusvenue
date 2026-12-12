using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CampusVenue.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRegistrationsAndAdmissionModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "admission_mode",
                table: "events",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Open");

            migrationBuilder.AddColumn<int>(
                name: "max_registration_capacity",
                table: "events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "registration_closes_at_utc",
                table: "events",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "registration_opens_at_utc",
                table: "events",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "event_registration_quotas",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    max_capacity = table.Column<int>(type: "integer", nullable: false),
                    active_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_registration_quotas", x => x.event_id);
                    table.CheckConstraint("ck_event_registration_quotas_active_nonnegative", "active_count >= 0");
                    table.CheckConstraint("ck_event_registration_quotas_max_capacity_positive", "max_capacity > 0");
                    table.CheckConstraint("ck_event_registration_quotas_within_capacity", "active_count <= max_capacity");
                    table.ForeignKey(
                        name: "fk_event_registration_quotas_events_event_id",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "event_registrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    participant_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    admission_mode_snapshot = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    registered_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    cancelled_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_registrations", x => x.id);
                    table.CheckConstraint("ck_event_registrations_admission_mode", "admission_mode_snapshot IN ('GeneralAdmission', 'AssignedSeating')");
                    table.CheckConstraint("ck_event_registrations_cancellation_consistency", "(status = 'Cancelled' AND cancelled_at_utc IS NOT NULL) OR (status <> 'Cancelled' AND cancelled_at_utc IS NULL)");
                    table.CheckConstraint("ck_event_registrations_status", "status IN ('Confirmed', 'AwaitingSeatSelection', 'Cancelled')");
                    table.ForeignKey(
                        name: "fk_event_registrations_events_event_id",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_registrations_users_participant_user_id",
                        column: x => x.participant_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "event_tickets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    registration_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_reference = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    qr_nonce = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, defaultValue: "Valid"),
                    issued_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    revoked_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revocation_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_tickets", x => x.id);
                    table.CheckConstraint("ck_event_tickets_revocation_consistency", "(status = 'Revoked' AND revoked_at_utc IS NOT NULL) OR (status = 'Valid' AND revoked_at_utc IS NULL)");
                    table.CheckConstraint("ck_event_tickets_status", "status IN ('Valid', 'Revoked')");
                    table.ForeignKey(
                        name: "fk_event_tickets_event_registrations_registration_id",
                        column: x => x.registration_id,
                        principalTable: "event_registrations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_event_tickets_events_event_id",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_tickets_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_admission_mode",
                table: "events",
                sql: "admission_mode IN ('GeneralAdmission', 'AssignedSeating', 'Open')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_admission_mode_config",
                table: "events",
                sql: "(admission_mode = 'Open' AND max_registration_capacity IS NULL AND registration_opens_at_utc IS NULL AND registration_closes_at_utc IS NULL) OR (admission_mode IN ('GeneralAdmission', 'AssignedSeating') AND max_registration_capacity IS NOT NULL AND max_registration_capacity > 0 AND registration_opens_at_utc IS NOT NULL AND registration_closes_at_utc IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_registration_capacity_positive",
                table: "events",
                sql: "max_registration_capacity IS NULL OR max_registration_capacity > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_events_registration_window",
                table: "events",
                sql: "(registration_opens_at_utc IS NULL AND registration_closes_at_utc IS NULL) OR (registration_opens_at_utc IS NOT NULL AND registration_closes_at_utc IS NOT NULL AND registration_closes_at_utc > registration_opens_at_utc)");

            migrationBuilder.CreateIndex(
                name: "ix_event_registrations_event_id_status",
                table: "event_registrations",
                columns: new[] { "event_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_event_registrations_participant_user_id",
                table: "event_registrations",
                column: "participant_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_event_registrations_event_participant_active",
                table: "event_registrations",
                columns: new[] { "event_id", "participant_user_id" },
                unique: true,
                filter: "status <> 'Cancelled'");

            migrationBuilder.CreateIndex(
                name: "ix_event_tickets_event_id_status",
                table: "event_tickets",
                columns: new[] { "event_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_event_tickets_owner_user_id",
                table: "event_tickets",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_event_tickets_registration_id",
                table: "event_tickets",
                column: "registration_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_event_tickets_ticket_reference",
                table: "event_tickets",
                column: "ticket_reference",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "event_registration_quotas");

            migrationBuilder.DropTable(
                name: "event_tickets");

            migrationBuilder.DropTable(
                name: "event_registrations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_admission_mode",
                table: "events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_admission_mode_config",
                table: "events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_registration_capacity_positive",
                table: "events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_events_registration_window",
                table: "events");

            migrationBuilder.DropColumn(
                name: "admission_mode",
                table: "events");

            migrationBuilder.DropColumn(
                name: "max_registration_capacity",
                table: "events");

            migrationBuilder.DropColumn(
                name: "registration_closes_at_utc",
                table: "events");

            migrationBuilder.DropColumn(
                name: "registration_opens_at_utc",
                table: "events");
        }
    }
}
