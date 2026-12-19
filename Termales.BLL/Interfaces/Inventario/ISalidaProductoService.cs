using Termales.Common.DTOs.Inventario;

namespace Termales.BLL.Interfaces.Inventario;

public interface ISalidaProductoService
{
    Task<IEnumerable<SalidaProductoDto>> ObtenerPorProductoAsync(int productoId);
    Task<SalidaProductoDto> RegistrarAsync(RegistrarSalidaProductoDto dto, string? registradoPor = null);
    Task<IEnumerable<SalidaProductoDto>> RegistrarLoteAsync(RegistrarSalidaProductoLoteDto dto, string? registradoPor = null);
    Task<IEnumerable<SalidaProductoDto>> ObtenerPorTicketAsync(int ticketNumero);
    /// <summary>Número que tendrá el próximo ticket (para mostrarlo en el borrador antes de registrar).</summary>
    Task<int> SiguienteTicketAsync();
    Task<IEnumerable<SalidaProductoDto>> ObtenerHistorialAsync(DateTime? desde, DateTime? hasta, int? productoId, string? motivo);
}
