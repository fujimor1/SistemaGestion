using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Termales.API.Authorization;
using Termales.BLL.Interfaces;
using Termales.Common.DTOs;

namespace Termales.API.Controllers;

[ApiController]
[Route("api/reservas-habitacion")]
[Authorize(Roles = Modulos.BaniosHabitaciones)]
public class ReservasHabitacionController : ControllerBase
{
    private readonly IReservaHabitacionService _service;

    public ReservasHabitacionController(IReservaHabitacionService service) => _service = service;

    // Responsable del ticket = usuario logueado (mismo claim que usa Comprobantes para el cajero).
    private string Responsable() =>
        User.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Name)?.Value
        ?? User.Identity?.Name ?? "Sistema";

    [HttpGet]
    public async Task<IActionResult> Listar(
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta,
        [FromQuery] int? estado, [FromQuery] int? habitacionId) =>
        Ok(await _service.ListarAsync(desde, hasta, estado, habitacionId));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> ObtenerPorId(int id)
    {
        var r = await _service.ObtenerPorIdAsync(id);
        return r.Exito ? Ok(r) : NotFound(r);
    }

    [HttpPost]
    public async Task<IActionResult> Crear([FromBody] GuardarReservaHabitacionDto dto)
    {
        var r = await _service.CrearAsync(dto, Responsable());
        return r.Exito ? Ok(r) : BadRequest(r);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Editar(int id, [FromBody] GuardarReservaHabitacionDto dto)
    {
        var r = await _service.EditarAsync(id, dto);
        return r.Exito ? Ok(r) : BadRequest(r);
    }

    [HttpPost("{id:int}/imprimir")]
    public async Task<IActionResult> Imprimir(int id)
    {
        var r = await _service.ImprimirAsync(id);
        return r.Exito ? Ok(r) : NotFound(r);
    }

    [HttpPatch("{id:int}/check-in")]
    public async Task<IActionResult> CheckIn(int id)
    {
        var r = await _service.CheckInAsync(id);
        return r.Exito ? Ok(r) : BadRequest(r);
    }

    [HttpPatch("{id:int}/check-out")]
    public async Task<IActionResult> CheckOut(int id)
    {
        var r = await _service.CheckOutAsync(id);
        return r.Exito ? Ok(r) : BadRequest(r);
    }

    [HttpPatch("{id:int}/cancelar")]
    public async Task<IActionResult> Cancelar(int id)
    {
        var r = await _service.CancelarAsync(id);
        return r.Exito ? Ok(r) : BadRequest(r);
    }
}
