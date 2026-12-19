namespace Termales.Entities.Models.Inventario;

public class SalidaInsumo
{
    public int SalidaInsumoId { get; set; }
    public int InsumoId { get; set; }
    public decimal Cantidad { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
    public string? Motivo { get; set; }
    public string? Observacion { get; set; }
    public string? RegistradoPor { get; set; }
    /// <summary>Correlativo del ticket de salida (SIP-0001...), compartido con las salidas de tienda. Las líneas de un lote comparten número.</summary>
    public int? TicketNumero { get; set; }
    public Insumo Insumo { get; set; } = null!;
}
