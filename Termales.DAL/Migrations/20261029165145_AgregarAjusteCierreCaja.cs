using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Termales.DAL.Context;

#nullable disable

namespace Termales.DAL.Migrations
{
    /// <summary>Tabla caja.ajustes_cierre_caja: historial de correcciones del sobrante/faltante de un
    /// cierre de caja ya guardado. Escrita a mano con SOLO esta tabla — el snapshot de EF venía
    /// desactualizado respecto a otras migraciones (clientes, salidas_producto), así que una migración
    /// autogenerada arrastraba DROP COLUMN dni en clientes. Aditiva: se puede volver al código anterior
    /// sin tocar la base.</summary>
    [DbContext(typeof(TermalesDbContext))]
    [Migration("20261029165145_AgregarAjusteCierreCaja")]
    public partial class AgregarAjusteCierreCaja : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ajustes_cierre_caja",
                schema: "caja",
                columns: table => new
                {
                    ajuste_cierre_caja_id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    cierre_caja_id = table.Column<int>(type: "integer", nullable: false),
                    fecha_ajuste = table.Column<DateTime>(type: "timestamp without time zone", nullable: false, defaultValueSql: "now()"),
                    usuario = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    efectivo_fisico_antes = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    efectivo_fisico_despues = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    yape_fisico_antes = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    yape_fisico_despues = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    diferencia_antes = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    diferencia_despues = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ajustes_cierre_caja", x => x.ajuste_cierre_caja_id);
                    table.ForeignKey(
                        name: "FK_ajustes_cierre_caja_cierres_caja_cierre_caja_id",
                        column: x => x.cierre_caja_id,
                        principalSchema: "caja",
                        principalTable: "cierres_caja",
                        principalColumn: "cierre_caja_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ajustes_cierre_caja_cierre_caja_id",
                schema: "caja",
                table: "ajustes_cierre_caja",
                column: "cierre_caja_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ajustes_cierre_caja",
                schema: "caja");
        }
    }
}
