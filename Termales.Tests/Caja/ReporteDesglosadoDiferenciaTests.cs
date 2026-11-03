using Termales.BLL.Services;
using Termales.Common.DTOs.Caja;
using Termales.DAL.Context;
using Termales.Entities.Models.Caja;

namespace Termales.Tests.Caja;

/// <summary>Reporte desglosado contra la base real, en una transacción que siempre se revierte (día
/// lejano sin datos). La diferencia (sobrante/faltante) vive solo en sus columnas: las columnas
/// Efectivo y Yape son lo que registró el sistema, y los netos la cuentan UNA sola vez.</summary>
public class ReporteDesglosadoDiferenciaTests
{
    private static readonly DateTime Dia = new(2019, 6, 14);
    private const string DiaTexto = "2019-06-14";

    // Apertura 100, ventas 500 efectivo + 300 Yape, egresos 50 → esperado: efectivo 550, Yape 300.
    private static async Task<(TermalesDbContext db, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, CierreCaja cierre)>
        PrepararAsync(decimal efectivoContado)
    {
        var db = BaseLocal.NuevoContexto();
        var tx = await db.Database.BeginTransactionAsync();
        db.AperturasCaja.Add(new AperturaCaja { Fecha = Dia, MontoInicial = 100, Responsable = "test", FechaRegistro = DateTime.UtcNow });
        var cierre = new CierreCaja
        {
            Fecha = Dia, MontoApertura = 100, TotalSistema = 800, EfectivoSistema = 500, YapeSistema = 300,
            TotalEgresos = 50, EfectivoFisico = efectivoContado, YapeFisico = 300, TransferenciaFisico = 0,
            Diferencia = efectivoContado - 550, MontoDejado = 0, EncargadoCierre = "test", FechaRegistro = DateTime.UtcNow,
        };
        db.CierresCaja.Add(cierre);
        await db.SaveChangesAsync();
        return (db, tx, cierre);
    }

    private static async Task<Termales.Common.DTOs.Reporte.IngresoDiarioDesglosadoDto> FilaAsync(TermalesDbContext db)
    {
        var r = await new ReporteService(db).ReporteDesglosadoAsync(DiaTexto, DiaTexto);
        return Assert.Single(r.Ingresos);
    }

    [BaseLocalFact]
    public async Task CierreQueCuadra_NetoTotalEsVentasMenosEgresos()
    {
        var (db, tx, _) = await PrepararAsync(550);
        await using var _db = db; await using var _tx = tx;
        try
        {
            var f = await FilaAsync(db);
            Assert.Equal(500m, f.Efectivo);
            Assert.Equal(300m, f.Yape);
            Assert.Equal(450m, f.NetoEfectivo);   // 550 contado − 100 de apertura
            Assert.Equal(300m, f.NetoYape);
            Assert.Equal(750m, f.NetoTotal);      // 800 de ventas − 50 de egresos
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task Faltante_NoCambiaLasColumnasEfectivoYYape_YElNetoLoCuentaUnaVez()
    {
        var (db, tx, _) = await PrepararAsync(530); // faltan 20 en efectivo
        await using var _db = db; await using var _tx = tx;
        try
        {
            var f = await FilaAsync(db);
            Assert.Equal(500m, f.Efectivo);       // sigue siendo lo del sistema: la diferencia no entra aquí
            Assert.Equal(-20m, f.DiferenciaEfectivo);
            Assert.Equal(0m, f.DiferenciaYape);
            Assert.Equal(20m, f.Faltante);
            Assert.Equal(430m, f.NetoEfectivo);   // 530 contado − 100 (no 410: el faltante no se resta otra vez)
            Assert.Equal(730m, f.NetoTotal);
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task CorregirElCierre_MueveElNetoTotalExactamenteLoCorregido()
    {
        var (db, tx, cierre) = await PrepararAsync(530); // faltan 20
        await using var _db = db; await using var _tx = tx;
        try
        {
            var antes = await FilaAsync(db);

            // Se corrige: el faltante de efectivo pasa de −20 a 0.
            await new CajaService(db).AjustarCierreAsync(cierre.CierreCajaId,
                new AjustarCierreDto { DiferenciaEfectivo = 0, DiferenciaYape = 0, Motivo = "Se había contado mal el efectivo" }, "test");

            var despues = await FilaAsync(db);
            Assert.Equal(500m, despues.Efectivo);                       // la columna del sistema no se mueve
            Assert.Equal(0m, despues.DiferenciaEfectivo);
            Assert.Equal(20m, despues.NetoTotal - antes.NetoTotal);     // 20, no 40
            Assert.Equal(750m, despues.NetoTotal);
        }
        finally { await tx.RollbackAsync(); }
    }
}
