namespace Termales.Common.DTOs.Caja;

/// <summary>Una corrección ya hecha a un cierre (historial).</summary>
public class AjusteCierreDto
{
    public int      AjusteCierreCajaId    { get; set; }
    public DateTime FechaAjuste           { get; set; }
    public string   Usuario               { get; set; } = string.Empty;
    public string   Motivo                { get; set; } = string.Empty;
    public decimal  EfectivoFisicoAntes   { get; set; }
    public decimal  EfectivoFisicoDespues { get; set; }
    public decimal  YapeFisicoAntes       { get; set; }
    public decimal  YapeFisicoDespues     { get; set; }
    public decimal  DiferenciaAntes       { get; set; }
    public decimal  DiferenciaDespues     { get; set; }
}

/// <summary>Un cierre ya guardado, con lo necesario para corregir su sobrante o faltante por método.</summary>
public class CierreParaCorregirDto
{
    public CierreCajaDto Cierre { get; set; } = new();

    /// <summary>False en cierres viejos que no guardaron el desglose del sistema por método:
    /// ahí no se puede repartir la diferencia entre efectivo y Yape/Plin.</summary>
    public bool PuedeCorregir { get; set; }
    public string? MotivoNoEditable { get; set; }

    /// <summary>Lo que debería haber por método (apertura + ventas − egresos, y ventas Yape/Plin).</summary>
    public decimal EfectivoEsperado { get; set; }
    public decimal YapeEsperado     { get; set; }

    /// <summary>Sobrante (+) o faltante (−) actual por método.</summary>
    public decimal DiferenciaEfectivo { get; set; }
    public decimal DiferenciaYape     { get; set; }

    public List<AjusteCierreDto> Historial { get; set; } = [];
}

public class AjustarCierreDto
{
    /// <summary>Sobrante (+) o faltante (−) de efectivo que debe quedar en el cierre.</summary>
    public decimal DiferenciaEfectivo { get; set; }
    /// <summary>Sobrante (+) o faltante (−) de Yape/Plin que debe quedar en el cierre.</summary>
    public decimal DiferenciaYape { get; set; }
    /// <summary>Obligatorio: por qué se corrige el cierre.</summary>
    public string Motivo { get; set; } = string.Empty;
}
