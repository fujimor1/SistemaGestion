using Termales.Common.DTOs.Inventario;

namespace Termales.BLL.Interfaces.Inventario;

public interface ISalidaInsumoService
{
    Task<IEnumerable<SalidaInsumoDto>> ObtenerPorInsumoAsync(int insumoId);
    Task<IEnumerable<SalidaInsumoDto>> ObtenerPorFechaAsync(DateTime fecha);
    Task<IEnumerable<SalidaInsumoDto>> ObtenerHistorialAsync(DateTime desde, DateTime hasta, int? insumoId, string? motivo);
    /// <summary>Si no se pasa <paramref name="ticketNumero"/>, la salida abre su propio ticket; para varias líneas en un mismo ticket, pásalo.</summary>
    Task<SalidaInsumoDto> RegistrarAsync(RegistrarSalidaInsumoDto dto, string? registradoPor = null, int? ticketNumero = null);
    Task<int> SiguienteTicketAsync();
    Task<IEnumerable<SalidaInsumoDto>> RegistrarLoteAsync(RegistrarSalidaLoteDto dto, string registradoPor);
}
