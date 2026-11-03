using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Termales.DAL.Context;

#nullable disable

namespace Termales.DAL.Migrations
{
    /// <summary>Tabla consumos_empresa: lo que consumen las empresas con convenio (tienda, comida,
    /// hospedaje y baños) anotado por día, para el reporte mensual. Escrita a mano con SOLO esta tabla —
    /// el snapshot de EF venía desactualizado respecto a otras migraciones (clientes, salidas_producto),
    /// así que una migración autogenerada arrastraba DROP COLUMN dni en clientes. Aditiva: se puede
    /// volver al código anterior sin tocar la base.</summary>
    [DbContext(typeof(TermalesDbContext))]
    [Migration("20261030020055_AgregarConsumoEmpresa")]
    public partial class AgregarConsumoEmpresa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "consumos_empresa",
                schema: "public",
                columns: table => new
                {
                    consumo_empresa_id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cliente_id = table.Column<int>(type: "integer", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    area = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    referencia_tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    referencia_id = table.Column<int>(type: "integer", nullable: false),
                    descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false),
                    precio_unitario = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    salida_producto_id = table.Column<int>(type: "integer", nullable: true),
                    registrado_por = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    fecha_registro = table.Column<DateTime>(type: "timestamp without time zone", nullable: false, defaultValueSql: "now()"),
                    anulado = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    motivo_anulacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    anulado_por = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    fecha_anulacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consumos_empresa", x => x.consumo_empresa_id);
                    table.ForeignKey(
                        name: "FK_consumos_empresa_clientes_cliente_id",
                        column: x => x.cliente_id,
                        principalSchema: "public",
                        principalTable: "clientes",
                        principalColumn: "cliente_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_consumos_empresa_salidas_producto_salida_producto_id",
                        column: x => x.salida_producto_id,
                        principalSchema: "inventario",
                        principalTable: "salidas_producto",
                        principalColumn: "salida_producto_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_consumos_empresa_cliente_id_fecha",
                schema: "public",
                table: "consumos_empresa",
                columns: new[] { "cliente_id", "fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_consumos_empresa_salida_producto_id",
                schema: "public",
                table: "consumos_empresa",
                column: "salida_producto_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consumos_empresa",
                schema: "public");
        }
    }
}
