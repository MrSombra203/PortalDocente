using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PortalDocente.Data;
using PortalDocente.Data.Entities;
using PortalDocente.Models.ViewModels;

namespace PortalDocente.Services;

public sealed class CursosService : ICursosService
{
    private const string EstadoActivo = "activo";
    private const int TamanioPagina = 25;

    private readonly PortalDbContext _db;

    public CursosService(PortalDbContext db)
    {
        _db = db;
    }

    public async Task<CursosIndexViewModel> ListarAsync(
        Guid docenteId, CancellationToken cancellationToken = default)
    {
        var cursos = await _db.Cursos
            .AsNoTracking()
            .OrderBy(curso => curso.Nombre)
            .ThenBy(curso => curso.PeriodoAcademico)
            .Select(curso => new CursoResumenViewModel
            {
                Id = curso.Id,
                Nombre = curso.Nombre,
                PeriodoAcademico = curso.PeriodoAcademico
            })
            .ToListAsync(cancellationToken);

        if (cursos.Count == 0)
            return new CursosIndexViewModel();

        var cohortesIds = await CohortesVisibles(docenteId)
            .Select(cohorte => cohorte.Id)
            .ToArrayAsync(cancellationToken);
        var conteos = await _db.CursosEstudiantes
            .AsNoTracking()
            .Where(matricula =>
                cohortesIds.Contains(matricula.CohorteId) &&
                matricula.Estado == EstadoActivo &&
                matricula.Estudiante.Usuario.Activo)
            .GroupBy(matricula => matricula.Cohorte.CursoId)
            .Select(grupo => new
            {
                CursoId = grupo.Key,
                Estudiantes = grupo.Select(matricula => matricula.EstudianteId).Distinct().Count()
            })
            .ToDictionaryAsync(item => item.CursoId, item => item.Estudiantes, cancellationToken);

        foreach (var curso in cursos)
            curso.TotalEstudiantes = conteos.GetValueOrDefault(curso.Id);

        return new CursosIndexViewModel { Cursos = cursos };
    }

    public async Task<CursoDetalleViewModel?> ObtenerDetalleAsync(
        Guid docenteId, Guid cursoId, CancellationToken cancellationToken = default)
    {
        var curso = await _db.Cursos
            .AsNoTracking()
            .Where(item => item.Id == cursoId)
            .Select(item => new { item.Id, item.Nombre, item.PeriodoAcademico })
            .SingleOrDefaultAsync(cancellationToken);
        if (curso == null)
            return null;

        var cohortes = await CohortesVisibles(docenteId)
            .Where(cohorte => cohorte.CursoId == cursoId)
            .OrderBy(cohorte => cohorte.Nombre)
            .Select(cohorte => new CohorteVisible(
                cohorte.Id, cohorte.Nombre, cohorte.DocenteId == docenteId))
            .ToListAsync(cancellationToken);

        var cohorteIds = cohortes.Select(cohorte => cohorte.Id).ToArray();
        var matriculas = cohorteIds.Length == 0
            ? []
            : await _db.CursosEstudiantes
                .AsNoTracking()
                .Where(matricula =>
                    cohorteIds.Contains(matricula.CohorteId) &&
                    matricula.Estado == EstadoActivo &&
                    matricula.Estudiante.Usuario.Activo)
                .Select(matricula => new MatriculaCurso(
                    matricula.CohorteId,
                    matricula.EstudianteId,
                    matricula.Estudiante.Usuario.NombreCompleto,
                    matricula.Estudiante.Usuario.Correo,
                    matricula.Estudiante.CodigoInstitucional))
                .ToListAsync(cancellationToken);

        var actividad = cohorteIds.Length == 0
            ? new Dictionary<(Guid CohorteId, Guid EstudianteId), ActividadCurso>()
            : await _db.Partidas
                .AsNoTracking()
                .Where(partida =>
                    cohorteIds.Contains(partida.Nivel.Escenario.CohorteId) &&
                    partida.Estudiante.Usuario.Activo &&
                    partida.Estudiante.Matriculas.Any(matricula =>
                        matricula.CohorteId == partida.Nivel.Escenario.CohorteId &&
                        matricula.Estado == EstadoActivo))
                .GroupBy(partida => new
                {
                    CohorteId = partida.Nivel.Escenario.CohorteId,
                    partida.EstudianteId
                })
                .Select(grupo => new ActividadCurso(
                    grupo.Key.CohorteId,
                    grupo.Key.EstudianteId,
                    grupo.Count(),
                    grupo.Max(partida => (DateTimeOffset?)partida.FechaCreacion),
                    grupo.Count(partida => partida.Kpi != null),
                    grupo.Where(partida => partida.Kpi != null)
                        .Sum(partida => (decimal?)partida.Kpi!.PuntuacionGlobal) ?? 0m,
                    grupo.Where(partida => partida.Kpi != null)
                        .Select(partida => (decimal?)partida.Kpi!.PuntuacionGlobal)
                        .Average()))
                .ToDictionaryAsync(
                    item => (item.CohorteId, item.EstudianteId),
                    cancellationToken);

        var estudiantesPorCohorte = cohortes.ToDictionary(
            cohorte => cohorte.Id,
            cohorte => (IReadOnlyList<EstudianteCursoViewModel>)matriculas
                .Where(matricula => matricula.CohorteId == cohorte.Id)
                .OrderBy(matricula => matricula.NombreCompleto)
                .Select(matricula =>
                {
                    actividad.TryGetValue((cohorte.Id, matricula.EstudianteId), out var resumen);
                    return new EstudianteCursoViewModel
                    {
                        Id = matricula.EstudianteId,
                        NombreCompleto = matricula.NombreCompleto,
                        Correo = matricula.Correo,
                        CodigoInstitucional = matricula.CodigoInstitucional,
                        Partidas = resumen?.Partidas ?? 0,
                        UltimaActividad = resumen?.UltimaActividad,
                        PromedioPuntuacion = resumen?.PromedioPuntuacion
                    };
                })
                .ToList());

        var estudiantes = matriculas.Select(matricula => matricula.EstudianteId).Distinct().Count();
        var totalPartidas = actividad.Values.Sum(resumen => resumen.Partidas);
        var cantidadKpis = actividad.Values.Sum(resumen => resumen.CantidadKpis);
        var sumaPuntuaciones = actividad.Values.Sum(resumen => resumen.SumaPuntuaciones);

        return new CursoDetalleViewModel
        {
            Id = curso.Id,
            Nombre = curso.Nombre,
            PeriodoAcademico = curso.PeriodoAcademico,
            TotalEstudiantes = estudiantes,
            TotalPartidas = totalPartidas,
            PromedioPuntuacion = cantidadKpis == 0 ? null : sumaPuntuaciones / cantidadKpis,
            Cohortes = cohortes.Select(cohorte => new CohorteCursoViewModel
            {
                Id = cohorte.Id,
                Nombre = cohorte.Nombre,
                PuedeAdministrar = cohorte.PuedeAdministrar,
                Estudiantes = estudiantesPorCohorte.GetValueOrDefault(cohorte.Id, [])
            }).ToList()
        };
    }

    public async Task<AsignarEstudiantesViewModel?> BuscarEstudiantesAsync(
        Guid docenteId,
        Guid cursoId,
        string? busqueda,
        int pagina,
        Guid? cohorteId,
        CancellationToken cancellationToken = default)
    {
        var curso = await _db.Cursos
            .AsNoTracking()
            .Where(item => item.Id == cursoId)
            .Select(item => new { item.Nombre, item.PeriodoAcademico })
            .SingleOrDefaultAsync(cancellationToken);
        if (curso == null)
            return null;

        var cohortesPropias = await _db.Cohortes
            .AsNoTracking()
            .Where(cohorte => cohorte.CursoId == cursoId && cohorte.DocenteId == docenteId)
            .OrderBy(cohorte => cohorte.Nombre)
            .Select(cohorte => new CohorteAsignableViewModel
            {
                Id = cohorte.Id,
                Nombre = cohorte.Nombre
            })
            .ToListAsync(cancellationToken);

        if (cohorteId.HasValue && cohortesPropias.All(cohorte => cohorte.Id != cohorteId.Value))
            return null;
        if (!cohorteId.HasValue && cohortesPropias.Count == 1)
            cohorteId = cohortesPropias[0].Id;

        var query = _db.Estudiantes
            .AsNoTracking()
            .Where(estudiante =>
                estudiante.Usuario.Activo &&
                !_db.CursosEstudiantes.Any(matricula =>
                    matricula.EstudianteId == estudiante.Id &&
                    matricula.Cohorte.CursoId == cursoId &&
                    matricula.Estado == EstadoActivo));

        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            var termino = busqueda.Trim().ToLowerInvariant();
            query = query.Where(estudiante =>
                estudiante.Usuario.NombreCompleto.ToLower().Contains(termino) ||
                estudiante.Usuario.Correo.ToLower().Contains(termino) ||
                (estudiante.CodigoInstitucional != null &&
                 estudiante.CodigoInstitucional.ToLower().Contains(termino)));
        }

        var total = await query.CountAsync(cancellationToken);
        var totalPaginas = Math.Max(1, (int)Math.Ceiling(total / (double)TamanioPagina));
        pagina = Math.Clamp(pagina, 1, totalPaginas);
        var estudiantes = await query
            .OrderBy(estudiante => estudiante.Usuario.NombreCompleto)
            .ThenBy(estudiante => estudiante.Id)
            .Skip((pagina - 1) * TamanioPagina)
            .Take(TamanioPagina)
            .Select(estudiante => new EstudianteAsignableViewModel
            {
                Id = estudiante.Id,
                NombreCompleto = estudiante.Usuario.NombreCompleto,
                Correo = estudiante.Usuario.Correo,
                CodigoInstitucional = estudiante.CodigoInstitucional
            })
            .ToListAsync(cancellationToken);

        return new AsignarEstudiantesViewModel
        {
            CursoId = cursoId,
            CursoNombre = curso.Nombre,
            PeriodoAcademico = curso.PeriodoAcademico,
            Busqueda = busqueda,
            PaginaActual = pagina,
            TotalPaginas = totalPaginas,
            TotalEstudiantes = total,
            TamanioPagina = TamanioPagina,
            CohorteId = cohorteId,
            Cohortes = cohortesPropias,
            Estudiantes = estudiantes
        };
    }

    public async Task<ResultadoAsignacionEstudiantes> AsignarAsync(
        Guid docenteId,
        Guid cursoId,
        Guid? cohorteId,
        IReadOnlyCollection<Guid> estudianteIds,
        CancellationToken cancellationToken = default)
    {
        var seleccionados = estudianteIds.Distinct().ToArray();
        if (seleccionados.Length == 0)
            return new ResultadoAsignacionEstudiantes(0, 0, "Selecciona al menos un estudiante.");
        if (seleccionados.Any(id => id == Guid.Empty))
            return new ResultadoAsignacionEstudiantes(0, 0, "La selección contiene un estudiante no válido.");

        await using var transaccion = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        var cursoExiste = await _db.Cursos.AnyAsync(curso => curso.Id == cursoId, cancellationToken);
        if (!cursoExiste)
            return new ResultadoAsignacionEstudiantes(0, 0, "No se encontró el curso.");

        var docenteExiste = await _db.Docentes.AnyAsync(docente => docente.Id == docenteId, cancellationToken);
        if (!docenteExiste)
            return new ResultadoAsignacionEstudiantes(0, 0, "No se encontró el perfil del docente.");

        var estudiantesValidos = await _db.Estudiantes
            .Where(estudiante => seleccionados.Contains(estudiante.Id) && estudiante.Usuario.Activo)
            .Select(estudiante => estudiante.Id)
            .ToListAsync(cancellationToken);
        if (estudiantesValidos.Count != seleccionados.Length)
            return new ResultadoAsignacionEstudiantes(
                0, 0, "La selección incluye estudiantes inexistentes o inactivos.");

        var cohortesPropias = await _db.Cohortes
            .Where(cohorte => cohorte.CursoId == cursoId && cohorte.DocenteId == docenteId)
            .OrderBy(cohorte => cohorte.Nombre)
            .ToListAsync(cancellationToken);

        Cohorte cohorteDestino;
        if (cohorteId.HasValue)
        {
            cohorteDestino = cohortesPropias.FirstOrDefault(cohorte => cohorte.Id == cohorteId.Value)!;
            if (cohorteDestino == null)
                return new ResultadoAsignacionEstudiantes(
                    0, 0, "El grupo seleccionado no pertenece a este curso o no lo administras.");
        }
        else if (cohortesPropias.Count == 1)
        {
            cohorteDestino = cohortesPropias[0];
        }
        else if (cohortesPropias.Count > 1)
        {
            return new ResultadoAsignacionEstudiantes(
                0, 0, "Selecciona el grupo al que quieres asignar los estudiantes.");
        }
        else
        {
            var identificadorDocente = docenteId.ToString("N")[..8];
            cohorteDestino = new Cohorte
            {
                Id = Guid.NewGuid(),
                CursoId = cursoId,
                DocenteId = docenteId,
                Nombre = $"Grupo personal {identificadorDocente}",
                CreadoEn = DateTimeOffset.UtcNow
            };
            _db.Cohortes.Add(cohorteDestino);
        }

        var matriculasActivasEnCurso = await _db.CursosEstudiantes
            .Where(matricula =>
                seleccionados.Contains(matricula.EstudianteId) &&
                matricula.Cohorte.CursoId == cursoId &&
                matricula.Estado == EstadoActivo)
            .Select(matricula => matricula.EstudianteId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var yaAsignados = matriculasActivasEnCurso.ToHashSet();
        var paraAsignar = seleccionados.Where(id => !yaAsignados.Contains(id)).ToArray();

        if (paraAsignar.Length == 0)
        {
            if (transaccion != null)
                await transaccion.CommitAsync(cancellationToken);
            return new ResultadoAsignacionEstudiantes(
                0, yaAsignados.Count, "Todos los estudiantes seleccionados ya pertenecen a este curso.");
        }

        var matriculasExistentes = await _db.CursosEstudiantes
            .Where(matricula =>
                matricula.CohorteId == cohorteDestino.Id &&
                paraAsignar.Contains(matricula.EstudianteId))
            .ToDictionaryAsync(matricula => matricula.EstudianteId, cancellationToken);
        var ahora = DateTimeOffset.UtcNow;
        foreach (var estudianteId in paraAsignar)
        {
            if (matriculasExistentes.TryGetValue(estudianteId, out var matricula))
            {
                matricula.Estado = EstadoActivo;
                matricula.MatriculadoEn = ahora;
                continue;
            }

            _db.CursosEstudiantes.Add(new CursoEstudiante
            {
                Id = Guid.NewGuid(),
                EstudianteId = estudianteId,
                CohorteId = cohorteDestino.Id,
                Estado = EstadoActivo,
                MatriculadoEn = ahora
            });
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            if (transaccion != null)
                await transaccion.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (EsConflictoDeUnicidad(exception))
        {
            return new ResultadoAsignacionEstudiantes(
                0, 0, "Hubo una asignación simultánea. Actualiza la página e inténtalo nuevamente.");
        }

        return new ResultadoAsignacionEstudiantes(paraAsignar.Length, yaAsignados.Count);
    }

    private IQueryable<Cohorte> CohortesVisibles(Guid docenteId) =>
        _db.Cohortes.AsNoTracking().Where(cohorte =>
            cohorte.DocenteId == docenteId ||
            _db.CohortesDocentes.Any(asignacion =>
                asignacion.CohorteId == cohorte.Id && asignacion.DocenteId == docenteId));

    private static bool EsConflictoDeUnicidad(DbUpdateException exception) =>
        exception.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation
        };

    private sealed record CohorteVisible(Guid Id, string Nombre, bool PuedeAdministrar);

    private sealed record MatriculaCurso(
        Guid CohorteId,
        Guid EstudianteId,
        string NombreCompleto,
        string Correo,
        string? CodigoInstitucional);

    private sealed record ActividadCurso(
        Guid CohorteId,
        Guid EstudianteId,
        int Partidas,
        DateTimeOffset? UltimaActividad,
        int CantidadKpis,
        decimal SumaPuntuaciones,
        decimal? PromedioPuntuacion);
}
