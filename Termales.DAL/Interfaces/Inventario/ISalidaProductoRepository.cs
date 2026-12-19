using Termales.DAL.Interfaces;
using Termales.Entities.Models.Inventario;

namespace Termales.DAL.Interfaces.Inventario;

public interface ISalidaProductoRepository : IGenericRepository<SalidaProducto>
{
    Task<IEnumerable<SalidaProducto>> ObtenerPorProductoAsync(int productoId);
    /// <summary>Mayor número de ticket usado hasta ahora (0 si no hay).</summary>
    Task<int> UltimoTicketAsync();
    Task<IEnumerable<SalidaProducto>> ObtenerPorTicketAsync(int ticketNumero);
    Task<IEnumerable<SalidaProducto>> ObtenerHistorialAsync(DateTime? desde, DateTime? hasta, int? productoId, string? motivo);
}
