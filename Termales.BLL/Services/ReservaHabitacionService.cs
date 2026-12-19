using System.Globalization;
using Termales.BLL.Interfaces;
using Termales.Common.DTOs;
using Termales.Common.Wrappers;
using Termales.DAL.UnitOfWork;
using Termales.Entities.Enums;
using Termales.Entities.Models;

namespace Termales.BLL.Services;

public class ReservaHabitacionService : IReservaHabitacionService
{
    private readonly IUnitOfWork _uow;
    private readonly IReciboPrinterService _printer;

    public ReservaHabitacionService(IUnitOfWork uow, IReciboPrinterService printer)
    {
        _uow = uow;
        _printer = printer;
    }

    public async Task<ApiResponse<IEnumerable<ReservaHabitacionDto>>> ListarAsync(
        DateOnly? desde, DateOnly? hasta, int? estado, int? habitacionId)
    {
        var lista = await _uow.ReservasHabitacion.ListarAsync(
            desde, hasta, estado is null ? null : (EstadoReservaHabitacion)estado.Value, habitacionId);
        return ApiResponse<IEnumerable<ReservaHabitacionDto>>.Exitoso(lista.Select(MapDto).ToList());
    }

    public async Task<ApiResponse<ReservaHabitacionDto>> ObtenerPorIdAsync(int id)
    {
        var r = await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(id);
        return r is null
            ? ApiResponse<ReservaHabitacionDto>.Fallido("Reserva no encontrada")
            : ApiResponse<ReservaHabitacionDto>.Exitoso(MapDto(r));
    }

    public async Task<ApiResponse<ReservaHabitacionDto>> CrearAsync(GuardarReservaHabitacionDto dto, string? usuario)
    {
        var reserva = new ReservaHabitacion
        {
            Numero = await _uow.ReservasHabitacion.SiguienteNumeroAsync(),
            Estado = EstadoReservaHabitacion.Reservada,
            RegistradoPor = usuario,
        };
        var error = await AplicarAsync(reserva, dto);
        if (error is not null) return ApiResponse<ReservaHabitacionDto>.Fallido(error);

        await _uow.ReservasHabitacion.AgregarAsync(reserva);
        await _uow.GuardarCambiosAsync();

        var completa = (await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(reserva.ReservaHabitacionId))!;
        return ApiResponse<ReservaHabitacionDto>.Exitoso(MapDto(completa), "Reserva creada");
    }

    public async Task<ApiResponse<ReservaHabitacionDto>> EditarAsync(int id, GuardarReservaHabitacionDto dto)
    {
        var reserva = await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(id);
        if (reserva is null) return ApiResponse<ReservaHabitacionDto>.Fallido("Reserva no encontrada");
        if (reserva.Estado != EstadoReservaHabitacion.Reservada)
            return ApiResponse<ReservaHabitacionDto>.Fallido("Solo se puede editar una reserva en estado Reservada");

        var error = await AplicarAsync(reserva, dto);
        if (error is not null) return ApiResponse<ReservaHabitacionDto>.Fallido(error);

        await _uow.ReservasHabitacion.ActualizarAsync(reserva);
        await _uow.GuardarCambiosAsync();

        var completa = (await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(id))!;
        return ApiResponse<ReservaHabitacionDto>.Exitoso(MapDto(completa), "Reserva actualizada");
    }

    public async Task<ApiResponse> ImprimirAsync(int id)
    {
        var r = await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(id);
        if (r is null) return ApiResponse.Fallido("Reserva no encontrada");
        await _printer.ImprimirReservaHabitacionAsync(MapDto(r));
        return ApiResponse.Exitoso("Ticket enviado a la impresora");
    }

    public async Task<ApiResponse<ReservaHabitacionDto>> CheckInAsync(int id)
    {
        var r = await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(id);
        if (r is null) return ApiResponse<ReservaHabitacionDto>.Fallido("Reserva no encontrada");
        if (r.Estado != EstadoReservaHabitacion.Reservada)
            return ApiResponse<ReservaHabitacionDto>.Fallido("Solo se puede hacer check-in de una reserva en estado Reservada");

        var h = r.Habitacion;
        if (h.Ocupado)
            return ApiResponse<ReservaHabitacionDto>.Fallido($"{h.Nombre} sigue ocupada; libérala antes de hacer el check-in");
        if (h.EstadoLimpieza == EstadoLimpieza.PorLimpiar)
            return ApiResponse<ReservaHabitacionDto>.Fallido($"{h.Nombre} está por limpiar; márcala como limpia antes del check-in");

        r.Estado = EstadoReservaHabitacion.EnCurso;
        h.Ocupado = true;
        h.FechaCheckIn = DateTime.UtcNow;
        h.FechaCheckOut = null;
        await _uow.Habitaciones.ActualizarAsync(h);
        await _uow.ReservasHabitacion.ActualizarAsync(r);
        await _uow.GuardarCambiosAsync();
        return ApiResponse<ReservaHabitacionDto>.Exitoso(MapDto(r), "Check-in realizado");
    }

    public async Task<ApiResponse<ReservaHabitacionDto>> CheckOutAsync(int id)
    {
        var r = await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(id);
        if (r is null) return ApiResponse<ReservaHabitacionDto>.Fallido("Reserva no encontrada");
        if (r.Estado != EstadoReservaHabitacion.EnCurso)
            return ApiResponse<ReservaHabitacionDto>.Fallido("Solo se puede hacer check-out de una reserva En curso");

        r.Estado = EstadoReservaHabitacion.Finalizada;
        var h = r.Habitacion;
        h.Ocupado = false;
        h.FechaCheckOut = DateTime.UtcNow;
        h.EstadoLimpieza = EstadoLimpieza.PorLimpiar;
        await _uow.Habitaciones.ActualizarAsync(h);
        await _uow.ReservasHabitacion.ActualizarAsync(r);
        await _uow.GuardarCambiosAsync();
        return ApiResponse<ReservaHabitacionDto>.Exitoso(MapDto(r), "Check-out realizado");
    }

    public async Task<ApiResponse<ReservaHabitacionDto>> CancelarAsync(int id)
    {
        var r = await _uow.ReservasHabitacion.ObtenerConHabitacionAsync(id);
        if (r is null) return ApiResponse<ReservaHabitacionDto>.Fallido("Reserva no encontrada");
        if (r.Estado != EstadoReservaHabitacion.Reservada)
            return ApiResponse<ReservaHabitacionDto>.Fallido("Solo se puede cancelar una reserva en estado Reservada");

        r.Estado = EstadoReservaHabitacion.Cancelada;
        await _uow.ReservasHabitacion.ActualizarAsync(r);
        await _uow.GuardarCambiosAsync();
        return ApiResponse<ReservaHabitacionDto>.Exitoso(MapDto(r), "Reserva cancelada");
    }

    // ── Validación + volcado del DTO a la entidad (crear y editar). Devuelve el error o null. ──
    private async Task<string?> AplicarAsync(ReservaHabitacion r, GuardarReservaHabitacionDto dto)
    {
        var habitacion = await _uow.Habitaciones.ObtenerPorIdAsync(dto.HabitacionId);
        if (habitacion is null || !habitacion.Activo) return "Habitación no encontrada";

        if (dto.FechaSalida <= dto.FechaIngreso)
            return "La fecha de salida debe ser posterior a la de ingreso";

        if (!TryHora(dto.HoraIngreso, out var horaIngreso)) return "Hora de ingreso inválida (usa HH:mm)";
        if (!TryHora(dto.HoraSalida, out var horaSalida)) return "Hora de salida inválida (usa HH:mm)";

        var dni = dto.Dni.Trim();
        if (dni.Length < 8 || !dni.All(char.IsLetterOrDigit))
            return "El DNI debe tener al menos 8 caracteres, solo letras o números";

        var cruce = await _uow.ReservasHabitacion.BuscarCruceAsync(
            dto.HabitacionId, dto.FechaIngreso, dto.FechaSalida,
            r.ReservaHabitacionId == 0 ? null : r.ReservaHabitacionId);
        if (cruce is not null)
            return $"{habitacion.Nombre} ya tiene la reserva {Formatear(cruce.Numero)} del " +
                   $"{cruce.FechaIngreso:dd/MM/yyyy} al {cruce.FechaSalida:dd/MM/yyyy}";

        var noches = dto.FechaSalida.DayNumber - dto.FechaIngreso.DayNumber;
        var tarifa = dto.TarifaNoche ?? habitacion.Precio;
        var total = dto.Total ?? tarifa * noches;
        if (dto.Adelanto > total) return "El adelanto no puede ser mayor al total";

        r.HabitacionId = dto.HabitacionId;
        r.Habitacion = habitacion;
        r.Dni = dni;
        r.FechaIngreso = dto.FechaIngreso;
        r.HoraIngreso = horaIngreso;
        r.FechaSalida = dto.FechaSalida;
        r.HoraSalida = horaSalida;
        r.TarifaNoche = tarifa;
        r.Total = total;
        r.Adelanto = dto.Adelanto;
        r.Observaciones = string.IsNullOrWhiteSpace(dto.Observaciones) ? null : dto.Observaciones.Trim();
        return null;
    }

    private static bool TryHora(string? texto, out TimeOnly? hora)
    {
        hora = null;
        if (string.IsNullOrWhiteSpace(texto)) return true;
        if (TimeOnly.TryParseExact(texto.Trim(), new[] { "HH:mm", "HH:mm:ss" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var h))
        {
            hora = h;
            return true;
        }
        return false;
    }

    private static string Formatear(int numero) => $"RHB-{numero:D4}";

    private static string Descripcion(EstadoReservaHabitacion e) => e switch
    {
        EstadoReservaHabitacion.Reservada => "Reservada",
        EstadoReservaHabitacion.EnCurso => "En curso",
        EstadoReservaHabitacion.Finalizada => "Finalizada",
        EstadoReservaHabitacion.Cancelada => "Cancelada",
        _ => e.ToString(),
    };

    private static ReservaHabitacionDto MapDto(ReservaHabitacion r) => new()
    {
        ReservaHabitacionId = r.ReservaHabitacionId,
        Numero = r.Numero,
        NumeroFormateado = Formatear(r.Numero),
        HabitacionId = r.HabitacionId,
        HabitacionNombre = r.Habitacion?.Nombre ?? string.Empty,
        Dni = r.Dni,
        FechaIngreso = r.FechaIngreso,
        HoraIngreso = r.HoraIngreso?.ToString("HH:mm", CultureInfo.InvariantCulture),
        FechaSalida = r.FechaSalida,
        HoraSalida = r.HoraSalida?.ToString("HH:mm", CultureInfo.InvariantCulture),
        Noches = r.FechaSalida.DayNumber - r.FechaIngreso.DayNumber,
        TarifaNoche = r.TarifaNoche,
        Total = r.Total,
        Adelanto = r.Adelanto,
        Pendiente = r.Total - r.Adelanto,
        Estado = (int)r.Estado,
        EstadoDescripcion = Descripcion(r.Estado),
        Observaciones = r.Observaciones,
        RegistradoPor = r.RegistradoPor,
        FechaCreacion = r.FechaCreacion,
    };
}
