using Termales.Common.DTOs.Convenio;
using Termales.Common.Wrappers;

namespace Termales.BLL.Interfaces;

/// <summary>Consumo de empresas con convenio (tienda, comida, hospedaje y baños): se anota por día
/// y se resume en un reporte mensual. No es una venta: no toca caja, comprobantes ni inventario.</summary>
public interface IConsumoEmpresaService
{
    /// <summary>Clientes con RUC activos.</summary>
    Task<List<EmpresaConvenioDto>> ObtenerEmpresasAsync();

    /// <summary>Todo lo que se puede anotar (solo activos), con su precio normal del sistema.</summary>
    Task<List<CatalogoConsumoItemDto>> ObtenerCatalogoAsync();

    Task<ApiResponse<ConsumoDiaDto>> ObtenerDiaAsync(int clienteId, string fecha);

    /// <summary>Anota líneas de consumo de un día. El precio lo pone el servidor desde el catálogo.</summary>
    Task<ApiResponse<ConsumoDiaDto>> RegistrarAsync(RegistrarConsumoDto dto, string usuario);

    /// <summary>Anula una línea (con motivo); deja de sumar pero queda registrada. Devuelve el día actualizado.</summary>
    Task<ApiResponse<ConsumoDiaDto>> AnularAsync(int consumoEmpresaId, AnularConsumoDto dto, string usuario);

    Task<ApiResponse<ReporteConsumoEmpresaDto>> ObtenerReporteAsync(int clienteId, string mes);
}
