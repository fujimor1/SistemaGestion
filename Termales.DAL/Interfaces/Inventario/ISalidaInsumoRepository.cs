using Termales.DAL.Interfaces;
using Termales.Entities.Models.Inventario;

namespace Termales.DAL.Interfaces.Inventario;

public interface ISalidaInsumoRepository : IGenericRepository<SalidaInsumo>
{
    /// <summary>Mayor número de ticket usado hasta ahora (0 si no hay).</summary>
    Task<int> UltimoTicketAsync();
    Task<IEnumerable<SalidaInsumo>> ObtenerPorInsumoAsync(int insumoId);
    Task<IEnumerable<SalidaInsumo>> ObtenerPorFechaAsync(DateTime fecha);
    Task<IEnumerable<SalidaInsumo>> ObtenerHistorialAsync(DateTime desde, DateTime hasta, int? insumoId, string? motivo);
}
