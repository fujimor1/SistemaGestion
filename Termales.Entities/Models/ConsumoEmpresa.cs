using Termales.Entities.Models.Inventario;

namespace Termales.Entities.Models;

/// <summary>Una línea de consumo de una empresa con convenio (por ejemplo Inaya, que tiene contrato
/// directo con la comunidad): lo que consumió en tienda, comida, hospedaje o baños termales un día.
/// NO es una venta: no pasa por caja ni genera comprobante. Acumula el consumo para el reporte mensual.
/// Los productos de tienda SÍ descuentan stock, con una salida del kardex (motivo "Consumo empresa").
/// El precio queda guardado en la línea (el normal del sistema ese día), así un cambio de precios
/// posterior no altera consumos ya registrados.</summary>
public class ConsumoEmpresa
{
    public int ConsumoEmpresaId { get; set; }

    /// <summary>La empresa: un Cliente con TipoDocumento = "RUC".</summary>
    public int ClienteId { get; set; }
    public Cliente Cliente { get; set; } = null!;

    /// <summary>Día del consumo (no la hora en que se anotó).</summary>
    public DateOnly Fecha { get; set; }

    /// <summary>tienda | comida | hospedaje | banios</summary>
    public string Area { get; set; } = string.Empty;

    /// <summary>De qué catálogo salió: producto | item_menu | habitacion | tipo_servicio | paquete_banio</summary>
    public string ReferenciaTipo { get; set; } = string.Empty;
    public int ReferenciaId { get; set; }

    /// <summary>Nombre al momento del registro (copia: el catálogo puede cambiar después).</summary>
    public string Descripcion { get; set; } = string.Empty;
    /// <summary>Unidades; en hospedaje son noches y en baños por persona son personas.</summary>
    public int Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal Total { get; set; }

    /// <summary>La salida del kardex que descontó el stock (solo productos de tienda). Null en comida,
    /// hospedaje y baños, que no manejan stock de productos. Sirve para devolver el stock al anular.</summary>
    public int? SalidaProductoId { get; set; }
    public SalidaProducto? SalidaProducto { get; set; }

    public string RegistradoPor { get; set; } = string.Empty;
    public DateTime FechaRegistro { get; set; } = DateTime.UtcNow;

    // Una línea mal anotada no se borra: se anula con motivo y deja de sumar.
    public bool Anulado { get; set; }
    public string? MotivoAnulacion { get; set; }
    public string? AnuladoPor { get; set; }
    public DateTime? FechaAnulacion { get; set; }
}
