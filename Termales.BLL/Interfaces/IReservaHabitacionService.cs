using Termales.Common.DTOs;
using Termales.Common.Wrappers;

namespace Termales.BLL.Interfaces;

public interface IReservaHabitacionService
{
    Task<ApiResponse<IEnumerable<ReservaHabitacionDto>>> ListarAsync(DateOnly? desde, DateOnly? hasta, int? estado, int? habitacionId);
    Task<ApiResponse<ReservaHabitacionDto>> ObtenerPorIdAsync(int id);
    /// <summary>Crea la reserva (no imprime: el ticket se muestra en pantalla y se imprime aparte).</summary>
    Task<ApiResponse<ReservaHabitacionDto>> CrearAsync(GuardarReservaHabitacionDto dto, string? usuario);
    /// <summary>Solo mientras esté Reservada.</summary>
    Task<ApiResponse<ReservaHabitacionDto>> EditarAsync(int id, GuardarReservaHabitacionDto dto);
    Task<ApiResponse> ImprimirAsync(int id);
    /// <summary>Reservada → En curso; marca la habitación como ocupada.</summary>
    Task<ApiResponse<ReservaHabitacionDto>> CheckInAsync(int id);
    /// <summary>En curso → Finalizada; libera la habitación (queda por limpiar).</summary>
    Task<ApiResponse<ReservaHabitacionDto>> CheckOutAsync(int id);
    /// <summary>Solo mientras esté Reservada.</summary>
    Task<ApiResponse<ReservaHabitacionDto>> CancelarAsync(int id);
}
