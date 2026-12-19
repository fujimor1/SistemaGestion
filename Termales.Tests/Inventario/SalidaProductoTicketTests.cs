using Microsoft.EntityFrameworkCore;
using Termales.BLL.Services.Inventario;
using Termales.Common.DTOs.Inventario;
using Termales.DAL.UnitOfWork;
using Termales.Entities.Models.Inventario;
using Termales.Entities.Models.Tienda;
using Termales.Tests.Caja;
using Xunit;

namespace Termales.Tests.Inventario;

/// <summary>Número de ticket de las salidas de tienda, contra la base real dentro de una transacción que se revierte.</summary>
public class SalidaProductoTicketTests
{
    [BaseLocalFact]
    public async Task Lote_ComparteTicket_ElSiguienteSube_YGuardaElResponsable()
    {
        await using var db = BaseLocal.NuevoContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        var a = new Producto { Nombre = "ZZ Prod A", Precio = 2m, Stock = 20, Activo = true };
        var b = new Producto { Nombre = "ZZ Prod B", Precio = 3m, Stock = 20, Activo = true };
        db.AddRange(a, b);
        await db.SaveChangesAsync();
        var svc = new SalidaProductoService(new UnitOfWork(db));

        var antes = await svc.SiguienteTicketAsync();
        var lote = (await svc.RegistrarLoteAsync(new RegistrarSalidaProductoLoteDto
        {
            Motivo = "Directiva",
            Lineas = { new() { ProductoId = a.ProductoId, Cantidad = 2 }, new() { ProductoId = b.ProductoId, Cantidad = 3 } },
        }, "Carlos")).ToList();

        Assert.All(lote, s => Assert.Equal(antes, s.TicketNumero));      // las dos líneas, un solo ticket
        Assert.All(lote, s => Assert.Equal("Carlos", s.RegistradoPor));
        Assert.Equal(antes + 1, await svc.SiguienteTicketAsync());

        var individual = await svc.RegistrarAsync(new RegistrarSalidaProductoDto { ProductoId = a.ProductoId, Cantidad = 1 }, "Carlos");
        Assert.Equal(antes + 1, individual.TicketNumero);
        Assert.Equal(2, (await svc.ObtenerPorTicketAsync(antes)).Count());   // se recuperan por número de ticket
        Assert.Single(await svc.ObtenerPorTicketAsync(antes + 1));

        await tx.RollbackAsync();
    }

    [BaseLocalFact]
    public async Task Lote_QueFalla_NoConsumeTicket()
    {
        await using var db = BaseLocal.NuevoContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        var p = new Producto { Nombre = "ZZ Prod C", Precio = 2m, Stock = 1, Activo = true };
        db.Add(p);
        await db.SaveChangesAsync();
        var svc = new SalidaProductoService(new UnitOfWork(db));

        var antes = await svc.SiguienteTicketAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrarLoteAsync(new RegistrarSalidaProductoLoteDto
        {
            Motivo = "Directiva",
            Lineas = { new() { ProductoId = p.ProductoId, Cantidad = 5 } },   // stock insuficiente
        }, "Carlos"));

        Assert.Equal(antes, await svc.SiguienteTicketAsync());
        await tx.RollbackAsync();
    }

    [BaseLocalFact]
    public async Task Insumos_ComparteElCorrelativoConTienda_YElLoteUsaUnSoloTicket()
    {
        await using var db = BaseLocal.NuevoContexto();
        await using var tx = await db.Database.BeginTransactionAsync();
        var prod = new Producto { Nombre = "ZZ Prod D", Precio = 2m, Stock = 20, Activo = true };
        var ins1 = new Insumo { Nombre = "ZZ Insumo 1", TipoAmbiente = "comedor", Unidad = "kg", StockActual = 50 };
        var ins2 = new Insumo { Nombre = "ZZ Insumo 2", TipoAmbiente = "comedor", Unidad = "lt", StockActual = 50 };
        db.AddRange(prod, ins1, ins2);
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var tienda = new SalidaProductoService(uow);
        var insumos = new SalidaInsumoService(uow);

        var n = await tienda.SiguienteTicketAsync();
        var sp = await tienda.RegistrarAsync(new RegistrarSalidaProductoDto { ProductoId = prod.ProductoId, Cantidad = 1 }, "Carlos");
        Assert.Equal(n, sp.TicketNumero);

        // El siguiente ticket de insumos sigue al de tienda: nunca se repite un SIP-#### entre los dos historiales.
        Assert.Equal(n + 1, await insumos.SiguienteTicketAsync());
        var lote = (await insumos.RegistrarLoteAsync(new RegistrarSalidaLoteDto
        {
            Motivo = "Consumo diario",
            Lineas = { new() { InsumoId = ins1.InsumoId, Cantidad = 2 }, new() { InsumoId = ins2.InsumoId, Cantidad = 3 } },
        }, "Carlos")).ToList();
        Assert.All(lote, s => Assert.Equal(n + 1, s.TicketNumero));
        Assert.All(lote, s => Assert.Equal("Carlos", s.RegistradoPor));

        // Y la próxima salida de tienda sigue al de insumos.
        Assert.Equal(n + 2, await tienda.SiguienteTicketAsync());

        // Una salida individual de insumo abre su propio ticket; con ticketNumero explícito lo reutiliza.
        var suelta = await insumos.RegistrarAsync(new RegistrarSalidaInsumoDto { InsumoId = ins1.InsumoId, Cantidad = 1 }, "Carlos");
        Assert.Equal(n + 2, suelta.TicketNumero);
        var mismoTicket = await insumos.RegistrarAsync(new RegistrarSalidaInsumoDto { InsumoId = ins2.InsumoId, Cantidad = 1 }, "Carlos", suelta.TicketNumero);
        Assert.Equal(suelta.TicketNumero, mismoTicket.TicketNumero);

        await tx.RollbackAsync();
    }
}
