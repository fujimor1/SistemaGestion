using System.Globalization;
using Termales.Common.DTOs.Convenio;

namespace Termales.BLL.Services;

/// <summary>Reglas puras (sin base de datos) del consumo de empresas con convenio.</summary>
public static class ConsumoEmpresaReglas
{
    public const string Tienda = "tienda", Comida = "comida", Hospedaje = "hospedaje", Banios = "banios";

    /// <summary>Motivo con el que queda la salida en el kardex de productos.</summary>
    public const string MotivoSalidaStock = "Consumo empresa";

    public const int MaxCantidad = 1000;
    public const int MaxLineasPorRegistro = 100;
    public const int MinCaracteresMotivo = 5;
    public const int MaxCaracteresMotivo = 500;

    // De qué catálogo salió cada línea → a qué área del reporte pertenece.
    private static readonly Dictionary<string, string> AreaPorReferencia = new()
    {
        ["producto"]      = Tienda,
        ["item_menu"]     = Comida,
        ["habitacion"]    = Hospedaje,
        ["tipo_servicio"] = Banios,
        ["paquete_banio"] = Banios,
    };

    /// <summary>El área de un tipo de referencia, o null si no es un tipo conocido.</summary>
    public static string? AreaDe(string? referenciaTipo) =>
        referenciaTipo is not null && AreaPorReferencia.TryGetValue(referenciaTipo, out var area) ? area : null;

    /// <summary>Orden fijo de las áreas al listar un día: Tienda, Comida, Hospedaje, Baños. Se ordena así
    /// (y no por el número de la línea) porque la base numera primero las líneas sin salida de inventario,
    /// lo que dejaba la tienda al final aunque se hubiera anotado primero.</summary>
    public static int OrdenArea(string area) => area switch
    {
        Tienda => 0, Comida => 1, Hospedaje => 2, Banios => 3, _ => 99,
    };

    /// <summary>Qué cuenta la cantidad en cada tipo, para mostrarlo en pantalla.</summary>
    public static string UnidadDe(string referenciaTipo) => referenciaTipo switch
    {
        "habitacion"    => "noche",
        "tipo_servicio" => "persona",
        "paquete_banio" => "paquete",
        _               => "unidad",
    };

    /// <summary>Null si la fecha es válida: formato yyyy-MM-dd y no futura (se anota lo que ya pasó).</summary>
    public static string? ValidarFecha(string? fecha, DateOnly hoy, out DateOnly dia)
    {
        dia = default;
        if (!DateOnly.TryParseExact(fecha, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dia))
            return "La fecha debe tener formato yyyy-MM-dd";
        if (dia > hoy)
            return "No se puede registrar consumo de un día futuro";
        return null;
    }

    /// <summary>Null si la cantidad es válida.</summary>
    public static string? ValidarCantidad(int cantidad) =>
        cantidad is < 1 or > MaxCantidad ? $"La cantidad debe estar entre 1 y {MaxCantidad}" : null;

    public static decimal TotalLinea(int cantidad, decimal precioUnitario) =>
        Math.Round(cantidad * precioUnitario, 2);

    /// <summary>Null si el motivo sirve para anular una línea.</summary>
    public static string? ValidarMotivo(string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length < MinCaracteresMotivo)
            return $"Escribe el motivo (mínimo {MinCaracteresMotivo} caracteres)";
        if (motivo.Trim().Length > MaxCaracteresMotivo)
            return $"El motivo es demasiado largo (máximo {MaxCaracteresMotivo} caracteres)";
        return null;
    }

    /// <summary>"yyyy-MM" → [primer día, primer día del mes siguiente). Null en error con mensaje.</summary>
    public static (DateOnly Inicio, DateOnly Fin, string? Error) RangoDelMes(string? mes)
    {
        if (!DateOnly.TryParseExact(mes + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var inicio))
            return (default, default, "El mes debe tener formato yyyy-MM");
        return (inicio, inicio.AddMonths(1), null);
    }

    public record LineaResumen(DateOnly Fecha, string Area, decimal Total);

    /// <summary>Suma por área (y el total general) de las líneas dadas. Las anuladas no deben pasarse aquí.</summary>
    public static TotalesAreaDto Totales(IEnumerable<LineaResumen> lineas)
    {
        var t = new TotalesAreaDto();
        foreach (var l in lineas)
        {
            switch (l.Area)
            {
                case Tienda:    t.Tienda    += l.Total; break;
                case Comida:    t.Comida    += l.Total; break;
                case Hospedaje: t.Hospedaje += l.Total; break;
                case Banios:    t.Banios    += l.Total; break;
                default: throw new ArgumentException($"Área desconocida: {l.Area}");
            }
            t.Total += l.Total;
        }
        return t;
    }

    /// <summary>Una fila por día con consumo, ordenadas por fecha.</summary>
    public static List<ReporteDiaConsumoDto> PorDia(IEnumerable<LineaResumen> lineas) =>
        lineas
            .GroupBy(l => l.Fecha)
            .OrderBy(g => g.Key)
            .Select(g => new ReporteDiaConsumoDto { Fecha = g.Key.ToString("yyyy-MM-dd"), Totales = Totales(g) })
            .ToList();
}
