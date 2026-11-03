namespace Termales.Common.DTOs.Convenio;

/// <summary>Una empresa con convenio: un cliente con RUC.</summary>
public class EmpresaConvenioDto
{
    public int    ClienteId { get; set; }
    public string Ruc       { get; set; } = string.Empty;
    public string Nombre    { get; set; } = string.Empty;
}

/// <summary>Algo que se puede anotar como consumo, con su precio normal del sistema.</summary>
public class CatalogoConsumoItemDto
{
    /// <summary>tienda | comida | hospedaje | banios</summary>
    public string Area           { get; set; } = string.Empty;
    /// <summary>producto | item_menu | habitacion | tipo_servicio | paquete_banio</summary>
    public string ReferenciaTipo { get; set; } = string.Empty;
    public int    ReferenciaId   { get; set; }
    public string Nombre         { get; set; } = string.Empty;
    public decimal Precio        { get; set; }
    /// <summary>Qué cuenta la cantidad: unidad, noche, persona o paquete.</summary>
    public string Unidad         { get; set; } = string.Empty;
}

public class LineaConsumoRequestDto
{
    public string ReferenciaTipo { get; set; } = string.Empty;
    public int    ReferenciaId   { get; set; }
    public int    Cantidad       { get; set; }
}

/// <summary>Anotar lo que consumió una empresa un día. El precio NO viaja: lo pone el servidor
/// desde el catálogo.</summary>
public class RegistrarConsumoDto
{
    public int ClienteId { get; set; }
    /// <summary>yyyy-MM-dd. No puede ser futura.</summary>
    public string Fecha  { get; set; } = string.Empty;
    public List<LineaConsumoRequestDto> Lineas { get; set; } = [];
}

public class AnularConsumoDto
{
    public string Motivo { get; set; } = string.Empty;
}

public class ConsumoEmpresaDto
{
    public int      ConsumoEmpresaId { get; set; }
    public string   Fecha            { get; set; } = string.Empty;
    public string   Area             { get; set; } = string.Empty;
    public string   Descripcion      { get; set; } = string.Empty;
    public int      Cantidad         { get; set; }
    public decimal  PrecioUnitario   { get; set; }
    public decimal  Total            { get; set; }
    public string   RegistradoPor    { get; set; } = string.Empty;
    public DateTime FechaRegistro    { get; set; }
    public bool     Anulado          { get; set; }
    public string?  MotivoAnulacion  { get; set; }
    public string?  AnuladoPor       { get; set; }
    /// <summary>True si esta línea descontó stock de la tienda (salida del kardex).</summary>
    public bool     DescuentaStock   { get; set; }
}

/// <summary>Total por área; las líneas anuladas no cuentan.</summary>
public class TotalesAreaDto
{
    public decimal Tienda     { get; set; }
    public decimal Comida     { get; set; }
    public decimal Hospedaje  { get; set; }
    public decimal Banios     { get; set; }
    public decimal Total      { get; set; }
}

/// <summary>Lo anotado para una empresa en un día.</summary>
public class ConsumoDiaDto
{
    public int    ClienteId { get; set; }
    public string Fecha     { get; set; } = string.Empty;
    public TotalesAreaDto Totales { get; set; } = new();
    /// <summary>Todas las líneas del día, también las anuladas (marcadas), por área en orden fijo
    /// (Tienda, Comida, Hospedaje, Baños) y, dentro de cada área, en el orden en que se anotaron.</summary>
    public List<ConsumoEmpresaDto> Lineas { get; set; } = [];
    /// <summary>Avisos de la última operación, por ejemplo productos cuyo stock quedó en negativo
    /// (el consumo se registra igual: es lo que de verdad se consumió).</summary>
    public List<string> Advertencias { get; set; } = [];
}

public class ReporteDiaConsumoDto
{
    public string Fecha { get; set; } = string.Empty;
    public TotalesAreaDto Totales { get; set; } = new();
}

/// <summary>Consumo mensual de una empresa, listo para mostrar o descargar.</summary>
public class ReporteConsumoEmpresaDto
{
    public EmpresaConvenioDto Empresa { get; set; } = new();
    /// <summary>yyyy-MM</summary>
    public string Mes { get; set; } = string.Empty;
    public TotalesAreaDto Totales { get; set; } = new();
    /// <summary>Solo los días con consumo.</summary>
    public List<ReporteDiaConsumoDto> Dias { get; set; } = [];
    /// <summary>Detalle de líneas vigentes (sin anuladas): por fecha y, dentro de cada día, por área
    /// (Tienda, Comida, Hospedaje, Baños).</summary>
    public List<ConsumoEmpresaDto> Detalle { get; set; } = [];
}
