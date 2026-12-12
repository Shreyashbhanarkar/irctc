using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RailBook.Booking.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "booking");

            migrationBuilder.CreateTable(
                name: "journeys",
                schema: "booking",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    train_number = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    run_date = table.Column<DateOnly>(type: "date", nullable: false),
                    segments = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journeys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "bookings",
                schema: "booking",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pnr = table.Column<string>(type: "character(10)", fixedLength: true, maxLength: 10, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    journey_id = table.Column<Guid>(type: "uuid", nullable: false),
                    train_number = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    train_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    run_date = table.Column<DateOnly>(type: "date", nullable: false),
                    from_code = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    from_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    to_code = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    to_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    departure = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    arrival = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    from_index = table.Column<short>(type: "smallint", nullable: false),
                    to_index = table.Column<short>(type: "smallint", nullable: false),
                    segment_mask = table.Column<long>(type: "bigint", nullable: false),
                    distance_km = table.Column<int>(type: "integer", nullable: false),
                    travel_class = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    quota = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    base_fare = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    tatkal_charge = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    total_fare = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    hold_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bookings", x => x.id);
                    table.ForeignKey(
                        name: "fk_bookings_journeys_journey_id",
                        column: x => x.journey_id,
                        principalSchema: "booking",
                        principalTable: "journeys",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "seat_inventory",
                schema: "booking",
                columns: table => new
                {
                    journey_id = table.Column<Guid>(type: "uuid", nullable: false),
                    coach = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    seat_no = table.Column<short>(type: "smallint", nullable: false),
                    coach_order = table.Column<short>(type: "smallint", nullable: false),
                    @class = table.Column<string>(name: "class", type: "character varying(2)", maxLength: 2, nullable: false),
                    quota = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    berth = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    booked_mask = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_seat_inventory", x => new { x.journey_id, x.coach, x.seat_no });
                    table.ForeignKey(
                        name: "fk_seat_inventory_journeys_journey_id",
                        column: x => x.journey_id,
                        principalSchema: "booking",
                        principalTable: "journeys",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "booking_passengers",
                schema: "booking",
                columns: table => new
                {
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    index = table.Column<short>(type: "smallint", nullable: false),
                    name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    age = table.Column<short>(type: "smallint", nullable: false),
                    gender = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    berth_preference = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    coach = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    seat_no = table.Column<short>(type: "smallint", nullable: true),
                    berth = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    status = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_booking_passengers", x => new { x.booking_id, x.index });
                    table.ForeignKey(
                        name: "fk_booking_passengers_bookings_booking_id",
                        column: x => x.booking_id,
                        principalSchema: "booking",
                        principalTable: "bookings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bookings_hold_expires_at",
                schema: "booking",
                table: "bookings",
                column: "hold_expires_at",
                filter: "status = 'PENDING_PAYMENT'");

            migrationBuilder.CreateIndex(
                name: "ix_bookings_journey_id",
                schema: "booking",
                table: "bookings",
                column: "journey_id");

            migrationBuilder.CreateIndex(
                name: "ix_bookings_pnr",
                schema: "booking",
                table: "bookings",
                column: "pnr",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bookings_user_id_created_at",
                schema: "booking",
                table: "bookings",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_bookings_user_id_idempotency_key",
                schema: "booking",
                table: "bookings",
                columns: new[] { "user_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_journeys_train_number_run_date",
                schema: "booking",
                table: "journeys",
                columns: new[] { "train_number", "run_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_seat_inventory_journey_id_class_quota",
                schema: "booking",
                table: "seat_inventory",
                columns: new[] { "journey_id", "class", "quota" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "booking_passengers",
                schema: "booking");

            migrationBuilder.DropTable(
                name: "seat_inventory",
                schema: "booking");

            migrationBuilder.DropTable(
                name: "bookings",
                schema: "booking");

            migrationBuilder.DropTable(
                name: "journeys",
                schema: "booking");
        }
    }
}
