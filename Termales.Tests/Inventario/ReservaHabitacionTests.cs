using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Termales.BLL.Interfaces;
using Termales.BLL.Services;
using Termales.Common.DTOs;
using Termales.Common.DTOs.Comprobante;
using Termales.Common.Settings;
using Termales.DAL.Context;
using Termales.DAL.UnitOfWork;
using Termales.Entities.Enums;
using Termales.Entities.Models;
using Termales.Tests.Caja;
using Xunit;

namespace Termales.Tests.Inventario;

/// <summary>Reservas de habitación contra la base real, dentro de una transacción que siempre se revierte.</summary>
public class ReservaHabitacionTests
{
    private sealed class ImpresoraFalsa : IReciboPrinterService
    {
        public List<ReservaHabitacionDto> Reservas { get; } = new();
        public Task ImprimirReservaHabitacionAsync(ReservaHabitacionDto reserva) { Reservas.Add(reserva); return Task.CompletedTask; }

        public Task ImprimirAsync(ComprobanteResultadoDto resultado, IEnumerable<ItemReciboDto> items, string clienteLabel, MetodoPago metodoPago, decimal? montoEfectivoMixto) => Task.CompletedTask;
        public Task ImprimirTicketControlAsync(string titulo, string detalle) => Task.CompletedTask;
        public Task ImprimirPreCuentaAsync(string mesaLabel, string? mesero, IEnumerable<ItemReciboDto> items, decimal total) => Task.CompletedTask;
        public Task ImprimirSalidaInventarioAsync(int ticketNumero, DateTime fechaUtc, string? motivo, string? responsable, string? observacion, IEnumerable<(decimal Cantidad, string Descripcion)> items) => Task.CompletedTask;
    }

    private sealed record Escenario(
        TermalesDbContext Db, IDbContextTransaction Tx, ReservaHabitacionService Servicio,
        ImpresoraFalsa Impresora, Habitacion H1, Habitacion H2) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Tx.RollbackAsync();
            await Tx.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    private static async Task<Escenario> PrepararAsync()
    {
        var db = BaseLocal.NuevoContexto();
        var tx = await db.Database.BeginTransactionAsync();
        var h1 = new Habitacion { Nombre = "ZZ Hab 304", Capacidad = 2, Precio = 75m, Orden = 9998 };
        var h2 = new Habitacion { Nombre = "ZZ Hab 305", Capacidad = 2, Precio = 90m, Orden = 9999 };
        db.AddRange(h1, h2);
        await db.SaveChangesAsync();
        var impresora = new ImpresoraFalsa();
        return new Escenario(db, tx, new ReservaHabitacionService(new UnitOfWork(db), impresora), impresora, h1, h2);
    }

    private static GuardarReservaHabitacionDto Dto(int habitacionId, string ingreso, string salida,
        decimal? total = null, decimal adelanto = 0, string? horaIngreso = null) => new()
    {
        HabitacionId = habitacionId,
        Dni = "45871236",
        FechaIngreso = DateOnly.Parse(ingreso),
        FechaSalida = DateOnly.Parse(salida),
        HoraIngreso = horaIngreso,
        Total = total,
        Adelanto = adelanto,
    };

    [BaseLocalFact]
    public async Task Crear_CalculaNochesYTotalPorDefecto_NoImprimeYNumeraCorrelativo()
    {
        await using var e = await PrepararAsync();

        var r1 = await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-03-11", "2030-03-14", adelanto: 100m, horaIngreso: "15:00"), "Carlos");
        var r2 = await e.Servicio.CrearAsync(Dto(e.H2.HabitacionId, "2030-03-11", "2030-03-12"), "Carlos");

        Assert.True(r1.Exito, r1.Mensaje);
        var d = r1.Data!;
        Assert.Equal(3, d.Noches);
        Assert.Equal(75m, d.TarifaNoche);
        Assert.Equal(225m, d.Total);          // 3 noches × 75
        Assert.Equal(125m, d.Pendiente);      // 225 - 100
        Assert.Equal("15:00", d.HoraIngreso);
        Assert.Null(d.HoraSalida);
        Assert.Equal("Reservada", d.EstadoDescripcion);
        Assert.Equal("Carlos", d.RegistradoPor);
        Assert.Equal(d.Numero + 1, r2.Data!.Numero);
        Assert.StartsWith("RHB-", d.NumeroFormateado);
        // Crear NO imprime: el ticket se ve primero en pantalla y se imprime aparte.
        Assert.Empty(e.Impresora.Reservas);
    }

    [BaseLocalFact]
    public async Task Imprimir_MandaElTicketALaImpresora_SoloAlPedirlo()
    {
        await using var e = await PrepararAsync();
        var r = (await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-11-01", "2030-11-03"), "x")).Data!;
        Assert.Empty(e.Impresora.Reservas);

        Assert.True((await e.Servicio.ImprimirAsync(r.ReservaHabitacionId)).Exito);
        Assert.Single(e.Impresora.Reservas);
        Assert.False((await e.Servicio.ImprimirAsync(int.MaxValue)).Exito);
    }

    [BaseLocalFact]
    public async Task Crear_ElTotalLoPoneElEncargado_NoSeRecalcula()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-04-01", "2030-04-03", total: 150m, adelanto: 50m), "x");
        Assert.True(r.Exito, r.Mensaje);
        Assert.Equal(150m, r.Data!.Total);
        Assert.Equal(100m, r.Data.Pendiente);
    }

    [BaseLocalFact]
    public async Task Crear_Rechaza_FechasInvertidas_AdelantoMayorAlTotal_DniCorto_YHoraInvalida()
    {
        await using var e = await PrepararAsync();

        Assert.False((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-05-10", "2030-05-10"), "x")).Exito);
        Assert.False((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-05-10", "2030-05-09"), "x")).Exito);
        Assert.False((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-05-10", "2030-05-11", total: 75m, adelanto: 80m), "x")).Exito);
        var corto = Dto(e.H1.HabitacionId, "2030-05-10", "2030-05-11"); corto.Dni = "123";
        Assert.False((await e.Servicio.CrearAsync(corto, "x")).Exito);
        Assert.False((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-05-10", "2030-05-11", horaIngreso: "25:99"), "x")).Exito);
        Assert.Empty(e.Impresora.Reservas);
    }

    [BaseLocalFact]
    public async Task Cruce_DeFechasEnLaMismaHabitacion_SeRechaza_PeroSalirElDiaQueOtroEntraNo()
    {
        await using var e = await PrepararAsync();
        Assert.True((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-06-10", "2030-06-13"), "x")).Exito);

        var cruce = await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-06-12", "2030-06-15"), "x");
        Assert.False(cruce.Exito);
        Assert.Contains("RHB-", cruce.Mensaje);

        Assert.True((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-06-13", "2030-06-15"), "x")).Exito);   // entra el día que el otro sale
        Assert.True((await e.Servicio.CrearAsync(Dto(e.H2.HabitacionId, "2030-06-12", "2030-06-15"), "x")).Exito);   // otra habitación
    }

    [BaseLocalFact]
    public async Task Editar_CambiaDeCuartoYFechas_RevalidaCruces_YNoSeCruzaConSiMisma()
    {
        await using var e = await PrepararAsync();
        var a = (await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-07-10", "2030-07-13"), "x")).Data!;
        await e.Servicio.CrearAsync(Dto(e.H2.HabitacionId, "2030-07-11", "2030-07-12"), "x");

        // A sí misma: extender un día no es cruce con su propia reserva.
        var ext = await e.Servicio.EditarAsync(a.ReservaHabitacionId, Dto(e.H1.HabitacionId, "2030-07-10", "2030-07-14"));
        Assert.True(ext.Exito, ext.Mensaje);
        Assert.Equal(4, ext.Data!.Noches);

        // Mover al cuarto que ya está tomado esos días: se rechaza.
        Assert.False((await e.Servicio.EditarAsync(a.ReservaHabitacionId, Dto(e.H2.HabitacionId, "2030-07-10", "2030-07-13"))).Exito);

        // Mover a ese cuarto en otras fechas: pasa.
        var mover = await e.Servicio.EditarAsync(a.ReservaHabitacionId, Dto(e.H2.HabitacionId, "2030-07-20", "2030-07-22"));
        Assert.True(mover.Exito, mover.Mensaje);
        Assert.Equal(e.H2.Nombre, mover.Data!.HabitacionNombre);
    }

    [BaseLocalFact]
    public async Task CheckIn_OcupaLaHabitacion_YCheckOut_LaLiberaPorLimpiar_YNoSePuedeEditarEnCurso()
    {
        await using var e = await PrepararAsync();
        var r = (await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-08-01", "2030-08-03"), "x")).Data!;

        var ci = await e.Servicio.CheckInAsync(r.ReservaHabitacionId);
        Assert.True(ci.Exito, ci.Mensaje);
        Assert.Equal((int)EstadoReservaHabitacion.EnCurso, ci.Data!.Estado);
        var hab = await e.Db.Habitaciones.AsNoTracking().SingleAsync(h => h.HabitacionId == e.H1.HabitacionId);
        Assert.True(hab.Ocupado);
        Assert.NotNull(hab.FechaCheckIn);

        Assert.False((await e.Servicio.EditarAsync(r.ReservaHabitacionId, Dto(e.H1.HabitacionId, "2030-08-01", "2030-08-04"))).Exito);
        Assert.False((await e.Servicio.CancelarAsync(r.ReservaHabitacionId)).Exito);
        Assert.False((await e.Servicio.CheckInAsync(r.ReservaHabitacionId)).Exito);   // ya no está Reservada

        var co = await e.Servicio.CheckOutAsync(r.ReservaHabitacionId);
        Assert.True(co.Exito, co.Mensaje);
        Assert.Equal((int)EstadoReservaHabitacion.Finalizada, co.Data!.Estado);
        hab = await e.Db.Habitaciones.AsNoTracking().SingleAsync(h => h.HabitacionId == e.H1.HabitacionId);
        Assert.False(hab.Ocupado);
        Assert.Equal(EstadoLimpieza.PorLimpiar, hab.EstadoLimpieza);
    }

    [BaseLocalFact]
    public async Task CheckIn_SeRechaza_SiLaHabitacionEstaOcupadaOPorLimpiar()
    {
        await using var e = await PrepararAsync();
        var r = (await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-09-01", "2030-09-03"), "x")).Data!;

        var hab = await e.Db.Habitaciones.SingleAsync(h => h.HabitacionId == e.H1.HabitacionId);
        hab.Ocupado = true;
        await e.Db.SaveChangesAsync();
        Assert.False((await e.Servicio.CheckInAsync(r.ReservaHabitacionId)).Exito);

        hab.Ocupado = false; hab.EstadoLimpieza = EstadoLimpieza.PorLimpiar;
        await e.Db.SaveChangesAsync();
        Assert.False((await e.Servicio.CheckInAsync(r.ReservaHabitacionId)).Exito);
    }

    [BaseLocalFact]
    public async Task Cancelar_LiberaLasFechas_YLaCanceladaNoCuentaParaCruces()
    {
        await using var e = await PrepararAsync();
        var r = (await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-10-01", "2030-10-04"), "x")).Data!;
        Assert.False((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-10-02", "2030-10-03"), "x")).Exito);

        Assert.True((await e.Servicio.CancelarAsync(r.ReservaHabitacionId)).Exito);
        Assert.True((await e.Servicio.CrearAsync(Dto(e.H1.HabitacionId, "2030-10-02", "2030-10-03"), "x")).Exito);
        Assert.False((await e.Servicio.EditarAsync(r.ReservaHabitacionId, Dto(e.H1.HabitacionId, "2030-10-01", "2030-10-04"))).Exito);
    }

    // ── Ticket ───────────────────────────────────────────────────────

    private static string ArmarTicket(ReservaHabitacionDto r)
    {
        var svc = new ReciboPrinterService(
            Options.Create(new ImpresoraComandaSettings { AnchoTicket = 42 }),
            Options.Create(new EmpresaSettings { RazonSocial = "EMPRESA DE PRUEBA" }),
            null!);
        var m = typeof(ReciboPrinterService).GetMethod("ConstruirTicketReservaHabitacion",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        return Encoding.ASCII.GetString((byte[])m.Invoke(svc, new object[] { r })!);
    }

    [Fact]
    public void Ticket_MuestraReservaEstadoDniTotalAdelantoYPendiente_SinFirmas()
    {
        var t = ArmarTicket(new ReservaHabitacionDto
        {
            NumeroFormateado = "RHB-0001", EstadoDescripcion = "Reservada",
            FechaCreacion = new DateTime(2026, 12, 19, 19, 32, 0, DateTimeKind.Utc),
            Dni = "45871236", RegistradoPor = "Carlos Mendoza", HabitacionNombre = "Hab. 304",
            FechaIngreso = new DateOnly(2026, 12, 11), HoraIngreso = "15:00",
            FechaSalida = new DateOnly(2026, 12, 14), Noches = 3,
            TarifaNoche = 75m, Total = 225m, Adelanto = 100m, Pendiente = 125m,
        });

        Assert.Contains("RHB-0001", t);
        Assert.Contains("Reservada", t);
        Assert.Contains("19/12/2026 14:32", t);               // Lima, no UTC
        Assert.Contains("45871236", t);
        Assert.Contains("Check-in  : 11/12/2026 15:00", t);   // con hora
        Assert.Contains("Check-out : 14/12/2026", t);
        Assert.DoesNotContain("14/12/2026 ", t);              // sin hora no se inventa una
        Assert.Contains("3 noches", t);
        Assert.Contains("S/ 225.00", t);
        Assert.Contains("Adelanto", t);
        Assert.Contains("S/ 100.00", t);
        Assert.Contains("PENDIENTE", t);
        Assert.Contains("S/ 125.00", t);
        Assert.DoesNotContain("Firma", t);
    }
}
