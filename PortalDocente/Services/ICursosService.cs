using PortalDocente.Models.ViewModels;

namespace PortalDocente.Services;

public interface ICursosService
{
    Task<CursosIndexViewModel> ListarAsync(
        Guid docenteId, CancellationToken cancellationToken = default);

    Task<CursoFormularioViewModel?> ObtenerFormularioEdicionAsync(
        Guid docenteId, Guid cursoId, CancellationToken cancellationToken = default);

    Task<ResultadoCurso> CrearCursoAsync(
        Guid docenteId,
        string nombre,
        string periodoAcademico,
        CancellationToken cancellationToken = default);

    Task<ResultadoCurso> ActualizarCursoAsync(
        Guid docenteId,
        Guid cursoId,
        string nombre,
        string periodoAcademico,
        CancellationToken cancellationToken = default);

    Task<CursoDetalleViewModel?> ObtenerDetalleAsync(
        Guid docenteId, Guid cursoId, CancellationToken cancellationToken = default);

    Task<AsignarEstudiantesViewModel?> BuscarEstudiantesAsync(
        Guid docenteId,
        Guid cursoId,
        string? busqueda,
        int pagina,
        Guid? cohorteId,
        CancellationToken cancellationToken = default);

    Task<ResultadoAsignacionEstudiantes> AsignarAsync(
        Guid docenteId,
        Guid cursoId,
        Guid? cohorteId,
        IReadOnlyCollection<Guid> estudianteIds,
        CancellationToken cancellationToken = default);
}

public sealed record ResultadoAsignacionEstudiantes(
    int Asignados,
    int YaAsignados,
    string? Error = null);

public sealed record ResultadoCurso(
    Guid? CursoId,
    string? Error = null,
    bool NoEncontrado = false);
