using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DriveTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UniqueDriverLicenseNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Stores the form the service now writes. Rows that collide once normalized are not merged:
            // the index creation below then fails, and the migration with it.
            migrationBuilder.Sql("UPDATE drivers SET license_number = upper(btrim(license_number));");

            migrationBuilder.CreateIndex(
                name: "ix_drivers_license_number",
                table: "drivers",
                column: "license_number",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Lossy: the Up rewrite is not undone; the original case and whitespace are gone.
            migrationBuilder.DropIndex(
                name: "ix_drivers_license_number",
                table: "drivers");
        }
    }
}
