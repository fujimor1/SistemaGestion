using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Termales.BLL.Interfaces;
using Termales.BLL.Interfaces.Comedor;
using Termales.BLL.Services;
using Termales.BLL.Services.Comedor;
using Termales.Common.DTOs.Comedor;
using Termales.Common.DTOs.Comprobante;
using Termales.Common.Settings;
using Termales.DAL.Context;
using Termales.DAL.UnitOfWork;
using Termales.Entities.Enums;
using Termales.Entities.Models.Comedor;
using Termales.Entities.Models.Inventario;
using Termales.Entities.Models.Tienda;
using Termales.Tests.Caja;

namespace Termales.Tests.Comedor;

/// <summary>Liberación de mesa y devolución de stock al anular, cobrar y cancelar, contra la base
/// local dentro de una transacción que siempre se revierte.</summary>
public class OrdenCierreMesaTests
{
    // Dobles de impresora, caja y SignalR: toda llamada responde "ok" sin hacer nada.
    public class Mudo : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? metodo, object?[]? args) =>
            metodo!.ReturnType == typeof(Task<bool>) ? Task.FromResult(true)
            : metodo.ReturnType == typeof(Task) ? Task.CompletedTask
            : null;
    }

    private static T Doble<T>() where T : class => DispatchProxy.Create<T, Mudo>();

    private sealed class Hub : IHubContext<ComandaHub>, IHubClients, IClientProxy
    {
        public List<string> Eventos { get; } = new();
        public IHubClients Clients => this;
        public IGroupManager Groups => null!;
        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> e) => this;
        public IClientProxy Client(string c) => this;
        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> c) => this;
        public IClientProxy Group(string g) => this;
        public IClientProxy GroupExcept(string g, IReadOnlyList<string> e) => this;
        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> g) => this;
        public IClientProxy User(string u) => this;
        public IClientProxy Users(IReadOnlyList<string> u) => this;
        public Task SendCoreAsync(string metodo, object?[] args, CancellationToken ct = default)
        {
            Eventos.Add(metodo);
            return Task.CompletedTask;
        }
    }

    private sealed class SinHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class Escenario : IAsyncDisposable
    {
        public TermalesDbContext Db = null!;
        public IDbContextTransaction Tx = null!;
        public Hub Hub = new();
        public Mesa Mesa = null!, Secundaria = null!;
        public ItemMenu Plato = null!;
        public Insumo Insumo = null!;
        public Producto Gaseosa = null!;
        public int UsuarioId;

        public OrdenService Ordenes => new(new UnitOfWork(Db), Hub,
            Doble<IComandaPrinterService>(), Doble<IReciboPrinterService>(), new HttpContextAccessor());

        private ComprobanteService Comprobantes => new(new UnitOfWork(Db), new SinHttp(),
            Options.Create(new NubefactSettings { SerieNV = "ZZNV" }), new HttpContextAccessor(),
            null!, Doble<IReciboPrinterService>(), Doble<ICajaService>(), null!,
            Options.Create(new SunatSettings()), null!);

        // Cada llamada de la API usa un contexto nuevo: se limpia el rastreo para imitarlo.
        public T Fresco<T>(T servicio) { Db.ChangeTracker.Clear(); return servicio; }

        /// <summary>Orden con 2 platos de cocina (líneas separadas) y 1 gaseosa.</summary>
        public async Task<(int Orden, int PlatoA, int PlatoB, int Bebida)> CrearOrdenAsync(bool llevar = false)
        {
            var r = await Fresco(Ordenes).CrearAsync(new CrearOrdenDto
            {
                MesaId = llevar ? null : Mesa.MesaId,
                TipoEntrega = llevar ? "llevar" : "comedor",
                UsuarioId = UsuarioId,
                Detalles = new()
                {
                    new() { ItemMenuId = Plato.ItemMenuId, Cantidad = 1 },
                    new() { ItemMenuId = Plato.ItemMenuId, Cantidad = 2 },
                    new() { ProductoId = Gaseosa.ProductoId, Cantidad = 3 },
                },
            });
            Assert.True(r.Exito, r.Mensaje);
            var d = r.Data!.Detalles.OrderBy(x => x.OrdenDetalleId).ToList();
            return (r.Data.OrdenId, d[0].OrdenDetalleId, d[1].OrdenDetalleId, d[2].OrdenDetalleId);
        }

        public async Task ACajaAsync(int orden)
        {
            Assert.True((await Fresco(Ordenes).MarcarListaAsync(orden)).Exito);
            Assert.True((await Fresco(Ordenes).PasarACajaAsync(orden)).Exito);
        }

        public async Task CobrarAsync(int orden, params (int Detalle, int Cantidad)[] lineas)
        {
            var r = await Fresco(Comprobantes).GenerarComprobanteComedor(orden, new GenerarComprobanteComedorDto
            {
                TipoComprobante = "NV",
                MetodoPago = MetodoPago.Efectivo,
                Items = lineas.Select(l => new ItemComedorCobroDto { OrdenDetalleId = l.Detalle, Cantidad = l.Cantidad }).ToList(),
            });
            Assert.True(r.Exito, r.Mensaje);
        }

        public async Task AnularAsync(int detalle)
        {
            var r = await Fresco(Ordenes).EliminarDetalleAsync(detalle);
            Assert.True(r.Exito, r.Mensaje);
        }

        public Task<Orden> LeerOrdenAsync(int id) => Db.Ordenes.AsNoTracking().SingleAsync(o => o.OrdenId == id);
        public Task<Mesa> LeerMesaAsync(Mesa m) => Db.Mesas.AsNoTracking().SingleAsync(x => x.MesaId == m.MesaId);

        public async Task<(decimal Insumo, int Gaseosa)> StockAsync() => (
            (await Db.Insumos.AsNoTracking().SingleAsync(i => i.InsumoId == Insumo.InsumoId)).StockActual,
            (await Db.Productos.AsNoTracking().SingleAsync(p => p.ProductoId == Gaseosa.ProductoId)).Stock);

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
        var e = new Escenario { Db = db, Tx = await db.Database.BeginTransactionAsync() };
        e.UsuarioId = await db.Usuarios.Select(u => u.UsuarioId).FirstAsync();
        e.Mesa = new Mesa { Numero = 9901, Capacidad = 4 };
        e.Secundaria = new Mesa { Numero = 9902, Capacidad = 4, MesaPrincipal = e.Mesa };
        e.Insumo = new Insumo { Nombre = "ZZ Insumo Mesa", StockActual = 100 };
        e.Plato = new ItemMenu
        {
            Categoria = new CategoriaMenu { Nombre = "ZZ Categoria Mesa" }, Nombre = "ZZ Plato Mesa", Precio = 10m,
            Receta = { new RecetaInsumo { Insumo = e.Insumo, Cantidad = 1 } },
        };
        e.Gaseosa = new Producto { Nombre = "ZZ Gaseosa Mesa", Precio = 5m, Stock = 50, Activo = true };
        db.AddRange(e.Mesa, e.Secundaria, e.Plato, e.Gaseosa);
        await db.SaveChangesAsync();
        return e;
    }

    private static async Task AssertCerradaAsync(Escenario e, int orden, EstadoOrden estado)
    {
        var o = await e.LeerOrdenAsync(orden);
        Assert.Equal(estado, o.Estado);
        Assert.NotNull(o.FechaCierre);
        Assert.Equal(EstadoMesa.Disponible, (await e.LeerMesaAsync(e.Mesa)).Estado);
        var secundaria = await e.LeerMesaAsync(e.Secundaria);
        Assert.Equal(EstadoMesa.Disponible, secundaria.Estado);
        Assert.Null(secundaria.MesaPrincipalId);
    }

    // ── Liberación de mesa ───────────────────────────────────────────

    [BaseLocalFact]
    public async Task AnularYLuegoCobrar_LiberaLaMesa()
    {
        await using var e = await PrepararAsync();
        var (orden, a, b, bebida) = await e.CrearOrdenAsync();
        await e.ACajaAsync(orden);
        await e.AnularAsync(a);
        await e.CobrarAsync(orden, (b, 2), (bebida, 3));
        await AssertCerradaAsync(e, orden, EstadoOrden.Pagada);
    }

    [BaseLocalFact]
    public async Task CobrarYLuegoAnularLoQueFalta_LiberaLaMesa()
    {
        await using var e = await PrepararAsync();
        var (orden, a, b, bebida) = await e.CrearOrdenAsync();
        await e.ACajaAsync(orden);
        await e.CobrarAsync(orden, (b, 2), (bebida, 3));
        await e.AnularAsync(a);
        await AssertCerradaAsync(e, orden, EstadoOrden.Pagada);
        Assert.Contains("MesaDisponible", e.Hub.Eventos);
    }

    [BaseLocalFact]
    public async Task CobroParcialDeUnaLinea_YAnularElResto_LiberaLaMesa()
    {
        await using var e = await PrepararAsync();
        var (orden, a, b, bebida) = await e.CrearOrdenAsync();
        await e.ACajaAsync(orden);
        await e.CobrarAsync(orden, (a, 1), (b, 2), (bebida, 1));   // quedan 2 gaseosas
        await e.AnularAsync(bebida);
        await AssertCerradaAsync(e, orden, EstadoOrden.Pagada);
    }

    [BaseLocalFact]
    public async Task AnularTodoUnoPorUno_CancelaLaOrdenYLiberaLaMesa()
    {
        await using var e = await PrepararAsync();
        var (orden, a, b, bebida) = await e.CrearOrdenAsync();
        await e.AnularAsync(a);
        await e.AnularAsync(b);
        await e.AnularAsync(bebida);
        await AssertCerradaAsync(e, orden, EstadoOrden.Cancelada);
        Assert.Equal((100m, 50), await e.StockAsync());
    }

    [BaseLocalFact]
    public async Task AnularConPlatosPendientes_LaMesaSigueOcupada()
    {
        await using var e = await PrepararAsync();
        var (orden, a, b, _) = await e.CrearOrdenAsync();
        await e.ACajaAsync(orden);
        await e.CobrarAsync(orden, (b, 2));
        await e.AnularAsync(a);                                     // la gaseosa sigue sin cobrar
        Assert.Equal(EstadoOrden.ParaCobrar, (await e.LeerOrdenAsync(orden)).Estado);
        Assert.Equal(EstadoMesa.Ocupada, (await e.LeerMesaAsync(e.Mesa)).Estado);
        Assert.DoesNotContain("MesaDisponible", e.Hub.Eventos);
    }

    [BaseLocalFact]
    public async Task ParaLlevar_CobrarYAnularLoQueFalta_CierraLaOrden()
    {
        await using var e = await PrepararAsync();
        var (orden, a, b, bebida) = await e.CrearOrdenAsync(llevar: true);
        await e.ACajaAsync(orden);
        await e.CobrarAsync(orden, (b, 2), (bebida, 3));
        await e.AnularAsync(a);
        Assert.Equal(EstadoOrden.Pagada, (await e.LeerOrdenAsync(orden)).Estado);
    }

    // ── Stock al cancelar la orden completa ──────────────────────────

    [BaseLocalFact]
    public async Task CancelarOrdenIntacta_DevuelveTodoElStock()
    {
        await using var e = await PrepararAsync();
        var (orden, _, _, _) = await e.CrearOrdenAsync();
        Assert.True((await e.Fresco(e.Ordenes).CancelarAsync(orden, "prueba")).Exito);
        Assert.Equal((100m, 50), await e.StockAsync());
    }

    [BaseLocalFact]
    public async Task CancelarOrdenConUnPlatoAnulado_NoDevuelveSuStockDosVeces()
    {
        await using var e = await PrepararAsync();
        var (orden, a, _, bebida) = await e.CrearOrdenAsync();
        await e.AnularAsync(a);
        await e.AnularAsync(bebida);
        Assert.True((await e.Fresco(e.Ordenes).CancelarAsync(orden, "prueba")).Exito);
        Assert.Equal((100m, 50), await e.StockAsync());
    }

    [BaseLocalFact]
    public async Task CancelarOrdenConCobroParcial_NoDevuelveLoYaVendido()
    {
        await using var e = await PrepararAsync();
        var (orden, _, b, bebida) = await e.CrearOrdenAsync();
        await e.ACajaAsync(orden);
        await e.CobrarAsync(orden, (b, 2), (bebida, 1));
        Assert.True((await e.Fresco(e.Ordenes).CancelarAsync(orden, "prueba")).Exito);
        Assert.Equal((98m, 49), await e.StockAsync());              // vendidos: 2 platos y 1 gaseosa
    }
}
