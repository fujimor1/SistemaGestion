using Termales.Entities.Enums;

namespace Termales.Entities.Models;

/// <summary>Reserva anticipada de una habitación (distinta de <see cref="Reserva"/>, que es de piscinas/baños).
/// Se puede editar mientras esté Reservada; el día de llegada se hace check-in.</summary>
public class ReservaHabitacion
{
    public int ReservaHabitacionId { get; set; }
    /// <summary>Correlativo del ticket (RHB-0001...).</summary>
    public int Numero { get; set; }
    public int HabitacionId { get; set; }
    /// <summary>DNI (o documento) de quien reservó.</summary>
    public string Dni { get; set; } = string.Empty;

    public DateOnly FechaIngreso { get; set; }
    /// <summary>Opcional: la pone el encargado.</summary>
    public TimeOnly? HoraIngreso { get; set; }
    public DateOnly FechaSalida { get; set; }
    public TimeOnly? HoraSalida { get; set; }

    public decimal TarifaNoche { get; set; }
    /// <summary>Cuánto sale la estadía: lo pone el encargado (por defecto noches × tarifa).</summary>
    public decimal Total { get; set; }
    /// <summary>Adelanto informativo (no entra a caja).</summary>
    public decimal Adelanto { get; set; }

    public EstadoReservaHabitacion Estado { get; set; } = EstadoReservaHabitacion.Reservada;
    public string? Observaciones { get; set; }
    public string? RegistradoPor { get; set; }
    public DateTime FechaCreacion { get; set; } = DateTime.UtcNow;

    public Habitacion Habitacion { get; set; } = null!;
}
