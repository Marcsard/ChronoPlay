using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChronoPlay.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryOperationReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Cantidad",
                table: "Ventas",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductoId",
                table: "Ventas",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CompraId",
                table: "MovimientosCaja",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SesionId",
                table: "MovimientosCaja",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VentaId",
                table: "MovimientosCaja",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductoId",
                table: "Compras",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Cantidad",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "ProductoId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CompraId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "SesionId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "VentaId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "ProductoId",
                table: "Compras");
        }
    }
}
