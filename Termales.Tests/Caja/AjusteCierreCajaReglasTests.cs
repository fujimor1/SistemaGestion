using Termales.BLL.Services;
using Termales.Entities.Models.Caja;

namespace Termales.Tests.Caja;

public class AjusteCierreCajaReglasTests
{
    // Apertura 100, ventas 500 efectivo + 300 Yape, egresos 50 →
    // esperado: efectivo 550 (100 + 500 − 50), Yape 300. Cierre guardado "sin diferencias" (la admin olvidó anotar).
    private static CierreCaja Cierre(decimal transferencia = 0) => new()
    {
        MontoApertura = 100, TotalSistema = 800, EfectivoSistema = 500, YapeSistema = 300, TotalEgresos = 50,
        EfectivoFisico = 550, YapeFisico = 300 - transferencia, TransferenciaFisico = transferencia, Diferencia = 0,
    };

    private const string Motivo = "La administradora olvidó anotar el faltante";

    [Fact]
    public void FaltanteDeEfectivo_BajaLoContado_YDejaLaDiferenciaNegativa()
    {
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(), difEfectivo: -5m, difYape: 0m, Motivo);

        Assert.Null(error);
        Assert.Equal(545m, r!.EfectivoFisico);
        Assert.Equal(300m, r.YapeFisico);
        Assert.Equal(-5m, r.Diferencia);
    }

    [Fact]
    public void SobranteDeYape_SubeLoContadoDeYape_YDejaLaDiferenciaPositiva()
    {
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(), 0m, difYape: 2.50m, Motivo);

        Assert.Null(error);
        Assert.Equal(550m, r!.EfectivoFisico);
        Assert.Equal(302.50m, r.YapeFisico);
        Assert.Equal(2.50m, r.Diferencia);
    }

    [Fact]
    public void FaltanteEnUnoYSobranteEnOtro_LaDiferenciaTotalEsLaSuma()
    {
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(), difEfectivo: -10m, difYape: 4m, Motivo);

        Assert.Null(error);
        Assert.Equal(540m, r!.EfectivoFisico);
        Assert.Equal(304m, r.YapeFisico);
        Assert.Equal(-6m, r.Diferencia);
    }

    [Fact]
    public void LaDiferenciaPorMetodo_Calculada_CoincideConLoQueSePidio()
    {
        // Ida y vuelta con el helper que usan los reportes: lo que se pide es lo que luego se muestra.
        var cierre = Cierre();
        var (r, _) = AjusteCierreCajaReglas.Aplicar(cierre, -7.30m, 1.20m, Motivo);
        cierre.EfectivoFisico = r!.EfectivoFisico;
        cierre.YapeFisico = r.YapeFisico;

        var (ef, ya) = DiferenciaCierreCaja.Calcular(cierre);

        Assert.Equal(-7.30m, ef);
        Assert.Equal(1.20m, ya);
    }

    [Fact]
    public void ConTransferenciaHistorica_SeRespeta_YLaDiferenciaDeYapeLaIncluye()
    {
        // 50 de los 300 digitales se contaron como transferencia: no se toca, y cuenta del lado Yape.
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(transferencia: 50m), 0m, difYape: -3m, Motivo);

        Assert.Null(error);
        Assert.Equal(247m, r!.YapeFisico);   // 300 − 3 − 50
        Assert.Equal(-3m, r.Diferencia);
    }

    [Fact]
    public void ElFaltanteNoPuedeSerMayorQueLoEsperado()
    {
        var (r1, e1) = AjusteCierreCajaReglas.Aplicar(Cierre(), difEfectivo: -551m, 0m, Motivo);
        var (r2, e2) = AjusteCierreCajaReglas.Aplicar(Cierre(), 0m, difYape: -301m, Motivo);

        Assert.Null(r1); Assert.Contains("efectivo", e1);
        Assert.Null(r2); Assert.Contains("Yape/Plin", e2);
    }

    [Fact]
    public void FaltanteIgualAlEsperado_DejaLoContadoEnCero_YEsValido()
    {
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(), difEfectivo: -550m, 0m, Motivo);

        Assert.Null(error);
        Assert.Equal(0m, r!.EfectivoFisico);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    [InlineData("ok")]
    public void ElMotivoEsObligatorio(string? motivo)
    {
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(), -5m, 0m, motivo);

        Assert.Null(r);
        Assert.Contains("motivo", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ElMotivoNoPuedePasarDeLoQueEntraEnLaColumna()
    {
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(), -5m, 0m, new string('x', 501));

        Assert.Null(r);
        Assert.Contains("largo", error);
    }

    [Fact]
    public void SinCambios_SeRechaza()
    {
        // El cierre ya tiene diferencia 0 en ambos métodos: pedir 0/0 no cambia nada.
        var (r, error) = AjusteCierreCajaReglas.Aplicar(Cierre(), 0m, 0m, Motivo);

        Assert.Null(r);
        Assert.Contains("No hay cambios", error);
    }

    [Fact]
    public void CierreViejoSinDesglose_NoSePuedeCorregirPorMetodo()
    {
        var viejo = new CierreCaja { TotalSistema = 800, EfectivoSistema = 0, YapeSistema = 0, EfectivoFisico = 800 };

        var (r, error) = AjusteCierreCajaReglas.Aplicar(viejo, -5m, 0m, Motivo);

        Assert.Null(r);
        Assert.Contains("anterior al desglose", error);
    }

    [Fact]
    public void LosMontosSeRedondeanADosDecimales()
    {
        var (r, _) = AjusteCierreCajaReglas.Aplicar(Cierre(), difEfectivo: -5.456m, 0m, Motivo);

        Assert.Equal(544.54m, r!.EfectivoFisico);
        Assert.Equal(-5.46m, r.Diferencia);
    }

    [Fact]
    public void Esperados_ConDesglose_SonAperturaMasVentasMenosEgresos()
    {
        var (ef, ya) = DiferenciaCierreCaja.Esperados(Cierre());

        Assert.Equal(550m, ef);
        Assert.Equal(300m, ya);
    }
}
