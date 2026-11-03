using Microsoft.EntityFrameworkCore;
using Termales.BLL.Interfaces;
using Termales.Common.DTOs.Reporte;
using Termales.Common.Helpers;
using Termales.Common.Utils;
using Termales.DAL.Context;
using Termales.Entities.Enums;

namespace Termales.BLL.Services;

public class ReporteService : IReporteService
{
    private readonly TermalesDbContext _db;

    public ReporteService(TermalesDbContext db) => _db = db;

    // Perú es UTC-5 fijo (sin horario de verano): medianoche en Lima = 05:00 UTC del mismo día.
    private static readonly TimeSpan OffsetPeru = TimeSpan.FromHours(5);

    private static (DateTime inicio, DateTime fin) ParseDia(string fecha)
    {
        if (DateOnly.TryParse(fecha, out var dia))
        {
            var inicio = dia.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) + OffsetPeru;
            return (inicio, inicio.AddDays(1));
        }
        var hoyLima = DateOnly.FromDateTime(DateTime.UtcNow - OffsetPeru);
        var fallbackInicio = hoyLima.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) + OffsetPeru;
        return (fallbackInicio, fallbackInicio.AddDays(1));
    }

    /// <summary>Rango [desde, hasta) para comparar contra una columna que es una clave de día (ej.
    /// Compra.FechaEmision, AperturaCaja.Fecha) — sin el offset +5h de ParseDia, que es solo para
    /// instantes reales (Comprobante.FechaVenta, EgresoCajaChica.Fecha).</summary>
    private static (DateTime desde, DateTime hasta) RangoClaveDia(string desde, string hasta)
    {
        var d = DateOnly.TryParse(desde, out var dd) ? dd : DateOnly.FromDateTime(DateTime.UtcNow - OffsetPeru);
        var h = DateOnly.TryParse(hasta, out var hh) ? hh : DateOnly.FromDateTime(DateTime.UtcNow - OffsetPeru);
        return (d.ToDateTime(TimeOnly.MinValue), h.ToDateTime(TimeOnly.MinValue).AddDays(1));
    }

    // ── Reporte de Comprobantes ──────────────────────────────────────────────

    private static List<ResumenDiarioComprobanteDto> AgruparPorDia(
        List<Termales.Entities.Models.Comprobante> comprobantes, Func<Termales.Entities.Models.Comprobante, DateTime> fecha) =>
        comprobantes
            // PeruTime.BusinessDay (no DateOnly.FromDateTime crudo): fecha(c) es un instante real
            // (FechaEmision/FechaVenta = DateTime.UtcNow), y entre las 7pm y medianoche hora Perú
            // UTC ya cruzó al día siguiente — sin el ajuste, esas ventas salían en el día equivocado.
            .GroupBy(c => PeruTime.BusinessDay(fecha(c)))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var vigentes = g.Where(c => c.Estado != "ANULADO").ToList();
                // La Nota de Crédito anula/reduce una venta anterior — no es un ingreso nuevo,
                // así que se cuenta (CantidadNC) pero no se suma al monto emitido/neto.
                var ingresos = vigentes.Where(c => c.TipoComprobante != "NC").ToList();
                var an = g.Where(c => c.Estado == "ANULADO").ToList();
                return new ResumenDiarioComprobanteDto
                {
                    Fecha            = g.Key,
                    CantidadNV       = ingresos.Count(c => c.TipoComprobante == "NV"),
                    CantidadBI       = ingresos.Count(c => c.TipoComprobante == "BI"),
                    CantidadFI       = ingresos.Count(c => c.TipoComprobante == "FI"),
                    CantidadNC       = vigentes.Count(c => c.TipoComprobante == "NC"),
                    CantidadAnulados = an.Count,
                    MontoEmitido     = ingresos.Sum(c => c.Total),
                    MontoAnulado     = an.Sum(c => c.Total),
                    MontoNeto        = ingresos.Sum(c => c.Total),
                };
            }).ToList();

    public async Task<ReporteComprobantesDto> ReporteComprobantesAsync(string desde, string hasta)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        var comprobantes = await _db.Comprobantes.AsNoTracking()
            .Where(c => c.FechaEmision >= inicio && c.FechaEmision < fin)
            .OrderBy(c => c.FechaEmision)
            .ToListAsync();

        var vigentes = comprobantes.Where(c => c.Estado != "ANULADO").ToList();
        // La Nota de Crédito anula/reduce una venta anterior, no es ingreso nuevo — se
        // cuenta aparte (TotalNC) pero no entra en los montos de "emitidos"/"neto".
        var emitidos = vigentes.Where(c => c.TipoComprobante != "NC").ToList();
        var anulados = comprobantes.Where(c => c.Estado == "ANULADO").ToList();

        var porDia = AgruparPorDia(comprobantes, c => c.FechaEmision);

        var detalle = comprobantes.Select(c => new DetalleComprobanteReporteDto
        {
            NumeroFormateado = $"{c.Serie}-{c.Numero:D5}",
            TipoComprobante  = c.TipoComprobante,
            TipoAmbiente     = c.TipoAmbiente,
            ClienteNombre    = c.ClienteNombre ?? c.ClienteRazonSocial,
            Total            = c.Total,
            Estado           = c.Estado,
            FechaEmision     = c.FechaEmision,
            MotivoAnulacion  = c.MotivoAnulacion,
            AutorizadoPor    = c.AutorizadoPor,
        }).ToList();

        return new ReporteComprobantesDto
        {
            Desde             = desde,
            Hasta             = hasta,
            TotalEmitidos     = emitidos.Count,
            TotalAnulados     = anulados.Count,
            TotalNV           = emitidos.Count(c => c.TipoComprobante == "NV"),
            TotalBI           = emitidos.Count(c => c.TipoComprobante == "BI"),
            TotalFI           = emitidos.Count(c => c.TipoComprobante == "FI"),
            TotalNC           = vigentes.Count(c => c.TipoComprobante == "NC"),
            MontoTotalEmitido = emitidos.Sum(c => c.Total),
            MontoTotalAnulado = anulados.Sum(c => c.Total),
            MontoNeto         = emitidos.Sum(c => c.Total),
            PorDia            = porDia,
            Detalle           = detalle,
        };
    }

    /// <summary>Ventas netas por día para un rango de fechas arbitrario (no necesariamente un mes
    /// calendario) — usado por el gráfico de ventas en su vista "Día".</summary>
    public async Task<List<ResumenDiarioComprobanteDto>> ReporteVentasPorRangoAsync(string desde, string hasta)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        var comprobantes = await _db.Comprobantes.AsNoTracking()
            .Where(c => c.FechaVenta >= inicio && c.FechaVenta < fin)
            .OrderBy(c => c.FechaVenta)
            .ToListAsync();

        return AgruparPorDia(comprobantes, c => c.FechaVenta);
    }

    // ── Reporte de Caja ──────────────────────────────────────────────────────

    public async Task<ReporteCajaDto> ReporteCajaAsync(string desde, string hasta, string? cajero = null)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        // AperturaCaja.Fecha y CierreCaja.Fecha son solo una "clave de día" (medianoche,
        // sin hora real) — a diferencia de egresos/comprobantes, comparar contra el rango
        // con el offset de ParseDia nunca calzaba y ningún día aparecía con apertura/cierre.
        // Apertura, cierre y egresos NO se filtran por cajero: son un solo conteo físico de
        // la caja por día, no algo que se pueda partir por vendedor.
        var aperturas = await _db.AperturasCaja.AsNoTracking()
            .Where(a => a.Fecha.Date >= inicio.Date && a.Fecha.Date < fin.Date)
            .ToListAsync();

        var cierres = await _db.CierresCaja.AsNoTracking()
            .Where(c => c.Fecha.Date >= inicio.Date && c.Fecha.Date < fin.Date)
            .ToListAsync();

        var egresos = await _db.EgresosCajaChica.AsNoTracking()
            .Where(e => e.Fecha >= inicio && e.Fecha < fin)
            .ToListAsync();

        // (FechaCobro ?? FechaVenta): una venta al contado cuenta el día de la venta, pero un
        // fiado que se cobra después cuenta el día real en que entró el dinero — igual que ya
        // hace CajaService para el cuadre de "hoy". Sin esto, un fiado cobrado hoy pero vendido
        // días atrás seguía apareciendo bajo el día de la venta cada vez que se reabría este
        // reporte, aunque el cierre de ese día ya se hubiera cuadrado sin esa plata.
        var ventasRaw = await _db.Comprobantes.AsNoTracking()
            .Where(c => (c.FechaCobro ?? c.FechaVenta) >= inicio && (c.FechaCobro ?? c.FechaVenta) < fin
                        && c.Estado != "ANULADO" && c.Cobrado
                        && c.TipoComprobante != "NC" // la NC anula una venta anterior, no es ingreso nuevo
                        && (cajero == null || c.Cajero == cajero))
            .Select(c => new { Fecha = c.FechaCobro ?? c.FechaVenta, c.Total })
            .ToListAsync();

        // Apertura/Cierre.Fecha ya es una clave de día (HoyPeru(), sin hora real) — se agrupa tal
        // cual. Egresos y ventas son instantes reales (DateTime.UtcNow): hay que pasarlos por
        // PeruTime.BusinessDay, no DateOnly.FromDateTime crudo, o una venta de las 7pm-12am hora
        // Perú (ya "mañana" en UTC) cae en el día siguiente.
        var diasConDatos = new SortedSet<DateOnly>(
            aperturas.Select(a => DateOnly.FromDateTime(a.Fecha))
            .Concat(cierres.Select(c => DateOnly.FromDateTime(c.Fecha)))
            .Concat(egresos.Select(e => PeruTime.BusinessDay(e.Fecha)))
            .Concat(ventasRaw.Select(c => PeruTime.BusinessDay(c.Fecha)))
        );

        var porDia = diasConDatos.Select(fecha =>
        {
            var apertura    = aperturas.FirstOrDefault(a => DateOnly.FromDateTime(a.Fecha) == fecha);
            var cierre      = cierres.FirstOrDefault(c => DateOnly.FromDateTime(c.Fecha) == fecha);
            var egresosDia  = egresos.Where(e => PeruTime.BusinessDay(e.Fecha) == fecha).Sum(e => e.Monto);
            var ventas      = ventasRaw.Where(c => PeruTime.BusinessDay(c.Fecha) == fecha).Sum(c => c.Total);

            var efectivo      = cierre?.EfectivoFisico ?? 0;
            var yape          = cierre?.YapeFisico ?? 0;
            var transferencia = cierre?.TransferenciaFisico ?? 0;
            var totalContado  = efectivo + yape + transferencia;
            var diferencia    = cierre is not null ? cierre.Diferencia : 0;

            return new ResumenDiarioCajaDto
            {
                Fecha                = fecha,
                TieneApertura        = apertura is not null,
                MontoApertura        = apertura?.MontoInicial ?? 0,
                VentasSistema        = ventas,
                EgresosCajaChica     = egresosDia,
                TieneCierre          = cierre is not null,
                EfectivoContado      = efectivo,
                YapeContado          = yape,
                TransferenciaContado = transferencia,
                TotalContado         = totalContado,
                Diferencia           = diferencia,
                Estado               = cierre is not null ? "Cerrada"
                                       : apertura is not null ? "Abierta"
                                       : "Sin apertura",
            };
        }).ToList();

        return new ReporteCajaDto
        {
            Desde                     = desde,
            Hasta                     = hasta,
            DiasConApertura           = porDia.Count(d => d.TieneApertura),
            DiasConCierre             = porDia.Count(d => d.TieneCierre),
            TotalVentasSistema        = porDia.Sum(d => d.VentasSistema),
            TotalEgresosCajaChica     = porDia.Sum(d => d.EgresosCajaChica),
            TotalEfectivoContado      = porDia.Sum(d => d.EfectivoContado),
            TotalYapeContado          = porDia.Sum(d => d.YapeContado),
            TotalTransferenciaContado = porDia.Sum(d => d.TransferenciaContado),
            TotalContado              = porDia.Sum(d => d.TotalContado),
            DiferenciaTotal           = porDia.Sum(d => d.Diferencia),
            PorDia                    = porDia,
        };
    }

    // ── Registro de Compras (SUNAT) ──────────────────────────────────────────

    public async Task<RegistroComprasDto> ReporteComprasAsync(string desde, string hasta)
    {
        // Compra.FechaEmision es la fecha impresa en la factura (el formulario solo manda
        // "YYYY-MM-DD", sin hora) — una clave de día, no un instante real. Compararla contra
        // el rango +5h de ParseDia (pensado para timestamps reales tipo Comprobante.FechaVenta)
        // corría cada compra un día para atrás: una factura del 17 nunca aparecía en el 17.
        var (inicio, fin) = RangoClaveDia(desde, hasta);

        var compras = await _db.Compras.AsNoTracking()
            .Include(c => c.Proveedor)
            .Where(c => c.FechaEmision >= inicio && c.FechaEmision < fin)
            .OrderBy(c => c.FechaEmision)
            .ToListAsync();

        var vigentes = compras.Where(c => c.Estado != "ANULADA").ToList();

        var detalle = compras.Select(c => new DetalleCompraReporteDto
        {
            Ruc             = c.Proveedor?.Ruc ?? string.Empty,
            RazonSocial     = c.Proveedor?.RazonSocial ?? c.NombreProveedorManual ?? string.Empty,
            TipoComprobante = c.TipoComprobante,
            Serie           = c.Serie,
            Numero          = c.Numero,
            FechaEmision    = c.FechaEmision,
            TotalGravada    = c.TotalGravada,
            Igv             = c.Igv,
            Total           = c.Total,
            Estado          = c.Estado,
        }).ToList();

        return new RegistroComprasDto
        {
            Desde             = desde,
            Hasta             = hasta,
            TotalRegistros    = vigentes.Count,
            MontoTotalGravada = vigentes.Sum(c => c.TotalGravada),
            MontoTotalIgv     = vigentes.Sum(c => c.Igv),
            MontoTotal        = vigentes.Sum(c => c.Total),
            Detalle           = detalle,
        };
    }

    // ── Inventario (valorización) ────────────────────────────────────────────

    public async Task<ReporteInventarioDto> ReporteInventarioAsync()
    {
        var insumos = await _db.Insumos.AsNoTracking()
            .Where(i => i.Activo)
            .ToListAsync();

        var detalle = insumos.Select(i => new ValorizacionInsumoDto
        {
            Nombre           = i.Nombre,
            TipoAmbiente     = i.TipoAmbiente,
            TipoArticulo     = i.TipoArticulo,
            Unidad           = i.Unidad,
            StockActual      = i.StockActual,
            PrecioReferencia = i.PrecioReferencia,
        }).OrderByDescending(d => d.Valorizacion).ToList();

        return new ReporteInventarioDto
        {
            ValorizacionTotal = detalle.Sum(d => d.Valorizacion),
            Detalle           = detalle,
        };
    }

    // ── Movimientos de inventario (altas, entradas, salidas) ─────────────────
    // Une Insumos (Comedor/Baños/Hospedaje) y Productos (Tienda) en una sola línea de
    // tiempo para el botón "Exportar a Excel" de Inventario. El "Alta" de un artículo
    // muestra su stock ACTUAL (no hay una columna separada de "stock inicial": el campo
    // se actualiza en el mismo lugar con cada entrada/salida), así que no representa el
    // stock que tenía el día que se creó si ya se movió desde entonces — se deja
    // explícito en la Observación para no inducir a error.
    private const string NotaAltaStockActual = "Stock actual al momento de exportar (no es el stock con el que se dio de alta)";

    public async Task<List<MovimientoInventarioDto>> ReporteMovimientosInventarioAsync()
    {
        var movimientos = new List<MovimientoInventarioDto>();

        var insumos = await _db.Insumos.AsNoTracking().ToListAsync();
        movimientos.AddRange(insumos.Select(i => new MovimientoInventarioDto
        {
            Fecha          = i.FechaRegistro,
            Tipo           = "Alta",
            Categoria      = i.TipoAmbiente,
            TipoArticulo   = i.TipoArticulo,
            Articulo       = i.Nombre,
            Unidad         = i.Unidad,
            Cantidad       = i.StockActual,
            PrecioUnitario = i.PrecioReferencia,
            Observacion    = NotaAltaStockActual,
        }));

        var productos = await _db.Productos.AsNoTracking().ToListAsync();
        movimientos.AddRange(productos.Select(p => new MovimientoInventarioDto
        {
            Fecha          = p.FechaRegistro,
            Tipo           = "Alta",
            Categoria      = "tienda",
            TipoArticulo   = "producto",
            Articulo       = p.Nombre,
            Cantidad       = p.Stock,
            PrecioUnitario = p.PrecioCompra > 0 ? p.PrecioCompra : p.Precio,
            Observacion    = NotaAltaStockActual,
        }));

        var entradasInsumo = await _db.EntradasInsumo.AsNoTracking().Include(e => e.Insumo).ToListAsync();
        movimientos.AddRange(entradasInsumo.Select(e => new MovimientoInventarioDto
        {
            Fecha          = e.Fecha,
            Tipo           = "Entrada",
            Categoria      = e.Insumo.TipoAmbiente,
            TipoArticulo   = e.Insumo.TipoArticulo,
            Articulo       = e.Insumo.Nombre,
            Unidad         = e.Insumo.Unidad,
            Cantidad       = e.Cantidad,
            PrecioUnitario = e.PrecioUnitario,
            Total          = e.Total,
            Observacion    = e.Observacion,
        }));

        var salidasInsumo = await _db.SalidasInsumo.AsNoTracking().Include(s => s.Insumo).ToListAsync();
        movimientos.AddRange(salidasInsumo.Select(s => new MovimientoInventarioDto
        {
            Fecha        = s.Fecha,
            Tipo         = "Salida",
            Categoria    = s.Insumo.TipoAmbiente,
            TipoArticulo = s.Insumo.TipoArticulo,
            Articulo     = s.Insumo.Nombre,
            Unidad       = s.Insumo.Unidad,
            Cantidad     = s.Cantidad,
            Observacion  = s.Observacion,
        }));

        var entradasProducto = await _db.EntradasProducto.AsNoTracking().Include(e => e.Producto).ToListAsync();
        movimientos.AddRange(entradasProducto.Select(e => new MovimientoInventarioDto
        {
            Fecha          = e.Fecha,
            Tipo           = "Entrada",
            Categoria      = "tienda",
            TipoArticulo   = "producto",
            Articulo       = e.Producto.Nombre,
            Cantidad       = e.Cantidad,
            PrecioUnitario = e.PrecioUnitario,
            Total          = e.Total,
            Observacion    = e.Observacion,
        }));

        var salidasProducto = await _db.SalidasProducto.AsNoTracking().Include(s => s.Producto).ToListAsync();
        movimientos.AddRange(salidasProducto.Select(s => new MovimientoInventarioDto
        {
            Fecha        = s.Fecha,
            Tipo         = "Salida",
            Categoria    = "tienda",
            TipoArticulo = "producto",
            Articulo     = s.Producto.Nombre,
            Cantidad     = s.Cantidad,
            Observacion  = s.Observacion,
        }));

        return movimientos.OrderByDescending(m => m.Fecha).ToList();
    }

    // ── Ventas por categoría (Comedor) ────────────────────────────────────────

    public async Task<ReporteVentasCategoriaDto> ReporteVentasCategoriaAsync(string desde, string hasta)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        var detalles = await _db.OrdenDetalles.AsNoTracking()
            .Include(d => d.ItemMenu).ThenInclude(i => i!.Categoria)
            .Include(d => d.Comprobante)
            .Where(d => d.ComprobanteId != null && d.ItemMenuId != null &&
                        d.Comprobante!.FechaVenta >= inicio && d.Comprobante.FechaVenta < fin &&
                        d.Comprobante.Estado != "ANULADO")
            .ToListAsync();

        var porCategoria = detalles
            .GroupBy(d => d.ItemMenu!.Categoria?.Nombre ?? "Sin categoría")
            .Select(g => new VentaCategoriaDto
            {
                Categoria       = g.Key,
                CantidadVendida = g.Sum(d => d.Cantidad),
                MontoTotal      = g.Sum(d => d.Subtotal),
            })
            .OrderByDescending(v => v.MontoTotal)
            .ToList();

        return new ReporteVentasCategoriaDto
        {
            Desde      = desde,
            Hasta      = hasta,
            MontoTotal = porCategoria.Sum(v => v.MontoTotal),
            Detalle    = porCategoria,
        };
    }

    // ── Productos más vendidos (todas las ambientes) ───────────────────────────

    public async Task<ReporteProductosMasVendidosDto> ReporteProductosMasVendidosAsync(string desde, string hasta, string? cajero = null)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        var detalles = await _db.ComprobanteDetalles.AsNoTracking()
            .Include(d => d.Comprobante)
            .Where(d => (d.Comprobante!.FechaCobro ?? d.Comprobante.FechaVenta) >= inicio &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) < fin &&
                        d.Comprobante.Estado != "ANULADO" && d.Comprobante.TipoComprobante != "NC" &&
                        d.Comprobante.Cobrado && (cajero == null || d.Comprobante.Cajero == cajero))
            .ToListAsync();

        // Aparte, para poder repartir cada ambiente en efectivo/Yape según la forma de
        // pago real de cada venta (igual que en Liquidación de Caja).
        var comprobantesRango = await _db.Comprobantes.AsNoTracking()
            .Where(c => (c.FechaCobro ?? c.FechaVenta) >= inicio && (c.FechaCobro ?? c.FechaVenta) < fin
                        && c.Estado != "ANULADO"
                        && c.Cobrado && c.TipoComprobante != "NC" && (cajero == null || c.Cajero == cajero))
            .ToListAsync();

        var ambientes = detalles
            .GroupBy(d => d.Comprobante!.TipoAmbiente)
            .Select(gAmbiente =>
            {
                var productos = gAmbiente
                    .GroupBy(d => d.Descripcion)
                    .Select(g =>
                    {
                        var cantidad = g.Sum(d => d.Cantidad);
                        var monto    = g.Sum(d => d.Subtotal);
                        return new ProductoMasVendidoDto
                        {
                            Descripcion     = g.Key,
                            CantidadVendida = cantidad,
                            MontoTotal      = monto,
                            PrecioUnitario  = cantidad > 0 ? Math.Round(monto / cantidad, 2) : 0,
                        };
                    })
                    .OrderByDescending(p => p.CantidadVendida)
                    .ToList();

                decimal efectivo = 0, yape = 0;
                foreach (var c in comprobantesRango.Where(c => c.TipoAmbiente == gAmbiente.Key))
                {
                    switch (c.MetodoPago)
                    {
                        case MetodoPago.YapePlin:
                            yape += c.Total;
                            break;
                        case MetodoPago.Mixto:
                            var parteEfectivo = c.MontoEfectivoMixto ?? 0;
                            efectivo += parteEfectivo;
                            yape     += c.Total - parteEfectivo;
                            break;
                        default: // Efectivo, y Transferencia (legado, ya no seleccionable)
                            efectivo += c.Total;
                            break;
                    }
                }

                return new AmbienteProductosMasVendidosDto
                {
                    Ambiente      = gAmbiente.Key,
                    Productos     = productos,
                    MontoEfectivo = efectivo,
                    MontoYape     = yape,
                    MontoTotal    = productos.Sum(p => p.MontoTotal),
                };
            })
            .OrderByDescending(a => a.MontoTotal)
            .ToList();

        return new ReporteProductosMasVendidosDto
        {
            Desde             = desde,
            Hasta             = hasta,
            Ambientes         = ambientes,
            MontoTotalGeneral = ambientes.Sum(a => a.MontoTotal),
        };
    }

    // ── Utilidad (Comedor + Tienda) ─────────────────────────────────────────────

    private async Task<List<UtilidadDetalleDto>> ObtenerDetalleUtilidadAsync(DateTime inicio, DateTime fin, string? cajero = null)
    {
        var detallesComedor = await _db.OrdenDetalles.AsNoTracking()
            .Include(d => d.ItemMenu).ThenInclude(i => i!.Receta).ThenInclude(r => r.Insumo)
            .Include(d => d.Comprobante)
            .Where(d => d.ComprobanteId != null && d.ItemMenuId != null &&
                        (d.Comprobante!.FechaCobro ?? d.Comprobante.FechaVenta) >= inicio &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) < fin &&
                        d.Comprobante.Estado != "ANULADO" && (cajero == null || d.Comprobante.Cajero == cajero))
            .ToListAsync();

        var filasComedor = detallesComedor.Select(d =>
        {
            var costoUnitario = d.ItemMenu!.Receta.Sum(r =>
                ConversionUnidades.RecetaAStockInsumo(r.Cantidad, r.Insumo.Unidad) * r.Insumo.PrecioReferencia);
            var costoTotal = Math.Round(costoUnitario * d.Cantidad, 2);
            return new UtilidadDetalleDto
            {
                Nombre            = d.ItemMenu.Nombre,
                Ambiente          = "comedor",
                CantidadVendida   = d.Cantidad,
                Ingreso           = d.Subtotal,
                Costo             = costoTotal,
                Utilidad          = Math.Round(d.Subtotal - costoTotal, 2),
                NumeroComprobante = $"{d.Comprobante!.Serie}-{d.Comprobante.Numero:D5}",
                TipoComprobante   = d.Comprobante.TipoComprobante,
                Cajero            = d.Comprobante.Cajero,
                MetodoPago        = d.Comprobante.MetodoPago.ToString(),
                MontoEfectivoMixto = d.Comprobante.MontoEfectivoMixto,
            };
        }).ToList();

        // Productos de tienda vendidos desde comedor (gaseosas, snacks, etc.) —
        // tienen ProductoId en vez de ItemMenuId, así que la query anterior los omite.
        var detallesCometorProducto = await _db.OrdenDetalles.AsNoTracking()
            .Include(d => d.Producto)
            .Include(d => d.Comprobante)
            .Where(d => d.ComprobanteId != null && d.ProductoId != null &&
                        d.Comprobante!.TipoAmbiente == "comedor" &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) >= inicio &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) < fin &&
                        d.Comprobante.Estado != "ANULADO" && (cajero == null || d.Comprobante.Cajero == cajero))
            .ToListAsync();

        var filasComedorProducto = detallesCometorProducto.Select(d =>
        {
            var costoTotal = Math.Round((d.Producto?.PrecioCompra ?? 0) * d.Cantidad, 2);
            return new UtilidadDetalleDto
            {
                Nombre            = d.Producto?.Nombre ?? "Producto",
                Ambiente          = "comedor",
                CantidadVendida   = d.Cantidad,
                Ingreso           = d.Subtotal,
                Costo             = costoTotal,
                Utilidad          = Math.Round(d.Subtotal - costoTotal, 2),
                NumeroComprobante = $"{d.Comprobante!.Serie}-{d.Comprobante.Numero:D5}",
                TipoComprobante   = d.Comprobante.TipoComprobante,
                Cajero            = d.Comprobante.Cajero,
                MetodoPago        = d.Comprobante.MetodoPago.ToString(),
                MontoEfectivoMixto = d.Comprobante.MontoEfectivoMixto,
            };
        }).ToList();

        // Tienda no tiene FK exacta de línea de venta a Producto (ComprobanteDetalle
        // solo guarda la descripción) — se empareja por nombre exacto, que es como
        // GenerarComprobanteTienda arma la descripción de cada línea. Se agrupa antes de
        // pasar a diccionario porque nada impide que existan dos productos con el mismo
        // nombre (solo el código de barras es único) — con dos iguales, ToDictionary
        // directo lanzaría ArgumentException por llave duplicada.
        var costosPorNombre = (await _db.Productos.AsNoTracking()
            .Select(p => new { p.Nombre, p.PrecioCompra })
            .ToListAsync())
            .GroupBy(p => p.Nombre)
            .ToDictionary(g => g.Key, g => g.First().PrecioCompra);

        var detallesTienda = await _db.ComprobanteDetalles.AsNoTracking()
            .Include(d => d.Comprobante)
            .Where(d => d.Comprobante!.TipoAmbiente == "tienda" &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) >= inicio &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) < fin &&
                        d.Comprobante.Estado != "ANULADO" && d.Comprobante.TipoComprobante != "NC" &&
                        (cajero == null || d.Comprobante.Cajero == cajero))
            .ToListAsync();

        var filasTienda = detallesTienda.Select(d =>
        {
            var costoUnitario = costosPorNombre.GetValueOrDefault(d.Descripcion, 0);
            var costoTotal    = Math.Round(costoUnitario * d.Cantidad, 2);
            return new UtilidadDetalleDto
            {
                Nombre            = d.Descripcion,
                Ambiente          = "tienda",
                CantidadVendida   = d.Cantidad,
                Ingreso           = d.Subtotal,
                Costo             = costoTotal,
                Utilidad          = Math.Round(d.Subtotal - costoTotal, 2),
                NumeroComprobante = $"{d.Comprobante!.Serie}-{d.Comprobante.Numero:D5}",
                TipoComprobante   = d.Comprobante.TipoComprobante,
                Cajero            = d.Comprobante.Cajero,
                MetodoPago        = d.Comprobante.MetodoPago.ToString(),
                MontoEfectivoMixto = d.Comprobante.MontoEfectivoMixto,
            };
        }).ToList();

        return filasComedor.Concat(filasComedorProducto).Concat(filasTienda).OrderByDescending(f => f.Utilidad).ToList();
    }

    public async Task<ReporteUtilidadDto> ReporteUtilidadAsync(string desde, string hasta)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;
        var todas = await ObtenerDetalleUtilidadAsync(inicio, fin);

        return new ReporteUtilidadDto
        {
            Desde         = desde,
            Hasta         = hasta,
            IngresoTotal  = todas.Sum(f => f.Ingreso),
            CostoTotal    = todas.Sum(f => f.Costo),
            UtilidadTotal = todas.Sum(f => f.Utilidad),
            Detalle       = todas,
        };
    }

    // ── Liquidación de Caja (resumen imprimible de un día específico) ───────────

    public async Task<LiquidacionCajaDto> ReporteLiquidacionCajaAsync(string fecha, string? cajero = null)
    {
        var (inicio, fin) = ParseDia(fecha);

        var itemsConCosto = await ObtenerDetalleUtilidadAsync(inicio, fin, cajero);

        // Baños y Habitaciones no tienen concepto de costo en el modelo, pero igual
        // cuentan para "todo lo que se vendió hoy" — aparecen con costo/utilidad en null.
        var detallesOtros = await _db.ComprobanteDetalles.AsNoTracking()
            .Include(d => d.Comprobante)
            .Where(d => (d.Comprobante!.TipoAmbiente == "banio" || d.Comprobante.TipoAmbiente == "habitacion") &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) >= inicio &&
                        (d.Comprobante.FechaCobro ?? d.Comprobante.FechaVenta) < fin &&
                        d.Comprobante.Estado != "ANULADO" && d.Comprobante.TipoComprobante != "NC" &&
                        (cajero == null || d.Comprobante.Cajero == cajero))
            .ToListAsync();

        var itemsSinCosto = detallesOtros.Select(d => new LiquidacionItemDto
        {
            Nombre            = d.Descripcion,
            Ambiente          = d.Comprobante!.TipoAmbiente,
            CantidadVendida   = d.Cantidad,
            Ingreso           = d.Subtotal,
            Costo             = null,
            Utilidad          = null,
            NumeroComprobante = $"{d.Comprobante.Serie}-{d.Comprobante.Numero:D5}",
            TipoComprobante   = d.Comprobante.TipoComprobante,
            Cajero            = d.Comprobante.Cajero,
            MetodoPago        = d.Comprobante.MetodoPago.ToString(),
            MontoEfectivoMixto = d.Comprobante.MontoEfectivoMixto,
        });

        var items = itemsConCosto
            .Select(i => new LiquidacionItemDto
            {
                Nombre = i.Nombre, Ambiente = i.Ambiente, CantidadVendida = i.CantidadVendida,
                Ingreso = i.Ingreso, Costo = i.Costo, Utilidad = i.Utilidad,
                NumeroComprobante = i.NumeroComprobante, TipoComprobante = i.TipoComprobante,
                Cajero = i.Cajero, MetodoPago = i.MetodoPago,
                MontoEfectivoMixto = i.MontoEfectivoMixto,
            })
            .Concat(itemsSinCosto)
            .OrderByDescending(i => i.Ingreso)
            .ToList();

        // A diferencia de EgresoCajaChica/Comprobante (timestamps reales, por eso se
        // comparan con el rango [inicio, fin)), AperturaCaja.Fecha y CierreCaja.Fecha
        // son solo una "clave de día" (medianoche, sin la hora de apertura/cierre real)
        // — compararlas contra el rango con offset de ParseDia nunca calzaba, así que
        // la apertura/cierre del día jamás se encontraba y todo el cuadre salía en 0.
        // Apertura, cierre y egresos NO se filtran por cajero: es un solo conteo físico
        // de la caja, no algo que se pueda partir por vendedor.
        var apertura = await _db.AperturasCaja.AsNoTracking().FirstOrDefaultAsync(a => a.Fecha.Date == inicio.Date);
        var cierre   = await _db.CierresCaja.AsNoTracking().FirstOrDefaultAsync(c => c.Fecha.Date == inicio.Date);
        var egresosLista = await _db.EgresosCajaChica.AsNoTracking()
            .Where(e => e.Fecha >= inicio && e.Fecha < fin)
            .OrderBy(e => e.Fecha)
            .ToListAsync();
        var egresos = egresosLista.Sum(e => e.Monto);

        // Se materializa la lista (y no un simple SumAsync) porque de acá salen varios
        // desgloses distintos: por forma de pago, por ambiente y por tipo de comprobante.
        var comprobantesDia = await _db.Comprobantes.AsNoTracking()
            .Where(c => (c.FechaCobro ?? c.FechaVenta) >= inicio && (c.FechaCobro ?? c.FechaVenta) < fin
                        && c.Estado != "ANULADO" && c.Cobrado
                        && c.TipoComprobante != "NC" && (cajero == null || c.Cajero == cajero))
            .ToListAsync();
        var ventasSistema = comprobantesDia.Sum(c => c.Total);

        var montoInterno = comprobantesDia.Where(c => c.TipoComprobante == "NV").Sum(c => c.Total);
        var montoSunat   = comprobantesDia.Where(c => c.TipoComprobante is "BI" or "FI").Sum(c => c.Total);

        // Desglose por forma de pago real de cada comprobante — Mixto se reparte entre
        // efectivo y yape según MontoEfectivoMixto (el resto del total es Yape/Plin).
        decimal ventasEfectivo = 0, ventasYape = 0, ventasOtros = 0;
        foreach (var c in comprobantesDia)
        {
            switch (c.MetodoPago)
            {
                case MetodoPago.Efectivo:
                    ventasEfectivo += c.Total;
                    break;
                case MetodoPago.YapePlin:
                    ventasYape += c.Total;
                    break;
                case MetodoPago.Mixto:
                    var parteEfectivo = c.MontoEfectivoMixto ?? 0;
                    ventasEfectivo += parteEfectivo;
                    ventasYape     += c.Total - parteEfectivo;
                    break;
                default: // Transferencia (legado, ya no seleccionable) u otro caso no contemplado
                    ventasOtros += c.Total;
                    break;
            }
        }

        var ventasPorAmbiente = comprobantesDia
            .GroupBy(c => c.TipoAmbiente)
            .Select(g =>
            {
                decimal ef = 0, yp = 0;
                foreach (var c in g)
                {
                    switch (c.MetodoPago)
                    {
                        case MetodoPago.YapePlin:
                            yp += c.Total;
                            break;
                        case MetodoPago.Mixto:
                            var parteEf = c.MontoEfectivoMixto ?? 0;
                            ef += parteEf;
                            yp += c.Total - parteEf;
                            break;
                        default:
                            ef += c.Total;
                            break;
                    }
                }
                return new VentaAmbienteDto { Ambiente = g.Key, Total = g.Sum(c => c.Total), TotalEfectivo = ef, TotalYape = yp };
            })
            .OrderByDescending(v => v.Total)
            .ToList();

        var montoAnulado = await _db.Comprobantes.AsNoTracking()
            .Where(c => c.FechaEmision >= inicio && c.FechaEmision < fin && c.Estado == "ANULADO"
                        && c.TipoComprobante != "NC" && (cajero == null || c.Cajero == cajero))
            .SumAsync(c => c.Total);

        // Efectivo/Yape/Transferencia contado y Diferencia vienen del cierre físico del
        // día — NO se filtran por cajero, siempre es el total del día completo.
        var efectivo      = cierre?.EfectivoFisico ?? 0;
        var yape          = cierre?.YapeFisico ?? 0;
        var transferencia = cierre?.TransferenciaFisico ?? 0;

        var (difEfectivo, difYape) = DiferenciaCierreCaja.Calcular(cierre);

        return new LiquidacionCajaDto
        {
            Fecha                = fecha,
            TieneApertura        = apertura is not null,
            MontoApertura        = apertura?.MontoInicial ?? 0,
            VentasSistema        = ventasSistema,
            EgresosCajaChica     = egresos,
            TieneCierre          = cierre is not null,
            EfectivoContado      = efectivo,
            YapeContado          = yape,
            TransferenciaContado = transferencia,
            TotalContado         = efectivo + yape + transferencia,
            Diferencia           = cierre?.Diferencia ?? 0,
            DiferenciaEfectivo   = difEfectivo,
            DiferenciaYape       = difYape,
            EstadoCaja          = cierre is not null ? "Cerrada" : apertura is not null ? "Abierta" : "Sin apertura",
            IngresoTotal         = items.Sum(i => i.Ingreso),
            CostoTotal           = itemsConCosto.Count > 0 ? itemsConCosto.Sum(i => i.Costo) : null,
            UtilidadTotal        = itemsConCosto.Count > 0 ? itemsConCosto.Sum(i => i.Utilidad) : null,
            VentasEfectivo       = ventasEfectivo,
            VentasYape           = ventasYape,
            VentasOtros          = ventasOtros,
            MontoInterno         = montoInterno,
            MontoSunat           = montoSunat,
            MontoAnulado         = montoAnulado,
            VentasPorAmbiente    = ventasPorAmbiente,
            EgresosDetalle       = egresosLista.Select(e => new EgresoLiquidacionDto
            {
                Concepto    = e.Concepto,
                Monto       = e.Monto,
                Responsable = e.Responsable,
            }).ToList(),
            Items                = items,
        };
    }

    // ── Ventas por cajero/mesero ─────────────────────────────────────────────

    public async Task<ReportePersonalDto> ReportePersonalAsync(string desde, string hasta)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        var comprobantes = await _db.Comprobantes.AsNoTracking()
            .Where(c => c.FechaVenta >= inicio && c.FechaVenta < fin && c.Estado != "ANULADO"
                        && c.TipoComprobante != "NC")
            .Select(c => new { c.Cajero, c.Total })
            .ToListAsync();

        var porCajero = comprobantes
            .GroupBy(c => c.Cajero ?? "Sin identificar")
            .Select(g => new VentasPorCajeroDto
            {
                Cajero         = g.Key,
                CantidadVentas = g.Count(),
                MontoTotal     = g.Sum(c => c.Total),
            })
            .OrderByDescending(v => v.MontoTotal)
            .ToList();

        return new ReportePersonalDto
        {
            Desde      = desde,
            Hasta      = hasta,
            MontoTotal = porCajero.Sum(v => v.MontoTotal),
            Detalle    = porCajero,
        };
    }

    /// <summary>Nombres completos de usuarios activos, para poblar el selector de "cajero" en
    /// los reportes. Mismo formato que Comprobante.Cajero (Empleado.Nombres + Apellidos).</summary>
    public async Task<List<string>> ObtenerCajerosAsync()
    {
        return await _db.Usuarios.AsNoTracking()
            .Include(u => u.Empleado)
            .Where(u => u.Activo)
            .Select(u => u.Empleado.Nombres + " " + u.Empleado.Apellidos)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync();
    }

    // ── Catálogo de precios vigentes ─────────────────────────────────────────

    public async Task<CatalogoDto> ObtenerCatalogoAsync()
    {
        var tienda = await _db.Productos.AsNoTracking()
            .Where(p => p.Activo)
            .Select(p => new CatalogoItemDto { Nombre = p.Nombre, Precio = p.Precio })
            .ToListAsync();

        var comedor = await _db.ItemsMenu.AsNoTracking()
            .Include(i => i.Categoria)
            .Where(i => i.Activo)
            .Select(i => new CatalogoItemDto { Nombre = i.Nombre, Categoria = i.Categoria.Nombre, Precio = i.Precio })
            .ToListAsync();

        var baniosTipos = await _db.TiposServicio.AsNoTracking()
            .Where(t => t.Activo)
            .Select(t => new CatalogoItemDto { Nombre = t.Nombre, Categoria = "Individual", Precio = t.PrecioPorPersona })
            .ToListAsync();

        var baniosPaquetes = await _db.PaquetesBanio.AsNoTracking()
            .Where(p => p.Activo)
            .Select(p => new CatalogoItemDto { Nombre = p.Nombre, Categoria = "Paquete", Precio = p.Precio })
            .ToListAsync();

        var habitaciones = await _db.Habitaciones.AsNoTracking()
            .Where(h => h.Activo)
            .Select(h => new CatalogoItemDto { Nombre = h.Nombre, Precio = h.Precio })
            .ToListAsync();

        return new CatalogoDto
        {
            Tienda       = tienda,
            Comedor      = comedor,
            Banios       = baniosTipos.Concat(baniosPaquetes).ToList(),
            Habitaciones = habitaciones,
        };
    }

    // ── Pagos por QR (Yape/Plin) ──────────────────────────────────────────────

    /// <summary>Acumulado de lo cobrado por Yape/Plin en un rango de fechas arbitrario.
    /// Incluye tanto comprobantes 100% QR como la porción QR de pagos Mixto — el reporte
    /// anterior (mensual, solo MetodoPago == YapePlin) subestimaba el total real porque
    /// ignoraba los pagos divididos efectivo + Yape.</summary>
    public async Task<ReportePagoQrDto> ReportePagoQrAsync(string desde, string hasta, string? cajero = null)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        var comprobantes = await _db.Comprobantes.AsNoTracking()
            .Where(c => (c.FechaCobro ?? c.FechaVenta) >= inicio && (c.FechaCobro ?? c.FechaVenta) < fin &&
                        c.Estado != "ANULADO" && c.Cobrado && c.TipoComprobante != "NC" &&
                        (c.MetodoPago == MetodoPago.YapePlin || c.MetodoPago == MetodoPago.Mixto) &&
                        (cajero == null || c.Cajero == cajero))
            .OrderBy(c => c.FechaCobro ?? c.FechaVenta)
            .ToListAsync();

        var detalle = comprobantes.Select(c => new DetallePagoQrDto
        {
            ComprobanteId    = c.ComprobanteId,
            NumeroFormateado = $"{c.Serie}-{c.Numero:D5}",
            TipoComprobante  = c.TipoComprobante,
            TipoAmbiente     = c.TipoAmbiente,
            ClienteNombre    = c.ClienteNombre ?? c.ClienteRazonSocial,
            NumeroOperacionQr = c.NumeroOperacionQr,
            ImagenQr          = c.ImagenQr,
            MontoYape        = c.MetodoPago == MetodoPago.Mixto ? c.Total - (c.MontoEfectivoMixto ?? 0) : c.Total,
            EsMixto          = c.MetodoPago == MetodoPago.Mixto,
            FechaEmision     = c.FechaEmision,
            Cajero           = c.Cajero,
        }).ToList();

        return new ReportePagoQrDto
        {
            Desde              = desde,
            Hasta              = hasta,
            TotalTransacciones = detalle.Count,
            MontoTotal         = detalle.Sum(d => d.MontoYape),
            Detalle            = detalle,
        };
    }

    // ── Reporte de comandas ───────────────────────────────────────────────────

    public async Task<ReporteComandasDto> ReporteComandasAsync(string desde, string hasta)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        var ordenes = await _db.Ordenes.AsNoTracking()
            .Include(o => o.Mesa)
            .Include(o => o.Usuario).ThenInclude(u => u.Empleado)
            .Include(o => o.Detalles)
            .Where(o => o.FechaApertura >= inicio && o.FechaApertura < fin)
            .OrderByDescending(o => o.FechaApertura)
            .ToListAsync();

        // Cargar navegaciones de detalles por separado para evitar conflictos de múltiples ThenInclude
        var ordenIds = ordenes.Select(o => o.OrdenId).ToList();
        var detallesConNav = await _db.OrdenDetalles.AsNoTracking()
            .Include(d => d.ItemMenu)
            .Include(d => d.Producto)
            .Include(d => d.Comprobante)
            .Where(d => ordenIds.Contains(d.OrdenId))
            .ToListAsync();

        var detallesPorOrden = detallesConNav.GroupBy(d => d.OrdenId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var detalle = ordenes.Select(o =>
        {
            var dets = detallesPorOrden.TryGetValue(o.OrdenId, out var d) ? d : [];
            return new ComandaDetalleDto
            {
                OrdenId          = o.OrdenId,
                NumeroMesa       = o.Mesa?.Numero ?? 0,
                Mozo             = $"{o.Usuario.Empleado.Nombres} {o.Usuario.Empleado.Apellidos}".Trim(),
                Items            = dets
                    .Where(d => d.ItemMenu != null || d.Producto != null)
                    .GroupBy(d => d.ItemMenu != null ? (d.ItemMenu.Descripcion ?? d.ItemMenu.Nombre) : d.Producto!.Nombre)
                    .Select(g => $"{g.Sum(d => d.Cantidad)}x {g.Key}")
                    .ToList(),
                NumeroComprobante = dets
                    .Where(d => d.Comprobante != null)
                    .Select(d => $"{d.Comprobante!.Serie}-{d.Comprobante.Numero:D8}")
                    .FirstOrDefault(),
                FechaApertura    = o.FechaApertura,
                FechaCierre      = o.FechaCierre,
                DuracionMinutos  = o.FechaCierre.HasValue
                    ? Math.Round((decimal)(o.FechaCierre.Value - o.FechaApertura).TotalMinutes, 1)
                    : null,
                CantidadItems    = dets.Sum(d => d.Cantidad),
                Total            = o.Total,
                Estado              = o.Estado.ToString(),
                MotivoCancelacion   = o.MotivoCancelacion,
            };
        }).ToList();

        var duraciones = detalle.Where(d => d.DuracionMinutos.HasValue).Select(d => d.DuracionMinutos!.Value).ToList();

        return new ReporteComandasDto
        {
            Desde                 = desde,
            Hasta                 = hasta,
            TotalComandas         = detalle.Count,
            TiempoPromedioMinutos = duraciones.Count > 0 ? Math.Round(duraciones.Average(), 1) : 0,
            Detalle               = detalle,
        };
    }

    // ── Cuentas por cobrar ────────────────────────────────────────────────────

    public async Task<ReporteCuentasPorCobrarDto> ReporteCuentasPorCobrarAsync()
    {
        var hoyUtc = DateTime.UtcNow;

        var comprobantes = await _db.Comprobantes.AsNoTracking()
            .Where(c => !c.Cobrado && c.Estado != "ANULADO")
            .OrderBy(c => c.FechaEmision)
            .ToListAsync();

        var detalle = comprobantes.Select(c => new CuentaPorCobrarDto
        {
            ComprobanteId    = c.ComprobanteId,
            Numero           = $"{c.Serie}-{c.Numero:D8}",
            TipoComprobante  = c.TipoComprobante,
            TipoAmbiente     = c.TipoAmbiente,
            ClienteNombre    = c.ClienteRazonSocial ?? c.ClienteNombre,
            ClienteDocumento = c.ClienteRuc ?? c.ClienteDni,
            Cajero           = c.Cajero,
            Total            = c.Total,
            FechaEmision     = c.FechaEmision,
            DiasEnDeuda      = (int)(hoyUtc - c.FechaEmision).TotalDays,
            Estado           = c.Estado,
        }).ToList();

        return new ReporteCuentasPorCobrarDto
        {
            TotalPendientes = detalle.Count,
            MontoTotal      = detalle.Sum(d => d.Total),
            Detalle         = detalle,
        };
    }

    // ── Stock mínimo ──────────────────────────────────────────────────────────

    public async Task<ReporteStockMinimoDto> ReporteStockMinimoAsync()
    {
        var insumos = await _db.Insumos.AsNoTracking()
            .Where(i => i.Activo && i.StockMinimo > 0 && i.StockActual <= i.StockMinimo)
            .Select(i => new StockBajoDto { Nombre = i.Nombre, Unidad = i.Unidad, StockActual = i.StockActual, StockMinimo = i.StockMinimo })
            .ToListAsync();

        var productos = await _db.Productos.AsNoTracking()
            .Where(p => p.Activo && p.StockMinimo > 0 && p.Stock <= p.StockMinimo)
            .Select(p => new StockBajoDto { Nombre = p.Nombre, Unidad = null, StockActual = p.Stock, StockMinimo = p.StockMinimo })
            .ToListAsync();

        return new ReporteStockMinimoDto { Insumos = insumos, Productos = productos };
    }

    // ── Reporte desglosado (mensual/semanal) ─────────────────────────────────
    //
    // Reproduce el Excel manual "REPORTE DESGLOSADO" que se armaba a mano cada mes, con lo
    // que sí vive en el sistema:
    //   - Ingresos por rubro y cuadre de caja, día por día (comprobantes + apertura/cierre).
    //   - Egresos "administrativos" = EgresoCajaChica que no viene de pagar una Compra.
    //   - Gastos a proveedor = solo Compras registradas como FACTURA (compras informales sin
    //     factura, o sin proveedor/rubro claro, se quedan fuera para completarse a mano —
    //     igual que "Servicios higiénicos" y "Tesorería", que no tienen ningún registro en el
    //     sistema y el frontend los deja en blanco).
    public async Task<ReporteDesglosadoDto> ReporteDesglosadoAsync(string desde, string hasta)
    {
        var inicio = ParseDia(desde).inicio;
        var fin    = ParseDia(hasta).fin;

        // Igual que ReporteCajaAsync: Apertura/Cierre.Fecha es solo una "clave de día"
        // (medianoche, sin la hora real de apertura/cierre), por eso se comparan por Date.
        var aperturas = await _db.AperturasCaja.AsNoTracking()
            .Where(a => a.Fecha.Date >= inicio.Date && a.Fecha.Date < fin.Date)
            .ToListAsync();
        var cierres = await _db.CierresCaja.AsNoTracking()
            .Where(c => c.Fecha.Date >= inicio.Date && c.Fecha.Date < fin.Date)
            .ToListAsync();
        var egresosCajaChica = await _db.EgresosCajaChica.AsNoTracking()
            .Where(e => e.Fecha >= inicio && e.Fecha < fin)
            .ToListAsync();
        var ventasRaw = await _db.Comprobantes.AsNoTracking()
            .Where(c => (c.FechaCobro ?? c.FechaVenta) >= inicio && (c.FechaCobro ?? c.FechaVenta) < fin
                        && c.Estado != "ANULADO" && c.Cobrado && c.TipoComprobante != "NC")
            .Select(c => new { Fecha = c.FechaCobro ?? c.FechaVenta, c.TipoAmbiente, c.Total })
            .ToListAsync();

        // Apertura/Cierre.Fecha ya es una clave de día — se agrupa tal cual. Egresos y ventas son
        // instantes reales (DateTime.UtcNow): PeruTime.BusinessDay, no DateOnly.FromDateTime crudo,
        // o una venta de las 7pm-12am hora Perú (ya "mañana" en UTC) cae en el día siguiente.
        var diasConDatos = new SortedSet<DateOnly>(
            aperturas.Select(a => DateOnly.FromDateTime(a.Fecha))
            .Concat(cierres.Select(c => DateOnly.FromDateTime(c.Fecha)))
            .Concat(egresosCajaChica.Select(e => PeruTime.BusinessDay(e.Fecha)))
            .Concat(ventasRaw.Select(v => PeruTime.BusinessDay(v.Fecha))));

        var ingresos = diasConDatos.Select(fecha =>
        {
            var apertura  = aperturas.FirstOrDefault(a => DateOnly.FromDateTime(a.Fecha) == fecha);
            var cierre    = cierres.FirstOrDefault(c => DateOnly.FromDateTime(c.Fecha) == fecha);
            var egresoDia = egresosCajaChica.Where(e => PeruTime.BusinessDay(e.Fecha) == fecha).Sum(e => e.Monto);
            var ventasDia = ventasRaw.Where(v => PeruTime.BusinessDay(v.Fecha) == fecha).ToList();

            decimal PorAmbiente(string ambiente) => ventasDia.Where(v => v.TipoAmbiente == ambiente).Sum(v => v.Total);
            var restaurant = PorAmbiente("comedor");
            var banios     = PorAmbiente("banio");
            var tienda     = PorAmbiente("tienda");
            var hospedaje  = PorAmbiente("habitacion");

            var saldoInicial = apertura?.MontoInicial ?? 0;
            var diferencia   = cierre?.Diferencia ?? 0;

            var (difEfectivo, difYape) = DiferenciaCierreCaja.Calcular(cierre);
            var conDesglose = difEfectivo is not null; // false: sin cierre o cierre viejo sin desglose por método

            // Las columnas Efectivo y Yape son lo que REGISTRÓ EL SISTEMA, sin la diferencia: el sobrante
            // o faltante vive solo en sus columnas (Faltante/Sobrante y las diferencias por método). Si
            // aquí fuera lo contado, la diferencia quedaría adentro y el neto la sumaría otra vez.
            // Un cierre viejo (sin desglose por método) no guardó lo del sistema por método: se muestra lo contado.
            var efectivo = cierre is null ? 0 : (conDesglose ? cierre.EfectivoSistema : cierre.EfectivoFisico);
            var yape     = cierre is null ? 0 : (conDesglose ? cierre.YapeSistema : cierre.YapeFisico);

            // Los netos son lo que realmente quedó contado, una sola vez: la diferencia ya está dentro de
            // lo contado, no se vuelve a sumar. EfectivoFisico es lo que quedó en la caja al cierre, ya
            // después de pagar los egresos de caja chica (restarlos de nuevo sería doble descuento);
            // se le quita el saldo inicial, que ya estaba antes de las ventas y no es ingreso de hoy.
            // Para un cierre con desglose esto es: Efectivo − Egreso + Dif. Efectivo (y Yape + Dif. Yape).
            var netoEfectivo = (cierre?.EfectivoFisico ?? 0) - saldoInicial;
            var netoYape     = (cierre?.YapeFisico ?? 0) + (cierre?.TransferenciaFisico ?? 0);

            return new IngresoDiarioDesglosadoDto
            {
                Fecha           = fecha,
                Restaurant      = restaurant,
                BaniosTermales  = banios,
                Tienda          = tienda,
                Hospedaje       = hospedaje,
                TotalRegistrado = restaurant + banios + tienda + hospedaje,
                TieneApertura   = apertura is not null,
                SaldoInicial    = saldoInicial,
                TieneCierre     = cierre is not null,
                Efectivo        = efectivo,
                Yape            = yape,
                NetoYape        = netoYape,
                Egreso          = egresoDia,
                Faltante        = cierre is not null && diferencia < 0 ? Math.Abs(diferencia) : null,
                Sobrante        = cierre is not null && diferencia > 0 ? diferencia : null,
                DiferenciaEfectivo = difEfectivo,
                DiferenciaYape     = difYape,
                NetoEfectivo    = netoEfectivo,
                NetoTotal       = netoEfectivo + netoYape,
            };
        }).ToList();

        // ── Egresos administrativos (caja chica que no paga una Compra) ─────────
        var administrativos = egresosCajaChica
            .Where(e => e.CompraId == null)
            .OrderBy(e => e.Fecha)
            .Select(e => new EgresoAdministrativoDesgloseDto
            {
                Fecha       = PeruTime.BusinessDay(e.Fecha),
                Concepto    = e.Concepto,
                Monto       = e.Monto,
                Responsable = e.Responsable,
            }).ToList();

        // ── Compras facturadas, por rubro (según el insumo/producto de sus líneas) ──
        // FechaEmision es la fecha de la factura (sin hora) — clave de día, no instante real;
        // se compara con RangoClaveDia (sin el +5h de ParseDia) igual que en ReporteComprasAsync.
        var (comprasInicio, comprasFin) = RangoClaveDia(desde, hasta);
        var compras = await _db.Compras.AsNoTracking()
            .Include(c => c.Proveedor)
            .Include(c => c.Detalles).ThenInclude(d => d.Insumo)
            .Where(c => c.FechaEmision >= comprasInicio && c.FechaEmision < comprasFin
                        && c.Estado != "ANULADA" && c.TipoComprobante == "FACTURA")
            .OrderBy(c => c.FechaEmision)
            .ToListAsync();

        var rubroLabel = new Dictionary<string, string>
        {
            ["tienda"] = "Tienda", ["comedor"] = "Restaurante", ["banio"] = "Pozas", ["habitacion"] = "Hospedaje",
        };

        // Una compra puede traer líneas de más de un rubro (raro, pero posible) — se le asigna
        // el rubro con mayor monto entre sus líneas, no se parte la factura entre varios.
        string RubroDeCompra(Entities.Models.Compras.Compra c) => c.Detalles
            .GroupBy(d => d.ProductoId != null ? "tienda" : d.Insumo?.TipoAmbiente ?? "")
            .Where(g => !string.IsNullOrEmpty(g.Key))
            .Select(g => new { Rubro = g.Key, Monto = g.Sum(d => d.Total) })
            .OrderByDescending(g => g.Monto)
            .Select(g => g.Rubro)
            .FirstOrDefault() ?? "";

        var comprasFacturadas = compras
            .Select(c => new { Compra = c, Rubro = RubroDeCompra(c) })
            .Where(x => rubroLabel.ContainsKey(x.Rubro))
            .Select(x => new GastoProveedorDesgloseDto
            {
                Rubro           = rubroLabel[x.Rubro],
                Proveedor       = x.Compra.Proveedor?.RazonSocial ?? x.Compra.NombreProveedorManual ?? "Sin proveedor",
                Fecha           = DateOnly.FromDateTime(x.Compra.FechaEmision),
                TipoComprobante = x.Compra.TipoComprobante,
                Serie           = x.Compra.Serie,
                Numero          = x.Compra.Numero,
                Total           = x.Compra.Total,
            })
            .OrderBy(g => g.Rubro).ThenBy(g => g.Proveedor).ThenBy(g => g.Fecha)
            .ToList();

        var totalIngresos        = ingresos.Sum(i => i.TotalRegistrado);
        var totalAdministrativos = administrativos.Sum(a => a.Monto);
        var totalCompras         = comprasFacturadas.Sum(g => g.Total);

        return new ReporteDesglosadoDto
        {
            Desde                       = desde,
            Hasta                       = hasta,
            Ingresos                    = ingresos,
            EgresosAdministrativos      = administrativos,
            TotalEgresosAdministrativos = totalAdministrativos,
            ComprasFacturadas           = comprasFacturadas,
            TotalComprasFacturadas      = totalCompras,
            TotalIngresos               = totalIngresos,
            TotalEgresos                = totalAdministrativos + totalCompras,
            Utilidad                    = totalIngresos - totalAdministrativos - totalCompras,
        };
    }
}
