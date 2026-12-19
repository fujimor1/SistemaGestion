using System.ComponentModel.DataAnnotations;

namespace Termales.Common.DTOs;

public class ReservaHabitacionDto
{
    public int ReservaHabitacionId { get; set; }
    public int Numero { get; set; }
    /// <summary>RHB-0001</summary>
    public string NumeroFormateado { get; set; } = string.Empty;
    public int HabitacionId { get; set; }
    public string HabitacionNombre { get; set; } = string.Empty;
    public string Dni { get; set; } = string.Empty;
    public DateOnly FechaIngreso { get; set; }
    /// <summary>"HH:mm" o null si el encargado no puso hora.</summary>
    public string? HoraIngreso { get; set; }
    public DateOnly FechaSalida { get; set; }
    public string? HoraSalida { get; set; }
    public int Noches { get; set; }
    public decimal TarifaNoche { get; set; }
    public decimal Total { get; set; }
    public decimal Adelanto { get; set; }
    public decimal Pendiente { get; set; }
    /// <summary>1 Reservada, 2 EnCurso, 3 Finalizada, 4 Cancelada</summary>
    public int Estado { get; set; }
    public string EstadoDescripcion { get; set; } = string.Empty;
    public string? Observaciones { get; set; }
    public string? RegistradoPor { get; set; }
    public DateTime FechaCreacion { get; set; }
}

/// <summary>Sirve para crear y para editar (mientras la reserva esté en estado Reservada).</summary>
public class GuardarReservaHabitacionDto
{
    [Range(1, int.MaxValue, ErrorMessage = "Elige una habitación")]
    public int HabitacionId { get; set; }

    [Required(ErrorMessage = "El DNI es obligatorio")]
    [StringLength(15, MinimumLength = 8, ErrorMessage = "El DNI debe tener entre 8 y 15 caracteres")]
    public string Dni { get; set; } = string.Empty;

    public DateOnly FechaIngreso { get; set; }
    /// <summary>"HH:mm", opcional.</summary>
    public string? HoraIngreso { get; set; }
    public DateOnly FechaSalida { get; set; }
    public string? HoraSalida { get; set; }

    /// <summary>Si no se manda, se usa el precio de la habitación.</summary>
    [Range(0, 1_000_000)]
    public decimal? TarifaNoche { get; set; }
    /// <summary>Cuánto sale la estadía. Si no se manda, noches × tarifa.</summary>
    [Range(0, 1_000_000)]
    public decimal? Total { get; set; }
    [Range(0, 1_000_000)]
    public decimal Adelanto { get; set; }

    [StringLength(500)]
    public string? Observaciones { get; set; }
}
