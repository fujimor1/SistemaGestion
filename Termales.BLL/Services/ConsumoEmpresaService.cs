using Microsoft.EntityFrameworkCore;
using Termales.BLL.Interfaces;
using Termales.Common.DTOs.Convenio;
using Termales.Common.Utils;
using Termales.Common.Wrappers;
using Termales.DAL.Context;
using Termales.Entities.Models;
using Termales.Entities.Models.Inventario;
using Termales.Entities.Models.Tienda;

namespace Termales.BLL.Services;

public class ConsumoEmpresaService : IConsumoEmpresaService
{
    private readonly TermalesDbContext _db;

    public ConsumoEmpresaService(TermalesDbContext db) => _db = db;

    private static DateOnly HoyPeru() => DateOnly.FromDateTime(PeruTime.Today());

    // ── Empresas y catálogo ──────────────────────────────────────────

    public async Task<List<EmpresaConvenioDto>> ObtenerEmpresasAsync() =>
        (await _db.Clientes.AsNoTracking()
            .Where(c => c.TipoDocumento == "RUC" && c.Activo)
            .OrderBy(c => c.RazonSocial).ThenBy(c => c.Nombres)
            .ToListAsync())
        .Select(Mapear).ToList();

    public async Task<List<CatalogoConsumoItemDto>> ObtenerCatalogoAsync()
    {
        var items = new List<CatalogoConsumoItemDto>();

        items.AddRange((await _db.Productos.AsNoTracking().Where(p => p.Activo).OrderBy(p => p.Nombre).ToListAsync())
            .Select(p => Item("producto", p.ProductoId, p.Nombre, p.Precio)));
        items.AddRange((await _db.ItemsMenu.AsNoTracking().Where(i => i.Activo).OrderBy(i => i.Nombre).ToListAsync())
            .Select(i => Item("item_menu", i.ItemMenuId, i.Nombre, i.Precio)));
        items.AddRange((await _db.Habitaciones.AsNoTracking().Where(h => h.Activo).OrderBy(h => h.Orden).ToListAsync())
            .Select(h => Item("habitacion", h.HabitacionId, h.Nombre, h.Precio)));
        items.AddRange((await _db.TiposServicio.AsNoTracking().Where(t => t.Activo).OrderBy(t => t.Nombre).ToListAsync())
            .Select(t => Item("tipo_servicio", t.TipoServicioId, NombreTipoServicio(t.Nombre), t.PrecioPorPersona)));
        items.AddRange((await _db.PaquetesBanio.AsNoTracking().Where(p => p.Activo).OrderBy(p => p.Nombre).ToListAsync())
            .Select(p => Item("paquete_banio", p.PaqueteBanioId, NombrePaquete(p.Nombre), p.Precio)));

        return items;
    }

    private static CatalogoConsumoItemDto Item(string tipo, int id, string nombre, decimal precio) => new()
    {
        Area = ConsumoEmpresaReglas.AreaDe(tipo)!,
        ReferenciaTipo = tipo,
        ReferenciaId = id,
        Nombre = nombre,
        Precio = precio,
        Unidad = ConsumoEmpresaReglas.UnidadDe(tipo),
    };

    // Los tipos de servicio se cobran por persona y los paquetes por paquete: el nombre lo deja claro.
    private static string NombreTipoServicio(string nombre) => $"{nombre} (por persona)";
    private static string NombrePaquete(string nombre) => $"Paquete: {nombre}";

    // ── Registro por día ─────────────────────────────────────────────

    public async Task<ApiResponse<ConsumoDiaDto>> ObtenerDiaAsync(int clienteId, string fecha)
    {
        var errorFecha = ConsumoEmpresaReglas.ValidarFecha(fecha, HoyPeru(), out var dia);
        if (errorFecha is not null) return ApiResponse<ConsumoDiaDto>.Fallido(errorFecha);
        if (await BuscarEmpresaAsync(clienteId) is null)
            return ApiResponse<ConsumoDiaDto>.Fallido("La empresa no existe o no tiene RUC");

        return ApiResponse<ConsumoDiaDto>.Exitoso(await ArmarDiaAsync(clienteId, dia));
    }

    public async Task<ApiResponse<ConsumoDiaDto>> RegistrarAsync(RegistrarConsumoDto dto, string usuario)
    {
        var errorFecha = ConsumoEmpresaReglas.ValidarFecha(dto.Fecha, HoyPeru(), out var dia);
        if (errorFecha is not null) return ApiResponse<ConsumoDiaDto>.Fallido(errorFecha);

        var empresa = await BuscarEmpresaAsync(dto.ClienteId);
        if (empresa is null)
            return ApiResponse<ConsumoDiaDto>.Fallido("La empresa no existe, está inactiva o no tiene RUC");

        if (dto.Lineas is null || dto.Lineas.Count == 0)
            return ApiResponse<ConsumoDiaDto>.Fallido("Agrega al menos un producto o servicio");
        if (dto.Lineas.Count > ConsumoEmpresaReglas.MaxLineasPorRegistro)
            return ApiResponse<ConsumoDiaDto>.Fallido($"Máximo {ConsumoEmpresaReglas.MaxLineasPorRegistro} líneas por registro");

        // Primero se valida y resuelve TODO; solo si todo está bien se guarda (nunca queda a medias).
        var nuevas = new List<ConsumoEmpresa>();
        foreach (var linea in dto.Lineas)
        {
            var area = ConsumoEmpresaReglas.AreaDe(linea.ReferenciaTipo);
            if (area is null)
                return ApiResponse<ConsumoDiaDto>.Fallido($"Tipo de producto no válido: {linea.ReferenciaTipo}");

            var errorCantidad = ConsumoEmpresaReglas.ValidarCantidad(linea.Cantidad);
            if (errorCantidad is not null) return ApiResponse<ConsumoDiaDto>.Fallido(errorCantidad);

            var resuelto = await ResolverAsync(linea.ReferenciaTipo, linea.ReferenciaId);
            if (resuelto is null)
                return ApiResponse<ConsumoDiaDto>.Fallido("Uno de los productos ya no existe o está inactivo; actualiza la lista");

            nuevas.Add(new ConsumoEmpresa
            {
                ClienteId      = dto.ClienteId,
                Fecha          = dia,
                Area           = area,
                ReferenciaTipo = linea.ReferenciaTipo,
                ReferenciaId   = linea.ReferenciaId,
                Descripcion    = resuelto.Value.Descripcion,
                Cantidad       = linea.Cantidad,
                PrecioUnitario = resuelto.Value.Precio,
                Total          = ConsumoEmpresaReglas.TotalLinea(linea.Cantidad, resuelto.Value.Precio),
                RegistradoPor  = usuario,
            });
        }

        // Segunda pasada: ya está todo validado, recién ahora se descuenta el stock de la tienda.
        // Cada línea de producto genera su salida en el kardex (motivo "Consumo empresa") y queda
        // enlazada a ella, que es lo que permite devolver el stock si luego se anula.
        var productos = new Dictionary<int, Producto>();
        var nombreEmpresa = Mapear(empresa).Nombre;
        foreach (var consumo in nuevas.Where(c => c.ReferenciaTipo == "producto"))
        {
            if (!productos.TryGetValue(consumo.ReferenciaId, out var producto))
            {
                producto = await _db.Productos.FirstAsync(p => p.ProductoId == consumo.ReferenciaId);   // con seguimiento: se modifica
                productos[consumo.ReferenciaId] = producto;
            }

            producto.Stock -= consumo.Cantidad;
            consumo.SalidaProducto = new SalidaProducto
            {
                ProductoId  = producto.ProductoId,
                Cantidad    = consumo.Cantidad,
                Motivo      = ConsumoEmpresaReglas.MotivoSalidaStock,
                Observacion = $"{nombreEmpresa} — consumo del {dia:dd/MM/yyyy}",
            };
        }

        _db.ConsumosEmpresa.AddRange(nuevas);
        await _db.SaveChangesAsync();

        // Lo consumido se registra igual aunque el stock del sistema no alcance (las ventas tampoco lo
        // bloquean): pero queda el aviso, porque un stock negativo significa que el inventario está desfasado.
        var advertencias = productos.Values.Where(p => p.Stock < 0)
            .Select(p => $"El stock de «{p.Nombre}» quedó en {p.Stock}: revisa el inventario.").ToList();

        return ApiResponse<ConsumoDiaDto>.Exitoso(await ArmarDiaAsync(dto.ClienteId, dia, advertencias), "Consumo registrado");
    }

    public async Task<ApiResponse<ConsumoDiaDto>> AnularAsync(int consumoEmpresaId, AnularConsumoDto dto, string usuario)
    {
        var errorMotivo = ConsumoEmpresaReglas.ValidarMotivo(dto.Motivo);
        if (errorMotivo is not null) return ApiResponse<ConsumoDiaDto>.Fallido(errorMotivo);

        var consumo = await _db.ConsumosEmpresa.FirstOrDefaultAsync(c => c.ConsumoEmpresaId == consumoEmpresaId);
        if (consumo is null) return ApiResponse<ConsumoDiaDto>.Fallido("No se encontró el consumo");
        if (consumo.Anulado) return ApiResponse<ConsumoDiaDto>.Fallido("Este consumo ya estaba anulado");

        // Si la línea descontó stock, se devuelve. La salida original NO se borra (el historial del kardex
        // sigue siendo verdad): se agrega una entrada que la compensa. Se valora al costo actual del
        // producto y no se toca su precio de compra (a diferencia de una compra real).
        if (consumo.SalidaProductoId is not null)
        {
            var producto = await _db.Productos.FirstOrDefaultAsync(p => p.ProductoId == consumo.ReferenciaId);
            if (producto is null)
                return ApiResponse<ConsumoDiaDto>.Fallido("No se encontró el producto para devolver su stock");

            producto.Stock += consumo.Cantidad;
            var observacion = $"Devolución por anulación de consumo empresa (línea {consumo.ConsumoEmpresaId}): {dto.Motivo.Trim()}";
            _db.EntradasProducto.Add(new EntradaProducto
            {
                ProductoId     = producto.ProductoId,
                Cantidad       = consumo.Cantidad,
                PrecioUnitario = producto.PrecioCompra,
                Total          = Math.Round(consumo.Cantidad * producto.PrecioCompra, 2),
                Observacion    = observacion.Length > 400 ? observacion[..400] : observacion,   // largo de la columna
            });
        }

        consumo.Anulado = true;
        consumo.MotivoAnulacion = dto.Motivo.Trim();
        consumo.AnuladoPor = usuario;
        consumo.FechaAnulacion = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return ApiResponse<ConsumoDiaDto>.Exitoso(await ArmarDiaAsync(consumo.ClienteId, consumo.Fecha), "Consumo anulado");
    }

    // ── Reporte mensual ──────────────────────────────────────────────

    public async Task<ApiResponse<ReporteConsumoEmpresaDto>> ObtenerReporteAsync(int clienteId, string mes)
    {
        var (inicio, fin, errorMes) = ConsumoEmpresaReglas.RangoDelMes(mes);
        if (errorMes is not null) return ApiResponse<ReporteConsumoEmpresaDto>.Fallido(errorMes);

        var empresa = await BuscarEmpresaAsync(clienteId, soloActiva: false);
        if (empresa is null) return ApiResponse<ReporteConsumoEmpresaDto>.Fallido("La empresa no existe o no tiene RUC");

        var lineas = (await _db.ConsumosEmpresa.AsNoTracking()
                .Where(c => c.ClienteId == clienteId && !c.Anulado && c.Fecha >= inicio && c.Fecha < fin)
                .ToListAsync())
            // Por día y, dentro del día, por área en orden fijo (Tienda, Comida, Hospedaje, Baños).
            .OrderBy(c => c.Fecha).ThenBy(c => ConsumoEmpresaReglas.OrdenArea(c.Area)).ThenBy(c => c.ConsumoEmpresaId)
            .ToList();

        var resumen = lineas.Select(l => new ConsumoEmpresaReglas.LineaResumen(l.Fecha, l.Area, l.Total)).ToList();

        return ApiResponse<ReporteConsumoEmpresaDto>.Exitoso(new ReporteConsumoEmpresaDto
        {
            Empresa = Mapear(empresa),
            Mes     = mes,
            Totales = ConsumoEmpresaReglas.Totales(resumen),
            Dias    = ConsumoEmpresaReglas.PorDia(resumen),
            Detalle = lineas.Select(Mapear).ToList(),
        });
    }

    // ── Internos ─────────────────────────────────────────────────────

    /// <summary>La empresa: un cliente con RUC (y, por defecto, activo).</summary>
    private Task<Cliente?> BuscarEmpresaAsync(int clienteId, bool soloActiva = true) =>
        _db.Clientes.AsNoTracking().FirstOrDefaultAsync(c =>
            c.ClienteId == clienteId && c.TipoDocumento == "RUC" && (!soloActiva || c.Activo));

    /// <summary>Nombre y precio normal del sistema para un producto del catálogo; null si no existe o está inactivo.</summary>
    private async Task<(string Descripcion, decimal Precio)?> ResolverAsync(string tipo, int id)
    {
        switch (tipo)
        {
            case "producto":
                var p = await _db.Productos.AsNoTracking().FirstOrDefaultAsync(x => x.ProductoId == id && x.Activo);
                return p is null ? null : (p.Nombre, p.Precio);
            case "item_menu":
                var i = await _db.ItemsMenu.AsNoTracking().FirstOrDefaultAsync(x => x.ItemMenuId == id && x.Activo);
                return i is null ? null : (i.Nombre, i.Precio);
            case "habitacion":
                var h = await _db.Habitaciones.AsNoTracking().FirstOrDefaultAsync(x => x.HabitacionId == id && x.Activo);
                return h is null ? null : (h.Nombre, h.Precio);
            case "tipo_servicio":
                var t = await _db.TiposServicio.AsNoTracking().FirstOrDefaultAsync(x => x.TipoServicioId == id && x.Activo);
                return t is null ? null : (NombreTipoServicio(t.Nombre), t.PrecioPorPersona);
            case "paquete_banio":
                var q = await _db.PaquetesBanio.AsNoTracking().FirstOrDefaultAsync(x => x.PaqueteBanioId == id && x.Activo);
                return q is null ? null : (NombrePaquete(q.Nombre), q.Precio);
            default:
                return null;
        }
    }

    private async Task<ConsumoDiaDto> ArmarDiaAsync(int clienteId, DateOnly dia, List<string>? advertencias = null)
    {
        var lineas = (await _db.ConsumosEmpresa.AsNoTracking()
                .Where(c => c.ClienteId == clienteId && c.Fecha == dia)
                .ToListAsync())
            .OrderBy(c => ConsumoEmpresaReglas.OrdenArea(c.Area)).ThenBy(c => c.ConsumoEmpresaId)
            .ToList();

        return new ConsumoDiaDto
        {
            ClienteId = clienteId,
            Fecha     = dia.ToString("yyyy-MM-dd"),
            Totales   = ConsumoEmpresaReglas.Totales(
                lineas.Where(l => !l.Anulado).Select(l => new ConsumoEmpresaReglas.LineaResumen(l.Fecha, l.Area, l.Total))),
            Lineas    = lineas.Select(Mapear).ToList(),
            Advertencias = advertencias ?? [],
        };
    }

    private static EmpresaConvenioDto Mapear(Cliente c) => new()
    {
        ClienteId = c.ClienteId,
        Ruc       = c.NumeroDocumento,
        Nombre    = string.IsNullOrWhiteSpace(c.RazonSocial) ? $"{c.Nombres} {c.Apellidos}".Trim() : c.RazonSocial!,
    };

    private static ConsumoEmpresaDto Mapear(ConsumoEmpresa c) => new()
    {
        ConsumoEmpresaId = c.ConsumoEmpresaId,
        Fecha            = c.Fecha.ToString("yyyy-MM-dd"),
        Area             = c.Area,
        Descripcion      = c.Descripcion,
        Cantidad         = c.Cantidad,
        PrecioUnitario   = c.PrecioUnitario,
        Total            = c.Total,
        RegistradoPor    = c.RegistradoPor,
        FechaRegistro    = c.FechaRegistro,
        Anulado          = c.Anulado,
        MotivoAnulacion  = c.MotivoAnulacion,
        AnuladoPor       = c.AnuladoPor,
        DescuentaStock   = c.SalidaProductoId is not null,
    };
}
