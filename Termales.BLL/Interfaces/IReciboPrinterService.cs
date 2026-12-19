using Termales.Common.DTOs;
using Termales.Common.DTOs.Comprobante;
using Termales.Entities.Enums;

namespace Termales.BLL.Interfaces;

public interface IReciboPrinterService
{
    /// <summary>
    /// Imprime el ticket de venta en la impresora de caja (y abre el cajón de
    /// dinero). Nunca lanza: si la impresora está apagada, desconectada o
    /// deshabilitada por configuración, solo registra el error — el
    /// comprobante ya se emitió y no debe fallar por esto.
    /// </summary>
    Task ImprimirAsync(
        ComprobanteResultadoDto resultado, IEnumerable<ItemReciboDto> items, string clienteLabel,
        MetodoPago metodoPago, decimal? montoEfectivoMixto);

    /// <summary>
    /// Imprime un ticket simple de referencia (sin abrir el cajón), usado
    /// como comprobante extra de acceso cuando una venta cubre más de un
    /// área/servicio (ej. combo de baños) y conviene un ticket aparte para
    /// controlar el ingreso a cada una. Nunca lanza, igual que ImprimirAsync.
    /// </summary>
    Task ImprimirTicketControlAsync(string titulo, string detalle);

    /// <summary>
    /// Imprime la pre-cuenta de una orden de comedor (sin abrir el cajón — no
    /// es un cobro, solo referencia de lo pendiente). Nunca lanza, igual que
    /// ImprimirAsync.
    /// </summary>
    Task ImprimirPreCuentaAsync(string mesaLabel, string? mesero, IEnumerable<ItemReciboDto> items, decimal total);

    /// <summary>
    /// Imprime el ticket de una reserva de habitación (sin abrir el cajón — el adelanto
    /// es informativo). Nunca lanza, igual que ImprimirAsync.
    /// </summary>
    Task ImprimirReservaHabitacionAsync(ReservaHabitacionDto reserva);

    /// <summary>
    /// Imprime el ticket de salida de inventario de tienda (sin abrir el cajón —
    /// no es un cobro). Nunca lanza, igual que ImprimirAsync.
    /// </summary>
    Task ImprimirSalidaInventarioAsync(
        int ticketNumero, DateTime fechaUtc, string? motivo, string? responsable, string? observacion,
        IEnumerable<(decimal Cantidad, string Descripcion)> items);
}
