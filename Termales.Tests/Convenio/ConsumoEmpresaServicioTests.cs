using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Termales.BLL.Services;
using Termales.Common.DTOs.Convenio;
using Termales.Common.Utils;
using Termales.DAL.Context;
using Termales.Entities.Models;
using Termales.Entities.Models.Comedor;
using Termales.Entities.Models.Tienda;
using Termales.Tests.Caja;

namespace Termales.Tests.Convenio;

/// <summary>Consumo de empresas con convenio contra la base real, dentro de una transacción que
/// siempre se revierte. El catálogo de prueba se crea dentro de la transacción.</summary>
public class ConsumoEmpresaServicioTests
{
    private const string Usuario = "supervisor.prueba";

    private sealed record Escenario(
        TermalesDbContext Db, IDbContextTransaction Tx, ConsumoEmpresaService Servicio,
        Cliente Empresa, Producto Gaseosa, Producto ProductoInactivo, ItemMenu Plato,
        Habitacion Hab, TipoServicio Piscina, PaqueteBanio Paquete) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Tx.RollbackAsync();
            await Tx.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>Crea un cliente con SQL directo y lo devuelve ya cargado.
    /// No se usa EF para insertar porque, en una base con la migración ClienteEmpresaRuc aplicada, la
    /// columna vieja clientes.dni sigue siendo NOT NULL y el modelo ya no la escribe: el INSERT de EF
    /// falla (problema previo, ajeno a este módulo). Aquí se incluye dni solo si la columna sigue
    /// existiendo y es obligatoria, así la prueba sirve con la tabla en cualquiera de los dos estados.</summary>
    internal static async Task<Cliente> NuevoClienteAsync(
        TermalesDbContext db, string tipoDocumento, string numeroDocumento, string? razonSocial = null,
        string nombres = "", string apellidos = "", bool activo = true)
    {
        var dniObligatorio = (await db.Database
            .SqlQueryRaw<string>("select is_nullable as \"Value\" from information_schema.columns where table_schema = 'public' and table_name = 'clientes' and column_name = 'dni'")
            .ToListAsync()).FirstOrDefault() == "NO";

        var dni = numeroDocumento.Length > 8 ? numeroDocumento[..8] : numeroDocumento;   // dni es varchar(8)
        await db.Database.ExecuteSqlRawAsync(
            $@"insert into clientes (tipo_documento, numero_documento, razon_social, nombres, apellidos, fecha_registro, activo{(dniObligatorio ? ", dni" : "")})
               values ({{0}}, {{1}}, {{2}}, {{3}}, {{4}}, now() at time zone 'utc', {{5}}{(dniObligatorio ? ", {6}" : "")})",
            dniObligatorio
                ? new object?[] { tipoDocumento, numeroDocumento, razonSocial, nombres, apellidos, activo, dni }
                : new object?[] { tipoDocumento, numeroDocumento, razonSocial, nombres, apellidos, activo });

        return await db.Clientes.AsNoTracking().SingleAsync(c => c.NumeroDocumento == numeroDocumento);
    }

    private static async Task<Escenario> PrepararAsync()
    {
        var db = BaseLocal.NuevoContexto();
        var tx = await db.Database.BeginTransactionAsync();

        var empresa = await NuevoClienteAsync(db, "RUC", "20000000099", "EMPRESA CONVENIO PRUEBA SAC");
        var gaseosa = new Producto { Nombre = "ZZ Gaseosa Convenio", Precio = 7.50m, PrecioCompra = 4.20m, Stock = 40, Activo = true };
        var inactivo = new Producto { Nombre = "ZZ Producto Inactivo", Precio = 3m, Stock = 5, Activo = false };
        var categoria = new CategoriaMenu { Nombre = "ZZ Categoria Convenio" };
        var plato = new ItemMenu { Categoria = categoria, Nombre = "ZZ Plato Convenio", Precio = 12.50m };
        var hab = new Habitacion { Nombre = "ZZ Habitacion Convenio", Capacidad = 2, Precio = 80m, Orden = 9999 };
        var piscina = new TipoServicio { Nombre = "ZZ Piscina Convenio", CapacidadMaxima = 10, PrecioPorPersona = 5m };
        var paquete = new PaqueteBanio { Nombre = "ZZ Paquete Convenio", Precio = 30m };
        db.AddRange(gaseosa, inactivo, categoria, plato, hab, piscina, paquete);
        await db.SaveChangesAsync();

        return new Escenario(db, tx, new ConsumoEmpresaService(db), empresa, gaseosa, inactivo, plato, hab, piscina, paquete);
    }

    private static RegistrarConsumoDto Registro(int clienteId, string fecha, params (string Tipo, int Id, int Cant)[] lineas) => new()
    {
        ClienteId = clienteId,
        Fecha = fecha,
        Lineas = lineas.Select(l => new LineaConsumoRequestDto { ReferenciaTipo = l.Tipo, ReferenciaId = l.Id, Cantidad = l.Cant }).ToList(),
    };

    // ── Registrar ────────────────────────────────────────────────────

    [BaseLocalFact]
    public async Task Registrar_UsaElPrecioDelCatalogo_YReparteEnLasCuatroAreas()
    {
        await using var e = await PrepararAsync();

        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("producto", e.Gaseosa.ProductoId, 4),         // 4 × 7.50  = 30   (tienda)
            ("item_menu", e.Plato.ItemMenuId, 2),          // 2 × 12.50 = 25   (comida)
            ("habitacion", e.Hab.HabitacionId, 3),         // 3 × 80    = 240  (hospedaje, 3 noches)
            ("tipo_servicio", e.Piscina.TipoServicioId, 6),// 6 × 5     = 30   (baños, 6 personas)
            ("paquete_banio", e.Paquete.PaqueteBanioId, 1) // 1 × 30    = 30   (baños)
        ), Usuario);

        Assert.True(r.Exito, r.Mensaje);
        var dia = r.Data!;
        Assert.Equal(30m, dia.Totales.Tienda);
        Assert.Equal(25m, dia.Totales.Comida);
        Assert.Equal(240m, dia.Totales.Hospedaje);
        Assert.Equal(60m, dia.Totales.Banios);
        Assert.Equal(355m, dia.Totales.Total);
        Assert.Equal(5, dia.Lineas.Count);
        Assert.All(dia.Lineas, l => Assert.Equal(Usuario, l.RegistradoPor));
        Assert.Contains(dia.Lineas, l => l.Descripcion == "ZZ Piscina Convenio (por persona)");
        Assert.Contains(dia.Lineas, l => l.Descripcion == "Paquete: ZZ Paquete Convenio");
    }

    [BaseLocalFact]
    public async Task Registrar_ElPrecioLoPoneElServidor_NoLoQueMandeElCliente()
    {
        await using var e = await PrepararAsync();
        // El DTO ni siquiera tiene campo de precio; esto prueba que lo guardado es el del catálogo.
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 2)), Usuario);

        var linea = Assert.Single(r.Data!.Lineas);
        Assert.Equal(7.50m, linea.PrecioUnitario);
        Assert.Equal(15m, linea.Total);
    }

    [BaseLocalFact]
    public async Task Registrar_GuardaElPrecioDeEseDia_UnCambioDePreciosPosteriorNoLoAltera()
    {
        await using var e = await PrepararAsync();
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 2)), Usuario);

        // Sube el precio del producto en el catálogo...
        e.Gaseosa.Precio = 9.00m;
        await e.Db.SaveChangesAsync();
        e.Db.ChangeTracker.Clear();

        // ...y el consumo ya registrado sigue valiendo lo que valía ese día.
        var rep = await e.Servicio.ObtenerReporteAsync(e.Empresa.ClienteId, "2019-03");
        Assert.Equal(15m, rep.Data!.Totales.Total);
        Assert.Equal(7.50m, Assert.Single(rep.Data.Detalle).PrecioUnitario);
    }

    // ── Stock: los productos de tienda descuentan, con salida en el kardex ──

    private static async Task<int> StockAsync(Escenario e, Producto p)
    {
        e.Db.ChangeTracker.Clear();
        return (await e.Db.Productos.AsNoTracking().SingleAsync(x => x.ProductoId == p.ProductoId)).Stock;
    }

    [BaseLocalFact]
    public async Task Registrar_UnProductoDeTienda_DescuentaStock_YDejaLaSalidaEnElKardex()
    {
        await using var e = await PrepararAsync();
        var comprobantesAntes = await e.Db.Comprobantes.CountAsync();

        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 10)), Usuario);

        Assert.Equal(30, await StockAsync(e, e.Gaseosa));                           // 40 − 10
        var salida = await e.Db.SalidasProducto.AsNoTracking().SingleAsync(s => s.ProductoId == e.Gaseosa.ProductoId);
        Assert.Equal("Consumo empresa", salida.Motivo);                              // el motivo pedido
        Assert.Equal(10, salida.Cantidad);
        Assert.Contains("EMPRESA CONVENIO PRUEBA SAC", salida.Observacion);          // se sabe quién consumió
        Assert.Contains("05/03/2019", salida.Observacion);                           // y de qué día
        Assert.True(r.Data!.Lineas.Single().DescuentaStock);
        Assert.Equal(comprobantesAntes, await e.Db.Comprobantes.CountAsync());       // sigue sin ser una venta
    }

    [BaseLocalFact]
    public async Task Registrar_VariasLineasDelMismoProducto_DescuentanTodas()
    {
        await using var e = await PrepararAsync();
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("producto", e.Gaseosa.ProductoId, 3), ("producto", e.Gaseosa.ProductoId, 4)), Usuario);

        Assert.Equal(33, await StockAsync(e, e.Gaseosa));                            // 40 − 3 − 4
        Assert.Equal(2, await e.Db.SalidasProducto.CountAsync(s => s.ProductoId == e.Gaseosa.ProductoId));
    }

    [BaseLocalFact]
    public async Task Registrar_ComidaHospedajeYBanios_NoDescuentanStockDeProductos()
    {
        await using var e = await PrepararAsync();
        var salidasAntes = await e.Db.SalidasProducto.CountAsync();

        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("item_menu", e.Plato.ItemMenuId, 2), ("habitacion", e.Hab.HabitacionId, 1),
            ("tipo_servicio", e.Piscina.TipoServicioId, 4), ("paquete_banio", e.Paquete.PaqueteBanioId, 1)), Usuario);

        Assert.True(r.Exito);
        Assert.All(r.Data!.Lineas, l => Assert.False(l.DescuentaStock));
        Assert.Equal(salidasAntes, await e.Db.SalidasProducto.CountAsync());
        Assert.Equal(40, await StockAsync(e, e.Gaseosa));
    }

    [BaseLocalFact]
    public async Task Registrar_ConUnaLineaInvalida_NoDescuentaNingunStock()
    {
        await using var e = await PrepararAsync();

        // La primera línea (tienda, válida) NO debe descontar si la segunda falla.
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("producto", e.Gaseosa.ProductoId, 5), ("producto", int.MaxValue, 1)), Usuario);

        Assert.False(r.Exito);
        Assert.Equal(40, await StockAsync(e, e.Gaseosa));
        Assert.Equal(0, await e.Db.SalidasProducto.CountAsync(s => s.ProductoId == e.Gaseosa.ProductoId));
    }

    [BaseLocalFact]
    public async Task Registrar_SiElStockNoAlcanza_SeRegistraIgual_PeroAvisa()
    {
        await using var e = await PrepararAsync();

        // Lo consumido de verdad no se puede rechazar; el stock negativo es una señal de inventario desfasado.
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 50)), Usuario);

        Assert.True(r.Exito, r.Mensaje);
        Assert.Equal(-10, await StockAsync(e, e.Gaseosa));
        var aviso = Assert.Single(r.Data!.Advertencias);
        Assert.Contains("ZZ Gaseosa Convenio", aviso);
        Assert.Contains("-10", aviso);
        Assert.Equal(375m, r.Data.Totales.Total);                                    // 50 × 7.50: el consumo cuenta completo
    }

    [BaseLocalFact]
    public async Task Registrar_ConStockSuficiente_NoTraeAdvertencias()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 10)), Usuario);
        Assert.Empty(r.Data!.Advertencias);
    }

    [BaseLocalFact]
    public async Task Anular_DevuelveElStock_ConUnaEntrada_SinBorrarLaSalidaDelKardex()
    {
        await using var e = await PrepararAsync();
        var reg = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 10)), Usuario);
        Assert.Equal(30, await StockAsync(e, e.Gaseosa));
        var id = reg.Data!.Lineas.Single().ConsumoEmpresaId;

        var r = await e.Servicio.AnularAsync(id, new AnularConsumoDto { Motivo = "Se anotó en la empresa equivocada" }, Usuario);

        Assert.True(r.Exito, r.Mensaje);
        Assert.Equal(40, await StockAsync(e, e.Gaseosa));                            // el stock volvió
        // El historial del kardex sigue entero: la salida original queda y una entrada la compensa.
        Assert.Equal(1, await e.Db.SalidasProducto.CountAsync(s => s.ProductoId == e.Gaseosa.ProductoId));
        var entrada = await e.Db.EntradasProducto.AsNoTracking().SingleAsync(x => x.ProductoId == e.Gaseosa.ProductoId);
        Assert.Equal(10, entrada.Cantidad);
        Assert.Contains("Devolución por anulación de consumo empresa", entrada.Observacion);
        Assert.Contains("Se anotó en la empresa equivocada", entrada.Observacion);
        // Y una devolución no es una compra: no cambia el precio de compra del producto.
        Assert.Equal(4.20m, (await e.Db.Productos.AsNoTracking().SingleAsync(p => p.ProductoId == e.Gaseosa.ProductoId)).PrecioCompra);
        Assert.Equal(4.20m, entrada.PrecioUnitario);
    }

    [BaseLocalFact]
    public async Task Anular_UnaLineaSinStock_NoCreaEntradasNiTocaProductos()
    {
        await using var e = await PrepararAsync();
        var reg = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("item_menu", e.Plato.ItemMenuId, 2)), Usuario);
        var entradasAntes = await e.Db.EntradasProducto.CountAsync();

        var r = await e.Servicio.AnularAsync(reg.Data!.Lineas.Single().ConsumoEmpresaId, new AnularConsumoDto { Motivo = "Error de digitación" }, Usuario);

        Assert.True(r.Exito);
        Assert.Equal(entradasAntes, await e.Db.EntradasProducto.CountAsync());
        Assert.Equal(40, await StockAsync(e, e.Gaseosa));
    }

    [BaseLocalFact]
    public async Task Anular_DosVeces_NoDevuelveElStockDosVeces()
    {
        await using var e = await PrepararAsync();
        var reg = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 10)), Usuario);
        var id = reg.Data!.Lineas.Single().ConsumoEmpresaId;

        await e.Servicio.AnularAsync(id, new AnularConsumoDto { Motivo = "Primera anulación" }, Usuario);
        var segunda = await e.Servicio.AnularAsync(id, new AnularConsumoDto { Motivo = "Segunda anulación" }, Usuario);

        Assert.False(segunda.Exito);
        Assert.Equal(40, await StockAsync(e, e.Gaseosa));                            // no 50
        Assert.Equal(1, await e.Db.EntradasProducto.CountAsync(x => x.ProductoId == e.Gaseosa.ProductoId));
    }

    [BaseLocalFact]
    public async Task Anular_SinMotivoValido_NoDevuelveStock()
    {
        await using var e = await PrepararAsync();
        var reg = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 10)), Usuario);

        var r = await e.Servicio.AnularAsync(reg.Data!.Lineas.Single().ConsumoEmpresaId, new AnularConsumoDto { Motivo = "x" }, Usuario);

        Assert.False(r.Exito);
        Assert.Equal(30, await StockAsync(e, e.Gaseosa));                            // sigue descontado
    }

    [BaseLocalFact]
    public async Task Registrar_VariasVecesElMismoDia_Acumula()
    {
        await using var e = await PrepararAsync();
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 2)), Usuario);
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 1)), Usuario);

        Assert.Equal(2, r.Data!.Lineas.Count);
        Assert.Equal(22.50m, r.Data.Totales.Total);
    }

    [BaseLocalFact]
    public async Task Registrar_UnClienteSinRuc_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var persona = await NuevoClienteAsync(e.Db, "DNI", "99999999", nombres: "Juan", apellidos: "Prueba");

        var r = await e.Servicio.RegistrarAsync(Registro(persona.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 1)), Usuario);

        Assert.False(r.Exito);
        Assert.Contains("RUC", r.Mensaje);
    }

    [BaseLocalFact]
    public async Task Registrar_UnaEmpresaQueNoExiste_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.RegistrarAsync(Registro(int.MaxValue, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 1)), Usuario);
        Assert.False(r.Exito);
    }

    [BaseLocalFact]
    public async Task Registrar_UnDiaFuturo_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var manana = DateOnly.FromDateTime(PeruTime.Today()).AddDays(1).ToString("yyyy-MM-dd");

        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, manana, ("producto", e.Gaseosa.ProductoId, 1)), Usuario);

        Assert.False(r.Exito);
        Assert.Contains("futuro", r.Mensaje);
    }

    [BaseLocalFact]
    public async Task Registrar_UnProductoInactivo_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.ProductoInactivo.ProductoId, 1)), Usuario);

        Assert.False(r.Exito);
        Assert.Contains("inactivo", r.Mensaje);
    }

    [BaseLocalFact]
    public async Task Registrar_ConUnaLineaInvalida_NoGuardaNinguna()
    {
        await using var e = await PrepararAsync();

        // La primera línea es válida, la segunda no existe: ninguna debe quedar guardada.
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("producto", e.Gaseosa.ProductoId, 2),
            ("producto", int.MaxValue, 1)), Usuario);

        Assert.False(r.Exito);
        e.Db.ChangeTracker.Clear();
        Assert.Equal(0, await e.Db.ConsumosEmpresa.CountAsync(c => c.ClienteId == e.Empresa.ClienteId));
    }

    [BaseLocalTheory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task Registrar_ConCantidadFueraDeRango_SeRechaza(int cantidad)
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, cantidad)), Usuario);
        Assert.False(r.Exito);
    }

    [BaseLocalFact]
    public async Task Registrar_UnTipoDeProductoInventado_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("comprobante", 1, 1)), Usuario);
        Assert.False(r.Exito);
    }

    [BaseLocalFact]
    public async Task Registrar_SinLineas_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05"), Usuario);
        Assert.False(r.Exito);
    }

    [BaseLocalFact]
    public async Task LasLineas_SeListanPorAreaEnOrdenFijo_AunqueSeHayanAnotadoAlReves()
    {
        await using var e = await PrepararAsync();

        // Se anota al revés a propósito: baños, hospedaje, comida y, por último, tienda.
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("tipo_servicio", e.Piscina.TipoServicioId, 2), ("habitacion", e.Hab.HabitacionId, 1),
            ("item_menu", e.Plato.ItemMenuId, 1), ("producto", e.Gaseosa.ProductoId, 3)), Usuario);
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 1)), Usuario);
        e.Db.ChangeTracker.Clear();

        var dia = (await e.Servicio.ObtenerDiaAsync(e.Empresa.ClienteId, "2019-03-05")).Data!;
        var reporte = (await e.Servicio.ObtenerReporteAsync(e.Empresa.ClienteId, "2019-03")).Data!;

        // Tienda (las dos, en el orden en que se anotaron), Comida, Hospedaje, Baños.
        string[] esperado = ["tienda", "tienda", "comida", "hospedaje", "banios"];
        Assert.Equal(esperado, dia.Lineas.Select(l => l.Area).ToArray());
        Assert.Equal(esperado, reporte.Detalle.Select(l => l.Area).ToArray());
        Assert.Equal([3, 1], dia.Lineas.Where(l => l.Area == "tienda").Select(l => l.Cantidad).ToArray());
    }

    [BaseLocalFact]
    public async Task ElDetalleDelReporte_VaPorDia_Y_DentroDeCadaDiaPorArea()
    {
        await using var e = await PrepararAsync();
        // El día 10 se anota antes que el 5; igual debe salir primero el 5.
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-10",
            ("habitacion", e.Hab.HabitacionId, 1), ("producto", e.Gaseosa.ProductoId, 1)), Usuario);
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("tipo_servicio", e.Piscina.TipoServicioId, 1), ("item_menu", e.Plato.ItemMenuId, 1)), Usuario);
        e.Db.ChangeTracker.Clear();

        var detalle = (await e.Servicio.ObtenerReporteAsync(e.Empresa.ClienteId, "2019-03")).Data!.Detalle;

        Assert.Equal(
            [("2019-03-05", "comida"), ("2019-03-05", "banios"), ("2019-03-10", "tienda"), ("2019-03-10", "hospedaje")],
            detalle.Select(l => (l.Fecha, l.Area)).ToArray());
    }

    // ── Anular ───────────────────────────────────────────────────────

    [BaseLocalFact]
    public async Task Anular_LaLineaYaNoSuma_PeroQuedaRegistradaConSuMotivo()
    {
        await using var e = await PrepararAsync();
        var reg = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05",
            ("producto", e.Gaseosa.ProductoId, 2), ("item_menu", e.Plato.ItemMenuId, 1)), Usuario);
        var idGaseosa = reg.Data!.Lineas.Single(l => l.Area == "tienda").ConsumoEmpresaId;

        var r = await e.Servicio.AnularAsync(idGaseosa, new AnularConsumoDto { Motivo = "Se anotó por error" }, "otra.persona");

        Assert.True(r.Exito, r.Mensaje);
        Assert.Equal(12.50m, r.Data!.Totales.Total);                       // solo queda el plato
        var anulada = r.Data.Lineas.Single(l => l.ConsumoEmpresaId == idGaseosa);
        Assert.True(anulada.Anulado);                                        // sigue a la vista, marcada
        Assert.Equal("Se anotó por error", anulada.MotivoAnulacion);
        Assert.Equal("otra.persona", anulada.AnuladoPor);
    }

    [BaseLocalFact]
    public async Task Anular_Dos_Veces_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var reg = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 1)), Usuario);
        var id = reg.Data!.Lineas.Single().ConsumoEmpresaId;

        await e.Servicio.AnularAsync(id, new AnularConsumoDto { Motivo = "Error de digitación" }, Usuario);
        var segunda = await e.Servicio.AnularAsync(id, new AnularConsumoDto { Motivo = "Otra vez el mismo" }, Usuario);

        Assert.False(segunda.Exito);
    }

    [BaseLocalFact]
    public async Task Anular_SinMotivo_SeRechaza_YLaLineaSigueVigente()
    {
        await using var e = await PrepararAsync();
        var reg = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-05", ("producto", e.Gaseosa.ProductoId, 1)), Usuario);
        var id = reg.Data!.Lineas.Single().ConsumoEmpresaId;

        var r = await e.Servicio.AnularAsync(id, new AnularConsumoDto { Motivo = "  " }, Usuario);

        Assert.False(r.Exito);
        e.Db.ChangeTracker.Clear();
        Assert.False((await e.Db.ConsumosEmpresa.AsNoTracking().SingleAsync(c => c.ConsumoEmpresaId == id)).Anulado);
    }

    [BaseLocalFact]
    public async Task Anular_UnaLineaQueNoExiste_SeRechaza()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.AnularAsync(int.MaxValue, new AnularConsumoDto { Motivo = "No existe esta línea" }, Usuario);
        Assert.False(r.Exito);
    }

    // ── Reporte mensual ──────────────────────────────────────────────

    [BaseLocalFact]
    public async Task Reporte_SumaElMesPorAreaYPorDia_SinAnuladasNiOtrosMesesNiOtrasEmpresas()
    {
        await using var e = await PrepararAsync();
        var otra = await NuevoClienteAsync(e.Db, "RUC", "20000000098", "OTRA EMPRESA SAC");

        var g = e.Gaseosa.ProductoId;
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-02", ("producto", g, 2), ("item_menu", e.Plato.ItemMenuId, 2)), Usuario);   // 15 + 25
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-31", ("habitacion", e.Hab.HabitacionId, 1)), Usuario);                    // 80 (último día del mes)
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-02-28", ("producto", g, 100)), Usuario);                                      // OTRO MES (antes)
        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-04-01", ("producto", g, 100)), Usuario);                                      // OTRO MES (después)
        await e.Servicio.RegistrarAsync(Registro(otra.ClienteId, "2019-03-02", ("producto", g, 100)), Usuario);                                           // OTRA EMPRESA
        var anulable = await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, "2019-03-10", ("tipo_servicio", e.Piscina.TipoServicioId, 8)), Usuario);
        await e.Servicio.AnularAsync(anulable.Data!.Lineas.Single().ConsumoEmpresaId, new AnularConsumoDto { Motivo = "Se anotó por error" }, Usuario);   // ANULADA

        var r = await e.Servicio.ObtenerReporteAsync(e.Empresa.ClienteId, "2019-03");

        Assert.True(r.Exito, r.Mensaje);
        var rep = r.Data!;
        Assert.Equal("EMPRESA CONVENIO PRUEBA SAC", rep.Empresa.Nombre);
        Assert.Equal("20000000099", rep.Empresa.Ruc);
        Assert.Equal(15m, rep.Totales.Tienda);
        Assert.Equal(25m, rep.Totales.Comida);
        Assert.Equal(80m, rep.Totales.Hospedaje);
        Assert.Equal(0m, rep.Totales.Banios);        // la única línea de baños está anulada
        Assert.Equal(120m, rep.Totales.Total);
        Assert.Equal(["2019-03-02", "2019-03-31"], rep.Dias.Select(d => d.Fecha).ToArray());
        Assert.Equal(40m, rep.Dias[0].Totales.Total);
        Assert.Equal(80m, rep.Dias[1].Totales.Total);
        Assert.Equal(3, rep.Detalle.Count);
        Assert.Equal(rep.Totales.Total, rep.Dias.Sum(d => d.Totales.Total));   // el desglose por día cuadra con el total
        Assert.Equal(rep.Totales.Total, rep.Detalle.Sum(d => d.Total));        // y con el detalle
    }

    [BaseLocalFact]
    public async Task Reporte_DeUnMesSinConsumo_EstaVacio_NoDaError()
    {
        await using var e = await PrepararAsync();
        var r = await e.Servicio.ObtenerReporteAsync(e.Empresa.ClienteId, "2019-03");

        Assert.True(r.Exito);
        Assert.Equal(0m, r.Data!.Totales.Total);
        Assert.Empty(r.Data.Dias);
        Assert.Empty(r.Data.Detalle);
    }

    [BaseLocalFact]
    public async Task Reporte_ConMesInvalido_SeRechaza()
    {
        await using var e = await PrepararAsync();
        Assert.False((await e.Servicio.ObtenerReporteAsync(e.Empresa.ClienteId, "marzo")).Exito);
    }

    [BaseLocalFact]
    public async Task ElReporteNoMueveLasVentas_NiLaCaja_NiElDashboard()
    {
        // El consumo de una empresa NO es una venta: ningún reporte de ventas lo debe ver.
        await using var e = await PrepararAsync();
        var d = "2019-03-05";
        var reportes = new ReporteService(e.Db);
        var antes = System.Text.Json.JsonSerializer.Serialize(new object[]
        {
            await reportes.ReporteLiquidacionCajaAsync(d), await reportes.ReporteDesglosadoAsync(d, d),
            await reportes.ReporteCajaAsync(d, d), await reportes.ReporteComprobantesAsync(d, d),
        });

        await e.Servicio.RegistrarAsync(Registro(e.Empresa.ClienteId, d, ("producto", e.Gaseosa.ProductoId, 5), ("habitacion", e.Hab.HabitacionId, 2)), Usuario);
        e.Db.ChangeTracker.Clear();
        var despues = System.Text.Json.JsonSerializer.Serialize(new object[]
        {
            await reportes.ReporteLiquidacionCajaAsync(d), await reportes.ReporteDesglosadoAsync(d, d),
            await reportes.ReporteCajaAsync(d, d), await reportes.ReporteComprobantesAsync(d, d),
        });

        Assert.Equal(antes, despues);
    }

    // ── Empresas y catálogo ──────────────────────────────────────────

    [BaseLocalFact]
    public async Task Empresas_SoloListaClientesConRucActivos()
    {
        await using var e = await PrepararAsync();
        await NuevoClienteAsync(e.Db, "DNI", "99999998", nombres: "Persona", apellidos: "Natural");
        await NuevoClienteAsync(e.Db, "RUC", "20000000097", "EMPRESA INACTIVA SAC", activo: false);

        var empresas = await e.Servicio.ObtenerEmpresasAsync();

        Assert.Contains(empresas, x => x.Ruc == "20000000099");
        Assert.DoesNotContain(empresas, x => x.Ruc == "99999998");
        Assert.DoesNotContain(empresas, x => x.Ruc == "20000000097");
    }

    [BaseLocalFact]
    public async Task Catalogo_TraeLasCuatroAreas_SoloActivos_ConSuPrecioYUnidad()
    {
        await using var e = await PrepararAsync();
        var catalogo = await e.Servicio.ObtenerCatalogoAsync();

        var gaseosa = Assert.Single(catalogo, c => c.ReferenciaTipo == "producto" && c.ReferenciaId == e.Gaseosa.ProductoId);
        Assert.Equal(("tienda", 7.50m, "unidad"), (gaseosa.Area, gaseosa.Precio, gaseosa.Unidad));
        Assert.DoesNotContain(catalogo, c => c.ReferenciaTipo == "producto" && c.ReferenciaId == e.ProductoInactivo.ProductoId);

        var plato = Assert.Single(catalogo, c => c.ReferenciaTipo == "item_menu" && c.ReferenciaId == e.Plato.ItemMenuId);
        Assert.Equal(("comida", 12.50m), (plato.Area, plato.Precio));

        var hab = Assert.Single(catalogo, c => c.ReferenciaTipo == "habitacion" && c.ReferenciaId == e.Hab.HabitacionId);
        Assert.Equal(("hospedaje", 80m, "noche"), (hab.Area, hab.Precio, hab.Unidad));

        var piscina = Assert.Single(catalogo, c => c.ReferenciaTipo == "tipo_servicio" && c.ReferenciaId == e.Piscina.TipoServicioId);
        Assert.Equal(("banios", 5m, "persona"), (piscina.Area, piscina.Precio, piscina.Unidad));

        var paquete = Assert.Single(catalogo, c => c.ReferenciaTipo == "paquete_banio" && c.ReferenciaId == e.Paquete.PaqueteBanioId);
        Assert.Equal(("banios", 30m, "paquete"), (paquete.Area, paquete.Precio, paquete.Unidad));
    }
}
