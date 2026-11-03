using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Termales.DAL.Context;

#nullable disable

namespace Termales.DAL.Migrations
{
    /// <summary>Canje por lote de Notas de Venta por una Boleta: marca es_canje_lote en comprobantes
    /// y la tabla canje_lote_lineas. Escrita a mano con SOLO estos dos cambios — el snapshot de EF
    /// venía desactualizado respecto a otras migraciones (clientes, salidas_producto), así que una
    /// migración autogenerada arrastraba DROP COLUMN dni en clientes. Aditiva: se puede volver al
    /// código anterior sin tocar la base.</summary>
    [DbContext(typeof(TermalesDbContext))]
    [Migration("20261029061346_AgregarCanjeLote")]
    public partial class AgregarCanjeLote : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "es_canje_lote",
                schema: "public",
                table: "comprobantes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "canje_lote_lineas",
                schema: "public",
                columns: table => new
                {
                    canje_lote_linea_id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    comprobante_lote_id = table.Column<int>(type: "integer", nullable: false),
                    comprobante_detalle_id = table.Column<int>(type: "integer", nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_canje_lote_lineas", x => x.canje_lote_linea_id);
                    table.ForeignKey(
                        name: "FK_canje_lote_lineas_comprobante_detalles_comprobante_detalle_~",
                        column: x => x.comprobante_detalle_id,
                        principalSchema: "public",
                        principalTable: "comprobante_detalles",
                        principalColumn: "comprobante_detalle_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_canje_lote_lineas_comprobantes_comprobante_lote_id",
                        column: x => x.comprobante_lote_id,
                        principalSchema: "public",
                        principalTable: "comprobantes",
                        principalColumn: "comprobante_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_canje_lote_lineas_comprobante_detalle_id",
                schema: "public",
                table: "canje_lote_lineas",
                column: "comprobante_detalle_id");

            migrationBuilder.CreateIndex(
                name: "IX_canje_lote_lineas_comprobante_lote_id_comprobante_detalle_id",
                schema: "public",
                table: "canje_lote_lineas",
                columns: new[] { "comprobante_lote_id", "comprobante_detalle_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "canje_lote_lineas",
                schema: "public");

            migrationBuilder.DropColumn(
                name: "es_canje_lote",
                schema: "public",
                table: "comprobantes");
        }
    }
}
