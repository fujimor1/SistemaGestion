using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Termales.API.Authorization;
using Termales.BLL.Interfaces;
using Termales.BLL.Interfaces.Inventario;
using Termales.Common.DTOs.Inventario;
using Termales.Common.Utils;

namespace Termales.API.Controllers.Inventario;

[ApiController]
[Route("api/inventario/[controller]")]
[Authorize(Roles = Modulos.Operaciones)]
public class InsumosController : ControllerBase
{
    private readonly IInsumoService _service;
    private readonly IEntradaInsumoService _entradaService;
    private readonly ISalidaInsumoService _salidaService;
    private readonly IReciboPrinterService _reciboPrinter;

    public InsumosController(
        IInsumoService service, IEntradaInsumoService entradaService,
        ISalidaInsumoService salidaService, IReciboPrinterService reciboPrinter)
    {
        _service = service;
        _entradaService = entradaService;
        _salidaService = salidaService;
        _reciboPrinter = reciboPrinter;
    }

    // Responsable = usuario logueado (claim "name" del JWT), igual que en Comprobantes y en las salidas de tienda.
    // User.Identity.Name viene vacío con nuestro token, y las salidas quedaban como "Sistema"/sin responsable.
    private string Responsable() =>
        User.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Name)?.Value
        ?? User.Identity?.Name ?? "Sistema";

    [HttpGet("{ambiente}")]
    public async Task<IActionResult> ObtenerPorAmbiente(string ambiente)
    {
        var insumos = await _service.ObtenerPorAmbienteAsync(ambiente);
        return Ok(insumos);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> ObtenerPorId(int id)
    {
        var insumo = await _service.ObtenerPorIdAsync(id);
        return insumo is null ? NotFound() : Ok(insumo);
    }

    [HttpPost]
    public async Task<IActionResult> Crear([FromBody] CrearInsumoDto dto)
    {
        var insumo = await _service.CrearAsync(dto);
        return CreatedAtAction(nameof(ObtenerPorId), new { id = insumo.InsumoId }, insumo);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Actualizar(int id, [FromBody] ActualizarInsumoDto dto)
    {
        var insumo = await _service.ActualizarAsync(id, dto);
        return insumo is null ? NotFound() : Ok(insumo);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Eliminar(int id)
    {
        var ok = await _service.EliminarAsync(id);
        return ok ? NoContent() : NotFound();
    }

    // ── Entradas ──────────────────────────────────────────────────────────────

    [HttpGet("{id:int}/entradas")]
    public async Task<IActionResult> ObtenerEntradas(int id)
    {
        var entradas = await _entradaService.ObtenerPorInsumoAsync(id);
        return Ok(entradas);
    }

    [HttpPost("{id:int}/entradas")]
    public async Task<IActionResult> RegistrarEntrada(int id, [FromBody] RegistrarEntradaInsumoDto dto)
    {
        dto.InsumoId = id;
        var entrada = await _entradaService.RegistrarAsync(dto);
        return Ok(entrada);
    }

    // ── Salidas ───────────────────────────────────────────────────────────────

    [HttpGet("{id:int}/salidas")]
    public async Task<IActionResult> ObtenerSalidas(int id)
    {
        var salidas = await _salidaService.ObtenerPorInsumoAsync(id);
        return Ok(salidas);
    }

    [HttpPost("{id:int}/salidas")]
    public async Task<IActionResult> RegistrarSalida(int id, [FromBody] RegistrarSalidaInsumoDto dto)
    {
        dto.InsumoId = id;
        try
        {
            var salida = await _salidaService.RegistrarAsync(dto, Responsable());
            return Ok(salida);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { mensaje = ex.Message });
        }
    }

    [HttpGet("salidas/siguiente-ticket")]
    public async Task<IActionResult> SiguienteTicket() =>
        Ok(new { ticketNumero = await _salidaService.SiguienteTicketAsync() });

    [HttpGet("salidas/historial")]
    public async Task<IActionResult> HistorialSalidas(
        [FromQuery] DateTime? desde, [FromQuery] DateTime? hasta,
        [FromQuery] int? insumoId, [FromQuery] string? motivo)
    {
        var d = PeruTime.DayRange((desde ?? PeruTime.Today().AddDays(-30)).Date).inicio;
        var h = PeruTime.DayRange((hasta ?? PeruTime.Today()).Date).fin;
        var salidas = await _salidaService.ObtenerHistorialAsync(d, h, insumoId, motivo);
        return Ok(salidas);
    }

    [HttpPost("salidas/lote")]
    public async Task<IActionResult> RegistrarSalidaLote([FromBody] RegistrarSalidaLoteDto dto)
    {
        if (dto.Lineas is null || dto.Lineas.Count == 0)
            return BadRequest(new { mensaje = "El lote debe tener al menos una línea" });
        try
        {
            var registradoPor = Responsable();
            var resultados = await _salidaService.RegistrarLoteAsync(dto, registradoPor);
            return Ok(resultados);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { mensaje = ex.Message });
        }
    }

    // ── Consumo diario (para la vista del cocinero) ───────────────────────────

    [HttpGet("consumo-diario")]
    public async Task<IActionResult> ConsumoDiario([FromQuery] DateTime? fecha)
    {
        // Se pasa la fecha (o "hoy" en Perú) tal cual: el rango del día de negocio se
        // calcula en el repositorio (PeruTime.DayRange). Ojo: `.ToUniversalTime()` sobre
        // un DateTime sin zona lo convertía asumiendo la zona horaria del SERVIDOR, no
        // la de Perú — podía correr el día si el servidor no está en UTC-5.
        var dia = fecha ?? PeruTime.Today();
        var salidas = await _salidaService.ObtenerPorFechaAsync(dia);
        return Ok(salidas);
    }

    // ── Consumo actual: sale ya mismo, a diferencia del cierre diario que se
    // registra en bloque al final del turno. Emite un ticket de referencia. ──

    [HttpPost("consumo-actual")]
    public async Task<IActionResult> RegistrarConsumoActual([FromBody] RegistrarConsumoActualDto dto)
    {
        if (dto.Items is null || dto.Items.Count == 0)
            return BadRequest(new { mensaje = "Selecciona al menos un insumo" });

        // Verifica que todos tengan stock suficiente ANTES de descontar
        // cualquiera, para no dejar el registro a medias si uno falla.
        foreach (var item in dto.Items)
        {
            var insumo = await _service.ObtenerPorIdAsync(item.InsumoId);
            if (insumo is null)
                return BadRequest(new { mensaje = $"Insumo {item.InsumoId} no encontrado" });
            if (insumo.StockActual < item.Cantidad)
                return BadRequest(new { mensaje = $"Stock insuficiente de {insumo.Nombre}. Disponible: {insumo.StockActual} {insumo.Unidad}" });
        }

        var resultados = new List<Termales.Common.DTOs.Inventario.SalidaInsumoDto>();
        // Un solo ticket (SIP-####) para todo el consumo actual.
        var ticketNumero = await _salidaService.SiguienteTicketAsync();
        foreach (var item in dto.Items)
        {
            var salida = await _salidaService.RegistrarAsync(new RegistrarSalidaInsumoDto
            {
                InsumoId = item.InsumoId,
                Cantidad = item.Cantidad,
                Observacion = $"Consumo actual — {dto.Ambiente}",
            }, Responsable(), ticketNumero);
            resultados.Add(salida);
        }

        var detalle = string.Join("\n", resultados.Select(r => $"{r.NombreInsumo}: {r.Cantidad} {r.Unidad}".Trim()));
        await _reciboPrinter.ImprimirTicketControlAsync($"SALIDA DE INSUMOS - {dto.Ambiente.ToUpperInvariant()}", detalle);

        return Ok(resultados);
    }
}
