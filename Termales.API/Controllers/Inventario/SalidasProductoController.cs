using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Termales.API.Authorization;
using Termales.BLL.Interfaces;
using Termales.BLL.Interfaces.Inventario;
using Termales.Common.DTOs.Inventario;

namespace Termales.API.Controllers.Inventario;

[ApiController]
[Route("api/inventario/productos")]
[Authorize(Roles = Modulos.Operaciones)]
public class SalidasProductoController : ControllerBase
{
    private readonly ISalidaProductoService _service;
    private readonly IReciboPrinterService _reciboPrinter;

    public SalidasProductoController(ISalidaProductoService service, IReciboPrinterService reciboPrinter)
    {
        _service = service;
        _reciboPrinter = reciboPrinter;
    }

    // Responsable del ticket = usuario logueado (mismo claim que usa Comprobantes para el cajero).
    private string Responsable() =>
        User.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Name)?.Value
        ?? User.Identity?.Name ?? "Sistema";

    // El ticket NO se imprime al registrar: el front lo muestra primero y el usuario decide imprimirlo
    // (en el navegador, como en Facturación; este endpoint queda para imprimirlo por la impresora del servidor).
    private static IEnumerable<(decimal Cantidad, string Descripcion)> Items(IEnumerable<SalidaProductoDto> salidas) =>
        salidas.Select(s => ((decimal)s.Cantidad, s.NombreProducto));

    [HttpPost("salidas/ticket/{ticketNumero:int}/imprimir")]
    public async Task<IActionResult> ImprimirTicket(int ticketNumero)
    {
        var salidas = (await _service.ObtenerPorTicketAsync(ticketNumero)).ToList();
        if (salidas.Count == 0) return NotFound(new { mensaje = "Ticket no encontrado" });
        var p = salidas[0];
        await _reciboPrinter.ImprimirSalidaInventarioAsync(
            ticketNumero, p.Fecha, p.Motivo, p.RegistradoPor, p.Observacion, Items(salidas));
        return Ok(new { mensaje = "Ticket enviado a la impresora" });
    }

    [HttpGet("{productoId:int}/salidas")]
    public async Task<IActionResult> ObtenerSalidas(int productoId)
    {
        var salidas = await _service.ObtenerPorProductoAsync(productoId);
        return Ok(salidas);
    }

    [HttpPost("{productoId:int}/salidas")]
    public async Task<IActionResult> RegistrarSalida(int productoId, [FromBody] RegistrarSalidaProductoDto dto)
    {
        dto.ProductoId = productoId;
        try
        {
            var salida = await _service.RegistrarAsync(dto, Responsable());
            return Ok(salida);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { mensaje = ex.Message });
        }
    }

    [HttpPost("salidas/lote")]
    public async Task<IActionResult> RegistrarLote([FromBody] RegistrarSalidaProductoLoteDto dto)
    {
        try
        {
            var salidas = (await _service.RegistrarLoteAsync(dto, Responsable())).ToList();
            return Ok(salidas);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { mensaje = ex.Message });
        }
    }

    [HttpGet("salidas/siguiente-ticket")]
    public async Task<IActionResult> SiguienteTicket() =>
        Ok(new { ticketNumero = await _service.SiguienteTicketAsync() });

    [HttpGet("salidas/historial")]
    public async Task<IActionResult> Historial(
        [FromQuery] DateTime? desde,
        [FromQuery] DateTime? hasta,
        [FromQuery] int? productoId,
        [FromQuery] string? motivo)
    {
        var salidas = await _service.ObtenerHistorialAsync(desde, hasta, productoId, motivo);
        return Ok(salidas);
    }
}
