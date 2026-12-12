using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RailBook.Booking.Data.Migrations
{
    /// <inheritdoc />
    public partial class WaitlistCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_seat_inventory",
                schema: "booking",
                table: "seat_inventory");

            migrationBuilder.DropIndex(
                name: "ix_bookings_journey_id",
                schema: "booking",
                table: "bookings");

            migrationBuilder.CreateSequence(
                name: "waitlist_queue",
                schema: "booking");

            migrationBuilder.AddColumn<short>(
                name: "share",
                schema: "booking",
                table: "seat_inventory",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddColumn<decimal>(
                name: "refunded_amount",
                schema: "booking",
                table: "bookings",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "booked_position",
                schema: "booking",
                table: "booking_passengers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "booked_status",
                schema: "booking",
                table: "booking_passengers",
                type: "character varying(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "");

            // Everyone booked before waitlisting existed was booked with a berth.
            migrationBuilder.Sql("UPDATE booking.booking_passengers SET booked_status = 'CNF';");

            migrationBuilder.AddColumn<int>(
                name: "position",
                schema: "booking",
                table: "booking_passengers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "queue_no",
                schema: "booking",
                table: "booking_passengers",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "share",
                schema: "booking",
                table: "booking_passengers",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddPrimaryKey(
                name: "pk_seat_inventory",
                schema: "booking",
                table: "seat_inventory",
                columns: new[] { "journey_id", "coach", "seat_no", "share" });

            migrationBuilder.CreateTable(
                name: "cancellations",
                schema: "booking",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    passengers = table.Column<int[]>(type: "integer[]", nullable: false),
                    charge = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    refund = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cancellations", x => x.id);
                    table.ForeignKey(
                        name: "fk_cancellations_bookings_booking_id",
                        column: x => x.booking_id,
                        principalSchema: "booking",
                        principalTable: "bookings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bookings_journey_id_travel_class",
                schema: "booking",
                table: "bookings",
                columns: new[] { "journey_id", "travel_class" });

            migrationBuilder.CreateIndex(
                name: "ix_booking_passengers_queue_no",
                schema: "booking",
                table: "booking_passengers",
                column: "queue_no",
                filter: "status IN ('RAC', 'WL')");

            migrationBuilder.CreateIndex(
                name: "ix_cancellations_booking_id",
                schema: "booking",
                table: "cancellations",
                column: "booking_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cancellations",
                schema: "booking");

            migrationBuilder.DropPrimaryKey(
                name: "pk_seat_inventory",
                schema: "booking",
                table: "seat_inventory");

            migrationBuilder.DropIndex(
                name: "ix_bookings_journey_id_travel_class",
                schema: "booking",
                table: "bookings");

            migrationBuilder.DropIndex(
                name: "ix_booking_passengers_queue_no",
                schema: "booking",
                table: "booking_passengers");

            migrationBuilder.DropColumn(
                name: "share",
                schema: "booking",
                table: "seat_inventory");

            migrationBuilder.DropColumn(
                name: "refunded_amount",
                schema: "booking",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "booked_position",
                schema: "booking",
                table: "booking_passengers");

            migrationBuilder.DropColumn(
                name: "booked_status",
                schema: "booking",
                table: "booking_passengers");

            migrationBuilder.DropColumn(
                name: "position",
                schema: "booking",
                table: "booking_passengers");

            migrationBuilder.DropColumn(
                name: "queue_no",
                schema: "booking",
                table: "booking_passengers");

            migrationBuilder.DropColumn(
                name: "share",
                schema: "booking",
                table: "booking_passengers");

            migrationBuilder.DropSequence(
                name: "waitlist_queue",
                schema: "booking");

            migrationBuilder.AddPrimaryKey(
                name: "pk_seat_inventory",
                schema: "booking",
                table: "seat_inventory",
                columns: new[] { "journey_id", "coach", "seat_no" });

            migrationBuilder.CreateIndex(
                name: "ix_bookings_journey_id",
                schema: "booking",
                table: "bookings",
                column: "journey_id");
        }
    }
}
