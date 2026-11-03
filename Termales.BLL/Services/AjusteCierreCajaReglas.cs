using Termales.Entities.Models.Caja;

namespace Termales.BLL.Services;

/// <summary>Reglas puras (sin base de datos) para corregir el sobrante o faltante de un cierre
/// ya guardado. La corrección es sobre lo CONTADO: dado el sobrante/faltante deseado por método,
/// se recalcula lo contado y la diferencia igual que al cerrar la caja.</summary>
public static class AjusteCierreCajaReglas
{
    public const int MinCaracteresMotivo = 5;
    public const int MaxCaracteresMotivo = 500; // largo de la columna motivo

    public record Resultado(decimal EfectivoFisico, decimal YapeFisico, decimal Diferencia);

    /// <summary>(Resultado, null) si se puede aplicar; (null, error) si no.</summary>
    public static (Resultado? Resultado, string? Error) Aplicar(
        CierreCaja cierre, decimal difEfectivo, decimal difYape, string? motivo)
    {
        if (string.IsNullOrWhiteSpace(motivo) || motivo.Trim().Length < MinCaracteresMotivo)
            return (null, $"Escribe el motivo de la corrección (mínimo {MinCaracteresMotivo} caracteres)");
        if (motivo.Trim().Length > MaxCaracteresMotivo)
            return (null, $"El motivo es demasiado largo (máximo {MaxCaracteresMotivo} caracteres)");

        var (esperadoEfectivo, esperadoYape) = DiferenciaCierreCaja.Esperados(cierre);
        if (esperadoEfectivo is null || esperadoYape is null)
            return (null, "Este cierre es anterior al desglose por método de pago: no se puede repartir la diferencia entre efectivo y Yape/Plin");

        // Los montos viajan con 2 decimales: así lo contado queda exacto en la base.
        difEfectivo = Math.Round(difEfectivo, 2);
        difYape = Math.Round(difYape, 2);

        var efectivoFisico = esperadoEfectivo.Value + difEfectivo;
        if (efectivoFisico < 0)
            return (null, $"Un faltante de efectivo de S/ {Math.Abs(difEfectivo):F2} es mayor que lo esperado (S/ {esperadoEfectivo.Value:F2})");

        // La transferencia contada (histórica) se compara del lado Yape/Plin: se respeta tal cual.
        var yapeFisico = esperadoYape.Value + difYape - cierre.TransferenciaFisico;
        if (yapeFisico < 0)
            return (null, $"Un faltante de Yape/Plin de S/ {Math.Abs(difYape):F2} es mayor que lo esperado (S/ {esperadoYape.Value:F2})");

        if (efectivoFisico == cierre.EfectivoFisico && yapeFisico == cierre.YapeFisico)
            return (null, "No hay cambios: el sobrante o faltante indicado es el mismo que ya tiene el cierre");

        // Misma fórmula que CajaService.CerrarCajaAsync: contado total − (apertura + ventas − egresos).
        var diferencia = (efectivoFisico + yapeFisico + cierre.TransferenciaFisico)
                       - (cierre.MontoApertura + cierre.TotalSistema - cierre.TotalEgresos);

        return (new Resultado(efectivoFisico, yapeFisico, diferencia), null);
    }
}
