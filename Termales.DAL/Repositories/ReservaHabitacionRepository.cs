using Microsoft.EntityFrameworkCore;
using Termales.DAL.Context;
using Termales.DAL.Interfaces;
using Termales.Entities.Enums;
using Termales.Entities.Models;

namespace Termales.DAL.Repositories;

public class ReservaHabitacionRepository : GenericRepository<ReservaHabitacion>, IReservaHabitacionRepository
{
    public ReservaHabitacionRepository(TermalesDbContext context) : base(context) { }

    public async Task<ReservaHabitacion?> ObtenerConHabitacionAsync(int id) =>
        await _dbSet.Include(r => r.Habitacion).FirstOrDefaultAsync(r => r.ReservaHabitacionId == id);

    public async Task<IEnumerable<ReservaHabitacion>> ListarAsync(
        DateOnly? desde, DateOnly? hasta, EstadoReservaHabitacion? estado, int? habitacionId) =>
        await _dbSet.Include(r => r.Habitacion)
            .Where(r =>
                (desde == null || r.FechaSalida >= desde) &&
                (hasta == null || r.FechaIngreso <= hasta) &&
                (estado == null || r.Estado == estado) &&
                (habitacionId == null || r.HabitacionId == habitacionId))
            .OrderBy(r => r.FechaIngreso).ThenBy(r => r.Numero)
            .ToListAsync();

    public async Task<int> SiguienteNumeroAsync() =>
        (await _dbSet.MaxAsync(r => (int?)r.Numero) ?? 0) + 1;

    public async Task<ReservaHabitacion?> BuscarCruceAsync(int habitacionId, DateOnly ingreso, DateOnly salida, int? excluirId) =>
        await _dbSet.Include(r => r.Habitacion).FirstOrDefaultAsync(r =>
            r.HabitacionId == habitacionId &&
            (r.Estado == EstadoReservaHabitacion.Reservada || r.Estado == EstadoReservaHabitacion.EnCurso) &&
            (excluirId == null || r.ReservaHabitacionId != excluirId) &&
            r.FechaIngreso < salida && ingreso < r.FechaSalida);

    public async Task<ReservaHabitacion?> ObtenerEnCursoPorHabitacionAsync(int habitacionId) =>
        await _dbSet.FirstOrDefaultAsync(r =>
            r.HabitacionId == habitacionId && r.Estado == EstadoReservaHabitacion.EnCurso);
}
