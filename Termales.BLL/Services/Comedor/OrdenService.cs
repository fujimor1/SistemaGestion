using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Termales.BLL.Interfaces;
using Termales.BLL.Interfaces.Comedor;
using Termales.Common.DTOs.Comedor;
using Termales.Common.DTOs.Comprobante;
using Termales.Common.Helpers;
using Termales.Common.Wrappers;
using Termales.DAL.UnitOfWork;
using Termales.Entities.Enums;
using Termales.Entities.Models.Comedor;

namespace Termales.BLL.Services.Comedor;

public class OrdenService : IOrdenService
{
    private readonly IUnitOfWork _uow;
    private readonly IHubContext<ComandaHub> _hub;
    private readonly IComandaPrinterService _printer;
    private readonly IReciboPrinterService _reciboPrinter;
    private readonly IHttpContextAccessor _accessor;

    public OrdenService(
        IUnitOfWork uow, IHubContext<ComandaHub> hub, IComandaPrinterService printer,
        IReciboPrinterService reciboPrinter, IHttpContextAccessor accessor)
    {
        _uow = uow;
        _hub = hub;
        _printer = printer;
        _reciboPrinter = reciboPrinter;
        _accessor = accessor;
    }

    public async Task<ApiResponse<OrdenDto>> ObtenerPorIdAsync(int id)
    {
        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(id);
        if (orden is null)
            return ApiResponse<OrdenDto>.Fallido("Orden no encontrada");
        return ApiResponse<OrdenDto>.Exitoso(MapearDto(orden));
    }

    public async Task<ApiResponse<OrdenDto>> ObtenerActivaPorMesaAsync(int mesaId)
    {
        var mesaEfectiva = await ResolverMesaEfectivaIdAsync(mesaId);
        var orden = await _uow.Ordenes.ObtenerActivaPorMesaAsync(mesaEfectiva);
        if (orden is null)
            return ApiResponse<OrdenDto>.Fallido("No hay orden activa en esta mesa");
        return ApiResponse<OrdenDto>.Exitoso(MapearDto(orden));
    }

    // Si la mesa consultada es "secundaria" (está unida a otra), la orden en
    // realidad vive en la mesa "principal" del grupo — acá se resuelve cuál
    // ID de mesa usar de verdad.
    private async Task<int> ResolverMesaEfectivaIdAsync(int mesaId)
    {
        var mesa = await _uow.Mesas.ObtenerPorIdAsync(mesaId);
        return mesa?.MesaPrincipalId ?? mesaId;
    }

    public async Task<ApiResponse<IEnumerable<OrdenDto>>> ObtenerPorEstadoAsync(EstadoOrden estado)
    {
        var ordenes = await _uow.Ordenes.ObtenerPorEstadoAsync(estado);
        return ApiResponse<IEnumerable<OrdenDto>>.Exitoso(ordenes.Select(MapearDto));
    }

    public async Task<ApiResponse<IEnumerable<OrdenDto>>> ObtenerPorFechaAsync(DateTime fecha)
    {
        var ordenes = await _uow.Ordenes.ObtenerPorFechaAsync(fecha);
        return ApiResponse<IEnumerable<OrdenDto>>.Exitoso(ordenes.Select(MapearDto));
    }

    public async Task<ApiResponse<IEnumerable<OrdenDto>>> ObtenerLlevarActivasAsync(bool soloCreadasPorMozo)
    {
        var ordenes = await _uow.Ordenes.ObtenerLlevarActivasAsync(soloCreadasPorMozo);
        return ApiResponse<IEnumerable<OrdenDto>>.Exitoso(ordenes.Select(MapearDto));
    }

    public async Task<ApiResponse<OrdenDto>> CrearAsync(CrearOrdenDto dto)
    {
        var esLlevar = dto.TipoEntrega.Equals("llevar", StringComparison.OrdinalIgnoreCase);

        Mesa? mesa = null;
        if (esLlevar)
        {
            if (dto.MesaId is not null)
                return ApiResponse<OrdenDto>.Fallido("Un pedido para llevar no debe llevar mesa");
        }
        else
        {
            if (dto.MesaId is null)
                return ApiResponse<OrdenDto>.Fallido("Debes indicar la mesa para un pedido en el comedor");

            mesa = await _uow.Mesas.ObtenerConSecundariasAsync(dto.MesaId.Value);
            if (mesa is null || !mesa.Activo)
                return ApiResponse<OrdenDto>.Fallido("Mesa no encontrada");

            // Si es una mesa "secundaria" (unida a otra), la orden se crea
            // sobre la mesa "principal" del grupo — así la cuenta sale unida.
            if (mesa.MesaPrincipalId is int principalId)
            {
                mesa = await _uow.Mesas.ObtenerConSecundariasAsync(principalId)
                    ?? throw new InvalidOperationException("Mesa principal del grupo no encontrada");
            }

            var ordenActiva = await _uow.Ordenes.ObtenerActivaPorMesaAsync(mesa.MesaId);
            if (ordenActiva is not null)
                return ApiResponse<OrdenDto>.Fallido("La mesa ya tiene una orden activa");
        }

        var detalles = new List<OrdenDetalle>();
        decimal total = 0;

        foreach (var item in dto.Detalles)
        {
            var (detalle, error) = await ConstruirDetalleAsync(item);
            if (error is not null) return ApiResponse<OrdenDto>.Fallido(error);

            detalles.Add(detalle!);
            total += detalle!.PrecioUnitario * detalle.Cantidad;
        }

        var orden = new Orden
        {
            MesaId = mesa?.MesaId,
            TipoEntrega = esLlevar ? "llevar" : "comedor",
            UsuarioId = dto.UsuarioId,
            Estado = EstadoOrden.EnCocina,
            Total = total,
            Observaciones = dto.Observaciones,
            Detalles = detalles
        };

        if (mesa is not null)
        {
            mesa.Estado = EstadoMesa.Ocupada;
            await _uow.Mesas.ActualizarAsync(mesa);
            // Las mesas secundarias del grupo también se ven "ocupadas".
            foreach (var secundaria in mesa.MesasSecundarias)
            {
                secundaria.Estado = EstadoMesa.Ocupada;
                await _uow.Mesas.ActualizarAsync(secundaria);
            }
        }
        await _uow.Ordenes.AgregarAsync(orden);
        await _uow.GuardarCambiosAsync();

        var ordenCompleta = await _uow.Ordenes.ObtenerConDetallesAsync(orden.OrdenId);
        var ordenDto = MapearDto(ordenCompleta!);

        await _hub.Clients.Group("cocina").SendAsync("NuevaPedido", ordenDto);
        // Van al ticket impreso todos los ítems de la orden, no solo los platos de
        // cocina — el mesero necesita ver también los productos de tienda (gaseosa,
        // snack, etc.) que pidió la mesa, aunque la cocina no los prepare.
        var itemsComanda = ordenCompleta!.Detalles.ToList();
        if (itemsComanda.Count > 0)
            await _printer.ImprimirAsync(ordenCompleta, itemsComanda, "COMANDA NUEVA");

        return ApiResponse<OrdenDto>.Exitoso(ordenDto, "Orden creada exitosamente");
    }

    public async Task<ApiResponse<OrdenDto>> AgregarItemsAsync(int ordenId, AgregarItemsOrdenDto dto)
    {
        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(ordenId);
        if (orden is null)
            return ApiResponse<OrdenDto>.Fallido("Orden no encontrada");

        if (orden.Estado == EstadoOrden.Pagada || orden.Estado == EstadoOrden.Cancelada)
            return ApiResponse<OrdenDto>.Fallido("No se pueden agregar items a una orden cerrada o cancelada");

        var nuevosDetalles = new List<OrdenDetalle>();

        foreach (var item in dto.Items)
        {
            var (detalle, error) = await ConstruirDetalleAsync(item);
            if (error is not null) return ApiResponse<OrdenDto>.Fallido(error);

            detalle!.OrdenId = ordenId;
            orden.Detalles.Add(detalle);
            nuevosDetalles.Add(detalle);
            orden.Total += detalle.PrecioUnitario * detalle.Cantidad;
        }

        // Si la orden ya estaba en un estado posterior a "en cocina" (lista,
        // para cobrar), agregar más ítems la regresa a cocina — hay comida
        // nueva que preparar (o, si son solo productos de tienda, igual
        // vuelve a "en cocina" para que el mesero repita el flujo normal de
        // "Marcar lista" antes de pasar a caja).
        orden.Estado = EstadoOrden.EnCocina;
        await _uow.Ordenes.ActualizarAsync(orden);
        await _uow.GuardarCambiosAsync();

        var ordenDto = MapearDto(orden);
        await _hub.Clients.Group("cocina").SendAsync("NuevaPedido", ordenDto);
        if (nuevosDetalles.Count > 0)
            await _printer.ImprimirAsync(orden, nuevosDetalles, "AGREGADO A COMANDA");

        return ApiResponse<OrdenDto>.Exitoso(ordenDto, "Items agregados exitosamente");
    }

    // Construye un OrdenDetalle a partir de la entrada del cliente: valida
    // que venga exactamente un tipo de ítem (plato de cocina O producto de
    // tienda), resuelve su precio, y aplica el descuento de stock que le
    // corresponda (receta de insumos para platos, stock directo para
    // productos).
    private async Task<(OrdenDetalle? Detalle, string? Error)> ConstruirDetalleAsync(CrearOrdenDetalleDto item)
    {
        if ((item.ItemMenuId is null) == (item.ProductoId is null))
            return (null, "Cada ítem debe ser un plato del menú o un producto de tienda (no ambos ni ninguno)");

        if (item.ItemMenuId is int itemMenuId)
        {
            var itemMenu = await _uow.ItemsMenu.ObtenerConRecetaAsync(itemMenuId);
            if (itemMenu is null || !itemMenu.Activo)
                return (null, $"El item de menú {itemMenuId} no existe o no está disponible");

            var detalle = new OrdenDetalle
            {
                ItemMenuId = itemMenuId,
                ItemMenu = itemMenu,
                Cantidad = item.Cantidad,
                PrecioUnitario = itemMenu.Precio,
                Observaciones = item.Observaciones,
                Estado = EstadoOrdenDetalle.Pendiente,
            };

            // Antes el cocinero registraba el consumo de insumos manualmente
            // al final del día; ahora se descuenta solo apenas se envía el
            // pedido a cocina, según la receta de cada plato.
            await ConsumirRecetaAsync(itemMenu, item.Cantidad);

            return (detalle, null);
        }

        var producto = await _uow.Productos.ObtenerPorIdAsync(item.ProductoId!.Value);
        if (producto is null || !producto.Activo)
            return (null, $"El producto {item.ProductoId} no existe o no está disponible");

        producto.Stock -= item.Cantidad;
        await _uow.Productos.ActualizarAsync(producto);

        return (new OrdenDetalle
        {
            ProductoId = producto.ProductoId,
            Producto = producto,
            Cantidad = item.Cantidad,
            PrecioUnitario = producto.Precio,
            Observaciones = item.Observaciones,
            Estado = EstadoOrdenDetalle.Pendiente,
        }, null);
    }

    public async Task<ApiResponse<OrdenDetalleDto>> ActualizarEstadoDetalleAsync(int detalleId, ActualizarEstadoDetalleDto dto)
    {
        var detalle = await _uow.Ordenes.BuscarAsync(o =>
            o.Detalles.Any(d => d.OrdenDetalleId == detalleId));

        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(
            detalle.FirstOrDefault()?.OrdenId ?? 0);

        if (orden is null)
            return ApiResponse<OrdenDetalleDto>.Fallido("Detalle no encontrado");

        var detalleOrden = orden.Detalles.FirstOrDefault(d => d.OrdenDetalleId == detalleId);
        if (detalleOrden is null)
            return ApiResponse<OrdenDetalleDto>.Fallido("Detalle no encontrado");

        detalleOrden.Estado = dto.Estado;

        // Cuando cocina termina todos los items → regresa al mozo como Lista
        if (orden.Detalles.All(d => d.Estado == EstadoOrdenDetalle.Listo))
        {
            orden.Estado = EstadoOrden.Lista;
            await _hub.Clients.Group($"mesero-{orden.UsuarioId}").SendAsync("PedidoListo", orden.OrdenId);
        }

        await _uow.Ordenes.ActualizarAsync(orden);
        await _uow.GuardarCambiosAsync();

        var detalleDto = MapearDetalleDto(detalleOrden);
        await _hub.Clients.Group($"mesero-{orden.UsuarioId}").SendAsync("ItemActualizado", detalleDto);

        return ApiResponse<OrdenDetalleDto>.Exitoso(detalleDto, "Estado actualizado exitosamente");
    }

    // Sin pantalla de cocina (se reemplazó por el ticket impreso), es el
    // propio mesero quien marca la orden como lista una vez que la retira
    // de cocina, en vez de que cocina vaya marcando item por item.
    public async Task<ApiResponse<OrdenDto>> MarcarListaAsync(int ordenId)
    {
        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(ordenId);
        if (orden is null)
            return ApiResponse<OrdenDto>.Fallido("Orden no encontrada");

        if (orden.Estado != EstadoOrden.EnCocina)
            return ApiResponse<OrdenDto>.Fallido("Solo se pueden marcar como listas las órdenes que están en cocina");

        // Los ítems que el mesero ya sacó de la orden (Cancelado) no deben
        // revivir acá — si no, "Marcar lista" los hace reaparecer como listos.
        foreach (var detalle in orden.Detalles.Where(d => d.Estado != EstadoOrdenDetalle.Cancelado))
            detalle.Estado = EstadoOrdenDetalle.Listo;

        orden.Estado = EstadoOrden.Lista;
        await _uow.Ordenes.ActualizarAsync(orden);
        await _uow.GuardarCambiosAsync();

        return ApiResponse<OrdenDto>.Exitoso(MapearDto(orden), "Orden marcada como lista");
    }

    public async Task<ApiResponse<OrdenDto>> PasarACajaAsync(int ordenId)
    {
        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(ordenId);
        if (orden is null)
            return ApiResponse<OrdenDto>.Fallido("Orden no encontrada");

        if (orden.Estado != EstadoOrden.Lista)
            return ApiResponse<OrdenDto>.Fallido("Solo se pueden pasar a caja órdenes que cocina marcó como listas");

        orden.Estado = EstadoOrden.ParaCobrar;
        await _uow.Ordenes.ActualizarAsync(orden);
        await _uow.GuardarCambiosAsync();

        var ordenDto = MapearDto(orden);
        await _hub.Clients.Group("cajero").SendAsync("OrdenParaCobrar", ordenDto);

        return ApiResponse<OrdenDto>.Exitoso(ordenDto, "Orden enviada a caja");
    }

    public async Task<ApiResponse<OrdenDto>> CerrarOrdenAsync(int ordenId)
    {
        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(ordenId);
        if (orden is null)
            return ApiResponse<OrdenDto>.Fallido("Orden no encontrada");

        var sinCobrar = orden.Detalles.Any(d =>
            d.Estado != EstadoOrdenDetalle.Cancelado && d.ComprobanteId is null);
        if (sinCobrar)
            return ApiResponse<OrdenDto>.Fallido("Hay platos sin cobrar, no se puede cerrar la mesa");

        orden.Estado = EstadoOrden.Pagada;
        orden.FechaCierre = DateTime.UtcNow;

        await LiberarMesaAsync(orden);
        await _uow.Ordenes.ActualizarAsync(orden);
        await _uow.GuardarCambiosAsync();

        if (orden.MesaId is int mesaIdLiberada)
            await _hub.Clients.All.SendAsync("MesaDisponible", mesaIdLiberada);

        return ApiResponse<OrdenDto>.Exitoso(MapearDto(orden), "Orden cerrada exitosamente");
    }

    // Libera la mesa de la orden (y sus mesas secundarias unidas, si las
    // tiene) al cerrar/cancelar. No hace nada si la orden es para llevar
    // (no tiene mesa).
    private async Task LiberarMesaAsync(Orden orden)
    {
        if (orden.MesaId is not int mesaId) return;

        var mesa = await _uow.Mesas.ObtenerConSecundariasAsync(mesaId);
        if (mesa is null) return;

        mesa.Estado = EstadoMesa.Disponible;
        await _uow.Mesas.ActualizarAsync(mesa);

        foreach (var secundaria in mesa.MesasSecundarias)
        {
            // Se separan del grupo al liberarse — la próxima vez se unen de
            // nuevo si hace falta, en vez de quedar "pegadas" para siempre.
            secundaria.MesaPrincipalId = null;
            secundaria.Estado = EstadoMesa.Disponible;
            await _uow.Mesas.ActualizarAsync(secundaria);
        }
    }

    public async Task<ApiResponse> CancelarAsync(int ordenId, string motivo)
    {
        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(ordenId);
        if (orden is null)
            return ApiResponse.Fallido("Orden no encontrada");

        if (orden.Estado == EstadoOrden.Pagada)
            return ApiResponse.Fallido("No se puede cancelar una orden ya pagada");

        // El insumo de esta orden ya se descontó al enviarla a cocina (ver
        // CrearAsync/AgregarItemsAsync); al cancelarla se devuelve, porque
        // nunca se llegó a preparar/entregar.
        await DevolverRecetaAsync(orden);

        orden.Estado = EstadoOrden.Cancelada;
        orden.MotivoCancelacion = motivo;
        orden.FechaCierre = DateTime.UtcNow;

        var mesaIdOriginal = orden.MesaId;
        await LiberarMesaAsync(orden);
        await _uow.Ordenes.ActualizarAsync(orden);
        await _uow.GuardarCambiosAsync();

        if (mesaIdOriginal is int mesaIdLiberada)
            await _hub.Clients.All.SendAsync("MesaDisponible", mesaIdLiberada);

        return ApiResponse.Exitoso("Orden cancelada exitosamente");
    }

    // Saca un solo plato/producto de una orden ya enviada (el cliente cambió
    // de opinión, pidió otra cosa, etc.), sin cancelar toda la orden. Devuelve
    // el stock/insumo que se había descontado, igual que una cancelación
    // total, pero solo para esta línea.
    public async Task<ApiResponse<OrdenDto>> EliminarDetalleAsync(int detalleId)
    {
        var ordenesConDetalle = await _uow.Ordenes.BuscarAsync(o => o.Detalles.Any(d => d.OrdenDetalleId == detalleId));
        var ordenBase = ordenesConDetalle.FirstOrDefault();
        if (ordenBase is null)
            return ApiResponse<OrdenDto>.Fallido("Detalle no encontrado");

        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(ordenBase.OrdenId);
        var detalle = orden!.Detalles.FirstOrDefault(d => d.OrdenDetalleId == detalleId);
        if (detalle is null)
            return ApiResponse<OrdenDto>.Fallido("Detalle no encontrado");

        if (detalle.Estado == EstadoOrdenDetalle.Cancelado)
            return ApiResponse<OrdenDto>.Fallido("Este ítem ya fue eliminado");
        if (detalle.ComprobanteId is not null)
            return ApiResponse<OrdenDto>.Fallido("No se puede eliminar un ítem que ya fue cobrado");

        await DevolverStockDetalleAsync(detalle);

        orden.Total -= detalle.PrecioUnitario * detalle.Cantidad;
        detalle.Estado = EstadoOrdenDetalle.Cancelado;

        var seCierra = !orden.Detalles.Any(d =>
            d.Estado != EstadoOrdenDetalle.Cancelado && d.ComprobanteId is null);
        if (seCierra)
            await CerrarSinPendientesAsync(orden);

        await _uow.Ordenes.ActualizarAsync(orden);
        await _uow.GuardarCambiosAsync();

        var ordenDto = MapearDto(orden);
        await _hub.Clients.Group($"mesero-{orden.UsuarioId}").SendAsync("ItemActualizado", MapearDetalleDto(detalle));
        if (seCierra && orden.MesaId is int mesaIdLiberada)
            await _hub.Clients.All.SendAsync("MesaDisponible", mesaIdLiberada);

        return ApiResponse<OrdenDto>.Exitoso(ordenDto, "Ítem eliminado de la orden");
    }

    // Cierra una orden que se quedó sin nada por cobrar al anular su último ítem
    // pendiente: Pagada si algo se llegó a cobrar, Cancelada si se anuló todo.
    private async Task CerrarSinPendientesAsync(Orden orden)
    {
        if (orden.Detalles.Any(d => d.ComprobanteId is not null))
        {
            orden.Estado = EstadoOrden.Pagada;
        }
        else
        {
            orden.Estado = EstadoOrden.Cancelada;
            orden.MotivoCancelacion = "Se anularon todos los ítems";
        }
        orden.FechaCierre = DateTime.UtcNow;
        await LiberarMesaAsync(orden);
    }

    // El dispositivo que pide la pre-cuenta puede manejar su propia impresión (ej. tablet
    // con RawBT) — en ese caso manda este header para que el servidor no dispare también
    // la impresora física de caja vía el puente SignalR, y no salga duplicado. Mismo
    // criterio que ComprobanteService.DebeImprimirEnCaja().
    private bool DebeImprimirEnCaja() =>
        _accessor.HttpContext?.Request.Headers["X-Skip-Print-Caja"].ToString() != "1";

    public async Task<ApiResponse> ImprimirPreCuentaAsync(int ordenId)
    {
        var orden = await _uow.Ordenes.ObtenerConDetallesAsync(ordenId);
        if (orden is null)
            return ApiResponse.Fallido("Orden no encontrada");

        var ordenDto = MapearDto(orden);
        var pendientes = ordenDto.Detalles
            .Where(d => d.Estado != EstadoOrdenDetalle.Cancelado && d.ComprobanteId is null)
            .ToList();
        if (pendientes.Count == 0)
            return ApiResponse.Fallido("No hay platos pendientes de cobro en esta orden");

        if (DebeImprimirEnCaja())
        {
            var mesaLabel = ordenDto.MesaId is null ? "Para llevar" : $"Mesa {ordenDto.MesasLabel ?? ordenDto.NumeroMesa?.ToString()}";
            var items = pendientes.Select(d => new ItemReciboDto
            {
                Descripcion    = d.NombreItem,
                Cantidad       = d.Cantidad,
                PrecioUnitario = d.PrecioUnitario,
                Total          = d.Subtotal,
            });
            var total = pendientes.Sum(d => d.Subtotal);

            await _reciboPrinter.ImprimirPreCuentaAsync(mesaLabel, ordenDto.NombreMesero, items, total);
        }

        return ApiResponse.Exitoso("Pre-cuenta enviada a imprimir");
    }

    // Descuenta el stock de cada insumo de la receta de `itemMenu`, según la
    // cantidad vendida. No bloquea la orden si el stock queda negativo — eso
    // solo se refleja como alerta en Inventario, no debe frenar a un mesero
    // que ya está tomando un pedido.
    private async Task ConsumirRecetaAsync(ItemMenu itemMenu, int cantidadVendida)
    {
        foreach (var receta in itemMenu.Receta)
        {
            var cantidad = ConversionUnidades.RecetaAStockInsumo(receta.Cantidad, receta.Insumo.Unidad) * cantidadVendida;
            receta.Insumo.StockActual -= cantidad;
            await _uow.Insumos.ActualizarAsync(receta.Insumo);
        }
    }

    // Reverso de ConsumirRecetaAsync / del descuento de stock de tienda,
    // para cuando se cancela una orden que ya había descontado stock. Los
    // ítems ya anulados devolvieron su stock al anularse, y los ya cobrados
    // se vendieron: ninguno de los dos se devuelve acá.
    private async Task DevolverRecetaAsync(Orden orden)
    {
        foreach (var detalle in orden.Detalles.Where(d =>
                     d.Estado != EstadoOrdenDetalle.Cancelado && d.ComprobanteId is null))
            await DevolverStockDetalleAsync(detalle);
    }

    // Misma reversa que DevolverRecetaAsync pero para un solo detalle —
    // usada tanto al cancelar la orden completa como al sacar un ítem suelto.
    private async Task DevolverStockDetalleAsync(OrdenDetalle detalle)
    {
        if (detalle.ItemMenuId is int itemMenuId)
        {
            var itemMenu = await _uow.ItemsMenu.ObtenerConRecetaAsync(itemMenuId);
            if (itemMenu is null) return;

            foreach (var receta in itemMenu.Receta)
            {
                var cantidad = ConversionUnidades.RecetaAStockInsumo(receta.Cantidad, receta.Insumo.Unidad) * detalle.Cantidad;
                receta.Insumo.StockActual += cantidad;
                await _uow.Insumos.ActualizarAsync(receta.Insumo);
            }
        }
        else if (detalle.ProductoId is int productoId)
        {
            var producto = await _uow.Productos.ObtenerPorIdAsync(productoId);
            if (producto is null) return;

            producto.Stock += detalle.Cantidad;
            await _uow.Productos.ActualizarAsync(producto);
        }
    }

    private static OrdenDto MapearDto(Orden o) => new()
    {
        OrdenId = o.OrdenId,
        MesaId = o.MesaId,
        NumeroMesa = o.Mesa?.Numero,
        MesasLabel = o.Mesa is null
            ? null
            : string.Join("+", new[] { o.Mesa.Numero }.Concat(o.Mesa.MesasSecundarias.Select(s => s.Numero)).OrderBy(n => n)),
        UsuarioId = o.UsuarioId,
        NombreMesero = o.Usuario?.Empleado is not null ? $"{o.Usuario.Empleado.Nombres} {o.Usuario.Empleado.Apellidos}" : string.Empty,
        Estado = o.Estado,
        TipoEntrega = o.TipoEntrega,
        Total = o.Total,
        Observaciones = o.Observaciones,
        MotivoCancelacion = o.MotivoCancelacion,
        FechaApertura = o.FechaApertura,
        FechaCierre = o.FechaCierre,
        Detalles = o.Detalles.Select(MapearDetalleDto).ToList()
    };

    private static OrdenDetalleDto MapearDetalleDto(OrdenDetalle d) => new()
    {
        OrdenDetalleId = d.OrdenDetalleId,
        ItemMenuId = d.ItemMenuId,
        ProductoId = d.ProductoId,
        Origen = d.ItemMenuId.HasValue ? "cocina" : "tienda",
        NombreItem = d.ItemMenuId.HasValue ? (d.ItemMenu?.Nombre ?? string.Empty) : (d.Producto?.Nombre ?? string.Empty),
        Cantidad = d.Cantidad,
        PrecioUnitario = d.PrecioUnitario,
        Estado = d.Estado,
        Observaciones = d.Observaciones,
        ComprobanteId = d.ComprobanteId,
    };
}
