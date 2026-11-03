using Termales.Common.DTOs.Caja;

namespace Termales.BLL.Interfaces;

public interface ICajaService
{
    // Apertura
    Task<AperturaCajaDto?> ObtenerAperturaHoyAsync();
    Task<AperturaCajaDto> AbrirCajaAsync(AbrirCajaDto dto, string registradoPor);

    /// <summary>True si hay una apertura de caja para hoy y todavía no se
    /// registró su cierre — requisito para compras, ventas y egresos.</summary>
    Task<bool> HayCajaAbiertaAsync();

    // Egresos
    Task<IEnumerable<EgresoCajaChicaDto>> ObtenerEgresosHoyAsync();
    Task<IEnumerable<EgresoCajaChicaDto>> ObtenerEgresosPorFechaAsync(DateTime fecha);
    Task<EgresoCajaChicaDto> RegistrarEgresoAsync(RegistrarEgresoDto dto, string registradoPor, int? compraId = null);
    Task<bool> EliminarEgresoAsync(int id);

    // Cierre
    Task<DatosCierreDto> ObtenerDatosCierreAsync();
    Task<CierreCajaDto> CerrarCajaAsync(CerrarCajaDto dto);

    // Corrección de un cierre ya guardado (sobrante/faltante olvidado)
    /// <summary>El cierre de esa fecha con lo necesario para corregirlo, o null si ese día no se cerró la caja.</summary>
    Task<CierreParaCorregirDto?> ObtenerCierrePorFechaAsync(DateTime fecha);
    /// <summary>Deja el cierre con el sobrante/faltante indicado por método y registra la corrección.
    /// Lanza InvalidOperationException con el motivo si no se puede aplicar.</summary>
    Task<CierreParaCorregirDto> AjustarCierreAsync(int cierreCajaId, AjustarCierreDto dto, string usuario);
}
