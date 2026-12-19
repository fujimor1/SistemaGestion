using System.Reflection;
using System.Text;
using Microsoft.Extensions.Options;
using Termales.BLL.Services;
using Termales.Common.Settings;
using Xunit;

namespace Termales.Tests.Inventario;

public class TicketSalidaInventarioTests
{
    private static string Armar(int numero, string? motivo, string? responsable, string? obs,
        params (decimal, string)[] items)
    {
        var svc = new ReciboPrinterService(
            Options.Create(new ImpresoraComandaSettings { AnchoTicket = 42 }),
            Options.Create(new EmpresaSettings { RazonSocial = "EMPRESA DE PRUEBA" }),
            null!);
        var m = typeof(ReciboPrinterService).GetMethod("ConstruirTicketSalidaInventario",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        // 19:32 UTC = 14:32 en Lima
        var bytes = (byte[])m.Invoke(svc, new object?[]
            { numero, new DateTime(2026, 12, 19, 19, 32, 0, DateTimeKind.Utc), motivo, responsable, obs, items.AsEnumerable() })!;
        return Encoding.ASCII.GetString(bytes);
    }

    [Fact]
    public void Ticket_MuestraNumeroResponsableDetalleYTotal_SinFirmas()
    {
        var t = Armar(1, "Directiva", "Carlos Mendoza", "Entrega a gerencia",
            (6, "Agua San Luis 625ml"), (2, "Gaseosa Inca Kola 500ml"));

        Assert.Contains("SIP-0001", t);
        Assert.Contains("19/12/2026 14:32", t);   // hora de Lima, no UTC
        Assert.Contains("Directiva", t);
        Assert.Contains("Carlos Mendoza", t);
        Assert.Contains("6    Agua San Luis 625ml", t);
        Assert.Contains("TOTAL ARTICULOS: 8 unidades", t);
        Assert.Contains("Obs: Entrega a gerencia", t);
        Assert.DoesNotContain("Firma", t);
        Assert.DoesNotContain("CODIGO", t);
    }

    [Fact]
    public void Ticket_NumeroCorrelativoConCerosYResponsableVacioSeMuestraGuion()
    {
        var t = Armar(123, null, null, null, (1, "Chocolate"));
        Assert.Contains("SIP-0123", t);
        Assert.Contains("Resp.   : -", t);
        Assert.DoesNotContain("Motivo", t);
        Assert.DoesNotContain("Obs:", t);
        Assert.Contains("TOTAL ARTICULOS: 1 unidad", t);
        Assert.DoesNotContain("1 unidades", t);
    }
}
