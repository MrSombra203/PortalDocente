using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortalDocente.Security;
using PortalDocente.Services;

namespace PortalDocente.Controllers;

[Authorize(Roles = ClaimsPrincipalExtensions.RolDocente)]
[Route("Cursos")]
public class CursosController : Controller
{
    private readonly ICursosService _cursosService;

    public CursosController(ICursosService cursosService)
    {
        _cursosService = cursosService;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        return View(await _cursosService.ListarAsync(docenteId, cancellationToken));
    }

    [HttpGet("{cursoId:guid}")]
    public async Task<IActionResult> Detalle(Guid cursoId, CancellationToken cancellationToken)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        var modelo = await _cursosService.ObtenerDetalleAsync(docenteId, cursoId, cancellationToken);
        return modelo == null ? NotFound() : View(modelo);
    }

    [HttpGet("{cursoId:guid}/Asignar")]
    public async Task<IActionResult> Asignar(
        Guid cursoId,
        string? q,
        int pagina = 1,
        Guid? cohorteId = null,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        var modelo = await _cursosService.BuscarEstudiantesAsync(
            docenteId, cursoId, q, pagina, cohorteId, cancellationToken);
        return modelo == null ? NotFound() : View(modelo);
    }

    [HttpPost("{cursoId:guid}/Asignar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Asignar(
        Guid cursoId,
        List<Guid> estudianteIds,
        Guid? cohorteId,
        string? q,
        int pagina = 1,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        var resultado = await _cursosService.AsignarAsync(
            docenteId, cursoId, cohorteId, estudianteIds, cancellationToken);
        if (resultado.Error != null)
        {
            TempData["Error"] = resultado.Error;
            return RedirectToAction(nameof(Asignar), new { cursoId, q, pagina, cohorteId });
        }

        var detalle = resultado.YaAsignados > 0
            ? $" {resultado.YaAsignados} ya pertenecían al curso y no se duplicaron."
            : string.Empty;
        TempData["Mensaje"] = $"Se asignaron {resultado.Asignados} estudiantes correctamente.{detalle}";
        return RedirectToAction(nameof(Detalle), new { cursoId });
    }
}
