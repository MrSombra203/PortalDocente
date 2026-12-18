using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortalDocente.Models.ViewModels;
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

    [HttpGet("Crear")]
    public IActionResult Crear()
    {
        if (!User.TryGetDocenteId(out _))
            return Forbid();

        return View(new CursoFormularioViewModel());
    }

    [HttpPost("Crear")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Crear(
        CursoFormularioViewModel modelo, CancellationToken cancellationToken)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        if (!ModelState.IsValid)
            return View(modelo);

        var resultado = await _cursosService.CrearCursoAsync(
            docenteId, modelo.Nombre, modelo.PeriodoAcademico, cancellationToken);
        if (resultado.Error != null)
        {
            ModelState.AddModelError(string.Empty, resultado.Error);
            return View(modelo);
        }

        TempData["Mensaje"] = "El curso se creó correctamente.";
        return RedirectToAction(nameof(Detalle), new { cursoId = resultado.CursoId });
    }

    [HttpGet("{cursoId:guid}")]
    public async Task<IActionResult> Detalle(Guid cursoId, CancellationToken cancellationToken)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        var modelo = await _cursosService.ObtenerDetalleAsync(docenteId, cursoId, cancellationToken);
        return modelo == null ? NotFound() : View(modelo);
    }

    [HttpGet("{cursoId:guid}/Editar")]
    public async Task<IActionResult> Editar(Guid cursoId, CancellationToken cancellationToken)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        var modelo = await _cursosService.ObtenerFormularioEdicionAsync(
            docenteId, cursoId, cancellationToken);
        return modelo == null ? NotFound() : View(modelo);
    }

    [HttpPost("{cursoId:guid}/Editar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Editar(
        Guid cursoId, CursoFormularioViewModel modelo, CancellationToken cancellationToken)
    {
        if (!User.TryGetDocenteId(out var docenteId))
            return Forbid();

        if (await _cursosService.ObtenerFormularioEdicionAsync(
                docenteId, cursoId, cancellationToken) == null)
            return NotFound();

        if (!ModelState.IsValid)
            return View(modelo);

        var resultado = await _cursosService.ActualizarCursoAsync(
            docenteId, cursoId, modelo.Nombre, modelo.PeriodoAcademico, cancellationToken);
        if (resultado.NoEncontrado)
            return NotFound();
        if (resultado.Error != null)
        {
            ModelState.AddModelError(string.Empty, resultado.Error);
            return View(modelo);
        }

        TempData["Mensaje"] = "El curso se actualizó correctamente.";
        return RedirectToAction(nameof(Detalle), new { cursoId });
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
