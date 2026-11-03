using Termales.BLL.Services;
using static Termales.BLL.Services.ConsumoEmpresaReglas;

namespace Termales.Tests.Convenio;

public class ConsumoEmpresaReglasTests
{
    private static readonly DateOnly Hoy = new(2026, 10, 30);

    // ── Fecha ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("2026-10-30")]   // hoy
    [InlineData("2026-10-01")]
    [InlineData("2019-03-05")]   // un día viejo (se puede completar lo que se olvidó)
    public void Fecha_HoyOPasada_EsValida(string fecha)
    {
        Assert.Null(ValidarFecha(fecha, Hoy, out var dia));
        Assert.Equal(DateOnly.ParseExact(fecha, "yyyy-MM-dd"), dia);
    }

    [Fact]
    public void Fecha_Futura_SeRechaza() =>
        Assert.NotNull(ValidarFecha("2026-10-31", Hoy, out _));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("30/10/2026")]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-30")]
    public void Fecha_ConFormatoInvalido_SeRechaza(string? fecha) =>
        Assert.NotNull(ValidarFecha(fecha, Hoy, out _));

    // ── Cantidad ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void Cantidad_DentroDelRango_EsValida(int cantidad) => Assert.Null(ValidarCantidad(cantidad));

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(1001)]
    public void Cantidad_FueraDelRango_SeRechaza(int cantidad) => Assert.NotNull(ValidarCantidad(cantidad));

    [Fact]
    public void TotalDeLinea_SeRedondeaADosDecimales()
    {
        Assert.Equal(22.50m, TotalLinea(3, 7.50m));
        Assert.Equal(10.02m, TotalLinea(3, 3.34m));
        Assert.Equal(0.04m, TotalLinea(1, 0.035m));   // 0.035 → 0.04 (redondeo del sistema)
    }

    // ── De qué catálogo sale cada área ───────────────────────────────

    [Theory]
    [InlineData("producto", "tienda")]
    [InlineData("item_menu", "comida")]
    [InlineData("habitacion", "hospedaje")]
    [InlineData("tipo_servicio", "banios")]
    [InlineData("paquete_banio", "banios")]
    public void CadaTipoDeCatalogo_PerteneceASuArea(string tipo, string area) => Assert.Equal(area, AreaDe(tipo));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("PRODUCTO")]       // distingue mayúsculas: lo manda el sistema, no el usuario
    [InlineData("comprobante")]
    public void UnTipoDesconocido_NoTieneArea(string? tipo) => Assert.Null(AreaDe(tipo));

    [Theory]
    [InlineData("habitacion", "noche")]
    [InlineData("tipo_servicio", "persona")]
    [InlineData("paquete_banio", "paquete")]
    [InlineData("producto", "unidad")]
    [InlineData("item_menu", "unidad")]
    public void LaUnidadDeLaCantidad_DependeDelTipo(string tipo, string unidad) => Assert.Equal(unidad, UnidadDe(tipo));

    [Fact]
    public void LasAreas_SeOrdenanTiendaComidaHospedajeBanios()
    {
        var desordenadas = new[] { Banios, Hospedaje, Tienda, Comida };
        Assert.Equal([Tienda, Comida, Hospedaje, Banios], desordenadas.OrderBy(OrdenArea).ToArray());
    }

    [Fact]
    public void UnAreaDesconocida_VaAlFinal_SinFallar() =>
        Assert.True(OrdenArea("otra") > OrdenArea(Banios));

    // ── Motivo para anular ───────────────────────────────────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ok")]
    public void Motivo_Corto_SeRechaza(string? motivo) => Assert.NotNull(ValidarMotivo(motivo));

    [Fact]
    public void Motivo_Valido_SeAcepta() => Assert.Null(ValidarMotivo("Se anotó dos veces por error"));

    [Fact]
    public void Motivo_QueNoEntraEnLaColumna_SeRechaza() => Assert.NotNull(ValidarMotivo(new string('x', 501)));

    // ── Mes ──────────────────────────────────────────────────────────

    [Fact]
    public void Mes_DevuelveDelPrimerDiaAlPrimerDiaDelSiguiente()
    {
        var (inicio, fin, error) = RangoDelMes("2026-10");

        Assert.Null(error);
        Assert.Equal(new DateOnly(2026, 10, 1), inicio);
        Assert.Equal(new DateOnly(2026, 11, 1), fin);   // exclusivo: el 31 entra, el 1 de noviembre no
    }

    [Fact]
    public void Mes_Diciembre_PasaAlAnioSiguiente()
    {
        var (_, fin, _) = RangoDelMes("2026-12");
        Assert.Equal(new DateOnly(2027, 1, 1), fin);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("2026-13")]
    [InlineData("10/2026")]
    [InlineData("2026-10-15")]
    public void Mes_ConFormatoInvalido_SeRechaza(string? mes) => Assert.NotNull(RangoDelMes(mes).Error);

    // ── Sumas del reporte ────────────────────────────────────────────

    private static readonly LineaResumen[] Lineas =
    [
        new(new DateOnly(2026, 10, 2), Tienda, 15.00m),
        new(new DateOnly(2026, 10, 2), Comida, 40.50m),
        new(new DateOnly(2026, 10, 5), Hospedaje, 160.00m),
        new(new DateOnly(2026, 10, 5), Banios, 35.00m),
        new(new DateOnly(2026, 10, 2), Tienda, 7.50m),
    ];

    [Fact]
    public void Totales_SumanPorArea_YElGeneralEsLaSumaDeLasAreas()
    {
        var t = Totales(Lineas);

        Assert.Equal(22.50m, t.Tienda);
        Assert.Equal(40.50m, t.Comida);
        Assert.Equal(160.00m, t.Hospedaje);
        Assert.Equal(35.00m, t.Banios);
        Assert.Equal(258.00m, t.Total);
        Assert.Equal(t.Tienda + t.Comida + t.Hospedaje + t.Banios, t.Total);
    }

    [Fact]
    public void Totales_SinLineas_EstanEnCero()
    {
        var t = Totales([]);
        Assert.Equal(0m, t.Total);
    }

    [Fact]
    public void Totales_UnAreaDesconocida_FallaEnVozAlta_NoSeCuentaEnSilencio() =>
        Assert.Throws<ArgumentException>(() => Totales([new(Hoy, "otra", 10m)]));

    [Fact]
    public void PorDia_AgrupaYOrdenaPorFecha_SoloConDiasConConsumo()
    {
        var dias = PorDia(Lineas.Reverse());   // desordenadas a propósito

        Assert.Equal(["2026-10-02", "2026-10-05"], dias.Select(d => d.Fecha).ToArray());
        Assert.Equal(63.00m, dias[0].Totales.Total);    // 15 + 40.50 + 7.50
        Assert.Equal(195.00m, dias[1].Totales.Total);   // 160 + 35
        Assert.Equal(Lineas.Sum(l => l.Total), dias.Sum(d => d.Totales.Total));   // nada se pierde
    }
}
