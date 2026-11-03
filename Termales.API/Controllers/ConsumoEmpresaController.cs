using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Termales.API.Authorization;
using Termales.BLL.Interfaces;
using Termales.Common.DTOs.Convenio;

namespace Termales.API.Controllers;

/// <summary>Consumo de empresas con convenio (por ejemplo Inaya): se anota por día y se resume
/// en un reporte mensual. No es una venta. Ver ConsumoEmpresaService.</summary>
[ApiController]
[Route("api/consumo-empresa")]
[Authorize(Roles = Modulos.Operaciones)]
public class ConsumoEmpresaController : ControllerBase
{
    private readonly IConsumoEmpresaService _service;

    public ConsumoEmpresaController(IConsumoEmpresaService service) => _service = service;

    private string ObtenerUsuario() =>
        User.FindFirst(JwtRegisteredClaimNames.Name)?.Value
        ?? User.Identity?.Name
        ?? "Desconocido";

    [HttpGet("empresas")]
    public async Task<IActionResult> Empresas() => Ok(await _service.ObtenerEmpresasAsync());

    [HttpGet("catalogo")]
    public async Task<IActionResult> Catalogo() => Ok(await _service.ObtenerCatalogoAsync());

    [HttpGet("dia")]
    public async Task<IActionResult> Dia([FromQuery] int clienteId, [FromQuery] string fecha = "")
    {
        var r = await _service.ObtenerDiaAsync(clienteId, fecha);
        return r.Exito ? Ok(r) : BadRequest(r);
    }

    [HttpPost]
    public async Task<IActionResult> Registrar([FromBody] RegistrarConsumoDto dto)
    {
        var r = await _service.RegistrarAsync(dto, ObtenerUsuario());
        return r.Exito ? Ok(r) : BadRequest(r);
    }

    [HttpPost("{id:int}/anular")]
    public async Task<IActionResult> Anular(int id, [FromBody] AnularConsumoDto dto)
    {
        var r = await _service.AnularAsync(id, dto, ObtenerUsuario());
        return r.Exito ? Ok(r) : BadRequest(r);
    }

    [HttpGet("reporte")]
    public async Task<IActionResult> Reporte([FromQuery] int clienteId, [FromQuery] string mes = "")
    {
        var r = await _service.ObtenerReporteAsync(clienteId, mes);
        return r.Exito ? Ok(r) : BadRequest(r);
    }
}
