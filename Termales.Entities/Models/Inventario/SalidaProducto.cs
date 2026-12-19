using Termales.Entities.Models.Tienda;

namespace Termales.Entities.Models.Inventario;

public class SalidaProducto
{
    public int SalidaProductoId { get; set; }
    public int ProductoId { get; set; }
    public int Cantidad { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
    public string? Motivo { get; set; }
    public string? Observacion { get; set; }
    /// <summary>Número correlativo del ticket de salida (SIP-0001...). Las líneas de un mismo
    /// lote comparten número. Null en salidas anteriores al ticket o generadas por otros flujos
    /// (ej. consumo de empresa).</summary>
    public int? TicketNumero { get; set; }
    /// <summary>Usuario logueado que registró la salida.</summary>
    public string? RegistradoPor { get; set; }
    public Producto Producto { get; set; } = null!;
}
