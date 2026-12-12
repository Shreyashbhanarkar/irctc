using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RailBook.Catalog.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "catalog");

            migrationBuilder.CreateTable(
                name: "stations",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    city = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    state = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    zone = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "trains",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    number = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    run_days = table.Column<short>(type: "smallint", nullable: false),
                    classes = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trains", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "train_stops",
                schema: "catalog",
                columns: table => new
                {
                    train_id = table.Column<int>(type: "integer", nullable: false),
                    seq = table.Column<short>(type: "smallint", nullable: false),
                    station_id = table.Column<int>(type: "integer", nullable: false),
                    arrival = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    departure = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    arrival_day = table.Column<short>(type: "smallint", nullable: false),
                    departure_day = table.Column<short>(type: "smallint", nullable: false),
                    distance_km = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_train_stops", x => new { x.train_id, x.seq });
                    table.ForeignKey(
                        name: "fk_train_stops_stations_station_id",
                        column: x => x.station_id,
                        principalSchema: "catalog",
                        principalTable: "stations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_train_stops_trains_train_id",
                        column: x => x.train_id,
                        principalSchema: "catalog",
                        principalTable: "trains",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stations_code",
                schema: "catalog",
                table: "stations",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_train_stops_station_id",
                schema: "catalog",
                table: "train_stops",
                column: "station_id");

            migrationBuilder.CreateIndex(
                name: "ix_trains_number",
                schema: "catalog",
                table: "trains",
                column: "number",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "train_stops",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "stations",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "trains",
                schema: "catalog");
        }
    }
}
