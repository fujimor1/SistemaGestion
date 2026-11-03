using Microsoft.EntityFrameworkCore;
using Termales.BLL.Services;
using Termales.Common.DTOs.Caja;
using Termales.DAL.Context;
using Termales.Entities.Models.Caja;

namespace Termales.Tests.Caja;

/// <summary>Corrección de un cierre ya guardado contra la base real, dentro de una transacción que
/// siempre se revierte. Usa un día lejano sin datos reales.</summary>
public class AjusteCierreCajaServicioTests
{
    private static readonly DateTime Dia = new(2019, 5, 17);
    private const string DiaTexto = "2019-05-17";
    private const string Motivo = "Se olvidó anotar el faltante al cerrar";

    // Apertura 100, ventas 500 efectivo + 300 Yape, egresos 50 → esperado: efectivo 550, Yape 300.
    private static CierreCaja CierreSinDiferencias() => new()
    {
        Fecha = Dia, MontoApertura = 100, TotalSistema = 800, EfectivoSistema = 500, YapeSistema = 300,
        TotalEgresos = 50, EfectivoFisico = 550, YapeFisico = 300, TransferenciaFisico = 0, Diferencia = 0,
        MontoDejado = 0, EncargadoCierre = "test", FechaRegistro = DateTime.UtcNow,
    };

    private static async Task<(TermalesDbContext db, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, CierreCaja cierre)> PrepararAsync()
    {
        var db = BaseLocal.NuevoContexto();
        var tx = await db.Database.BeginTransactionAsync();
        var cierre = CierreSinDiferencias();
        db.CierresCaja.Add(cierre);
        await db.SaveChangesAsync();
        return (db, tx, cierre);
    }

    [BaseLocalFact]
    public async Task BuscarPorFecha_DevuelveElCierreConLoEsperadoPorMetodo()
    {
        var (db, tx, _) = await PrepararAsync();
        await using var _db = db; await using var _tx = tx;
        try
        {
            var r = await new CajaService(db).ObtenerCierrePorFechaAsync(Dia);

            Assert.NotNull(r);
            Assert.True(r!.PuedeCorregir);
            Assert.Equal(550m, r.EfectivoEsperado);
            Assert.Equal(300m, r.YapeEsperado);
            Assert.Equal(0m, r.DiferenciaEfectivo);
            Assert.Empty(r.Historial);
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task BuscarPorFecha_SinCierreEseDia_DevuelveNull()
    {
        await using var db = BaseLocal.NuevoContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            Assert.Null(await new CajaService(db).ObtenerCierrePorFechaAsync(new DateTime(2019, 5, 18)));
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task Corregir_ActualizaElCierre_YDejaElRegistroConAntesYDespues()
    {
        var (db, tx, cierre) = await PrepararAsync();
        await using var _db = db; await using var _tx = tx;
        try
        {
            var servicio = new CajaService(db);

            var r = await servicio.AjustarCierreAsync(cierre.CierreCajaId,
                new AjustarCierreDto { DiferenciaEfectivo = -5m, DiferenciaYape = 2m, Motivo = Motivo }, "supervisor.prueba");

            // El cierre quedó con lo nuevo.
            Assert.Equal(545m, r.Cierre.EfectivoFisico);
            Assert.Equal(302m, r.Cierre.YapeFisico);
            Assert.Equal(-3m, r.Cierre.Diferencia);
            Assert.Equal(-5m, r.DiferenciaEfectivo);
            Assert.Equal(2m, r.DiferenciaYape);

            // Y quedó el registro de quién, por qué y los valores de antes y después.
            var h = Assert.Single(r.Historial);
            Assert.Equal("supervisor.prueba", h.Usuario);
            Assert.Equal(Motivo, h.Motivo);
            Assert.Equal((550m, 545m), (h.EfectivoFisicoAntes, h.EfectivoFisicoDespues));
            Assert.Equal((300m, 302m), (h.YapeFisicoAntes, h.YapeFisicoDespues));
            Assert.Equal((0m, -3m), (h.DiferenciaAntes, h.DiferenciaDespues));

            // Releído de la base (no solo lo devuelto): realmente se guardó.
            db.ChangeTracker.Clear();
            var enBase = await db.CierresCaja.AsNoTracking().SingleAsync(c => c.CierreCajaId == cierre.CierreCajaId);
            Assert.Equal(-3m, enBase.Diferencia);
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task Corregir_LosReportesMuestranExactamenteLoQueSePidio()
    {
        var (db, tx, cierre) = await PrepararAsync();
        await using var _db = db; await using var _tx = tx;
        try
        {
            await new CajaService(db).AjustarCierreAsync(cierre.CierreCajaId,
                new AjustarCierreDto { DiferenciaEfectivo = -5m, DiferenciaYape = 2m, Motivo = Motivo }, "supervisor.prueba");
            db.ChangeTracker.Clear();
            var reportes = new ReporteService(db);

            var liquidacion = await reportes.ReporteLiquidacionCajaAsync(DiaTexto);
            Assert.Equal(-3m, liquidacion.Diferencia);
            Assert.Equal(-5m, liquidacion.DiferenciaEfectivo);
            Assert.Equal(2m, liquidacion.DiferenciaYape);

            var desglosado = await reportes.ReporteDesglosadoAsync(DiaTexto, DiaTexto);
            var dia = Assert.Single(desglosado.Ingresos, i => i.Fecha == new DateOnly(2019, 5, 17));
            Assert.Equal(-5m, dia.DiferenciaEfectivo);
            Assert.Equal(2m, dia.DiferenciaYape);
            Assert.Equal(3m, dia.Faltante);        // total −3 → "faltante 3"
            Assert.Null(dia.Sobrante);
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task Corregir_UnaValidacionQueFalla_NoDejaNadaGuardado()
    {
        var (db, tx, cierre) = await PrepararAsync();
        await using var _db = db; await using var _tx = tx;
        try
        {
            var servicio = new CajaService(db);

            // Faltante mayor que lo esperado → se rechaza.
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.AjustarCierreAsync(
                cierre.CierreCajaId, new AjustarCierreDto { DiferenciaEfectivo = -999m, Motivo = Motivo }, "supervisor.prueba"));
            Assert.Contains("mayor que lo esperado", ex.Message);

            db.ChangeTracker.Clear();
            Assert.Equal(0, await db.AjustesCierreCaja.CountAsync(a => a.CierreCajaId == cierre.CierreCajaId));
            Assert.Equal(0m, (await db.CierresCaja.AsNoTracking().SingleAsync(c => c.CierreCajaId == cierre.CierreCajaId)).Diferencia);
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task Corregir_UnCierreQueNoExiste_SeRechaza()
    {
        await using var db = BaseLocal.NuevoContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => new CajaService(db).AjustarCierreAsync(
                int.MaxValue, new AjustarCierreDto { DiferenciaEfectivo = -5m, Motivo = Motivo }, "x"));
        }
        finally { await tx.RollbackAsync(); }
    }

    [BaseLocalFact]
    public async Task VariasCorrecciones_QuedanTodasEnElHistorial_LaMasRecientePrimero()
    {
        var (db, tx, cierre) = await PrepararAsync();
        await using var _db = db; await using var _tx = tx;
        try
        {
            var servicio = new CajaService(db);
            await servicio.AjustarCierreAsync(cierre.CierreCajaId,
                new AjustarCierreDto { DiferenciaEfectivo = -5m, Motivo = "Primera corrección de prueba" }, "a");
            var r = await servicio.AjustarCierreAsync(cierre.CierreCajaId,
                new AjustarCierreDto { DiferenciaEfectivo = -8m, Motivo = "Segunda corrección de prueba" }, "b");

            Assert.Equal(2, r.Historial.Count);
            Assert.Equal("b", r.Historial[0].Usuario);                     // la más reciente primero
            Assert.Equal((545m, 542m), (r.Historial[0].EfectivoFisicoAntes, r.Historial[0].EfectivoFisicoDespues));
            Assert.Equal(-8m, r.DiferenciaEfectivo);
        }
        finally { await tx.RollbackAsync(); }
    }
}
