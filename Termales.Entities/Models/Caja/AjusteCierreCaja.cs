namespace Termales.Entities.Models.Caja;

/// <summary>Registro de cada corrección hecha a un cierre de caja ya guardado (por ejemplo, cuando
/// se olvidó anotar un sobrante o faltante). El cierre en sí se actualiza en CierreCaja; esto deja
/// quién lo cambió, cuándo, por qué y los valores de antes y después.</summary>
public class AjusteCierreCaja
{
    public int AjusteCierreCajaId { get; set; }

    public int CierreCajaId { get; set; }
    public CierreCaja CierreCaja { get; set; } = null!;

    public DateTime FechaAjuste { get; set; } = DateTime.UtcNow;
    public string Usuario { get; set; } = string.Empty;
    public string Motivo { get; set; } = string.Empty;

    public decimal EfectivoFisicoAntes { get; set; }
    public decimal EfectivoFisicoDespues { get; set; }
    public decimal YapeFisicoAntes { get; set; }
    public decimal YapeFisicoDespues { get; set; }
    public decimal DiferenciaAntes { get; set; }
    public decimal DiferenciaDespues { get; set; }
}
