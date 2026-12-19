using Termales.Entities.Enums;
using Termales.Entities.Models;

namespace Termales.DAL.Interfaces;

public interface IReservaHabitacionRepository : IGenericRepository<ReservaHabitacion>
{
    Task<ReservaHabitacion?> ObtenerConHabitacionAsync(int id);
    Task<IEnumerable<ReservaHabitacion>> ListarAsync(
        DateOnly? desde, DateOnly? hasta, EstadoReservaHabitacion? estado, int? habitacionId);
    /// <summary>Siguiente número de ticket (máximo + 1; arranca en 1).</summary>
    Task<int> SiguienteNumeroAsync();
    /// <summary>¿Hay otra reserva activa (Reservada/EnCurso) de la habitación que se cruce con
    /// [ingreso, salida)? Salir el mismo día que otro ingresa NO es cruce.</summary>
    Task<ReservaHabitacion?> BuscarCruceAsync(int habitacionId, DateOnly ingreso, DateOnly salida, int? excluirId);
    Task<ReservaHabitacion?> ObtenerEnCursoPorHabitacionAsync(int habitacionId);
}
