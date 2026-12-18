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
        var cohortesVisibles = await CohortesVisibles(docenteId)
            .Select(cohorte => new { cohorte.Id, cohorte.CursoId, cohorte.DocenteId })
            .ToListAsync(cancellationToken);
        var cohortesIds = cohortesVisibles.Select(cohorte => cohorte.Id).ToArray();
        var cursosIds = cohortesVisibles.Select(cohorte => cohorte.CursoId).Distinct().ToArray();
        var cursosAdministrablesIds = cohortesVisibles
            .Where(cohorte => cohorte.DocenteId == docenteId)
            .Select(cohorte => cohorte.CursoId)
            .Distinct()
            .ToArray();
        var cursos = await _db.Cursos
            .AsNoTracking()
            .Where(curso => cursosIds.Contains(curso.Id))
            .OrderBy(curso => curso.Nombre)
            .ThenBy(curso => curso.PeriodoAcademico)
            .Select(curso => new CursoResumenViewModel
            {
                Id = curso.Id,
                Nombre = curso.Nombre,
                PeriodoAcademico = curso.PeriodoAcademico,
                PuedeAdministrar = cursosAdministrablesIds.Contains(curso.Id)
            })
            .ToListAsync(cancellationToken);

        if (cursos.Count == 0)
            return new CursosIndexViewModel();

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

    public async Task<CursoFormularioViewModel?> ObtenerFormularioEdicionAsync(
        Guid docenteId, Guid cursoId, CancellationToken cancellationToken = default) =>
        await _db.Cursos
            .AsNoTracking()
            .Where(curso => curso.Id == cursoId &&
                _db.Cohortes.Any(cohorte =>
                    cohorte.CursoId == cursoId && cohorte.DocenteId == docenteId))
            .Select(curso => new CursoFormularioViewModel
            {
                Nombre = curso.Nombre,
                PeriodoAcademico = curso.PeriodoAcademico
            })
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<ResultadoCurso> CrearCursoAsync(
        Guid docenteId,
        string nombre,
        string periodoAcademico,
        CancellationToken cancellationToken = default)
    {
        var validacion = ValidarDatosCurso(nombre, periodoAcademico);
        if (validacion.Error != null)
            return new ResultadoCurso(null, validacion.Error);

        await using var transaccion = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        if (!await _db.Docentes.AnyAsync(docente => docente.Id == docenteId, cancellationToken))
            return new ResultadoCurso(null, "No se encontró el perfil del docente.");

        if (await _db.Cursos.AnyAsync(curso =>
                curso.Nombre == validacion.Nombre &&
                curso.PeriodoAcademico == validacion.PeriodoAcademico,
                cancellationToken))
            return new ResultadoCurso(null, "Ya existe un curso con ese nombre y período académico.");

        var ahora = DateTimeOffset.UtcNow;
        var cursoNuevo = new Curso
        {
            Id = Guid.NewGuid(),
            Nombre = validacion.Nombre,
            PeriodoAcademico = validacion.PeriodoAcademico,
            CreadoEn = ahora
        };
        var identificadorDocente = docenteId.ToString("N")[..8];
        var cohorteNueva = new Cohorte
        {
            Id = Guid.NewGuid(),
            CursoId = cursoNuevo.Id,
            Curso = cursoNuevo,
            DocenteId = docenteId,
            Nombre = $"Grupo personal {identificadorDocente}",
            CreadoEn = ahora
        };
        _db.Cursos.Add(cursoNuevo);
        _db.Cohortes.Add(cohorteNueva);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            if (transaccion != null)
                await transaccion.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (EsConflictoDeUnicidad(exception))
        {
            return new ResultadoCurso(
                null, "Ya existe un curso con ese nombre y período académico.");
        }

        return new ResultadoCurso(cursoNuevo.Id);
    }

    public async Task<ResultadoCurso> ActualizarCursoAsync(
        Guid docenteId,
        Guid cursoId,
        string nombre,
        string periodoAcademico,
        CancellationToken cancellationToken = default)
    {
        var curso = await _db.Cursos
            .SingleOrDefaultAsync(item => item.Id == cursoId, cancellationToken);
        if (curso == null ||
            !await _db.Cohortes.AnyAsync(cohorte =>
                cohorte.CursoId == cursoId && cohorte.DocenteId == docenteId,
                cancellationToken))
            return new ResultadoCurso(null, NoEncontrado: true);

        var validacion = ValidarDatosCurso(nombre, periodoAcademico);
        if (validacion.Error != null)
            return new ResultadoCurso(cursoId, validacion.Error);

        if (await _db.Cursos.AnyAsync(item =>
                item.Id != cursoId &&
                item.Nombre == validacion.Nombre &&
                item.PeriodoAcademico == validacion.PeriodoAcademico,
                cancellationToken))
            return new ResultadoCurso(
                cursoId, "Ya existe un curso con ese nombre y período académico.");

        curso.Nombre = validacion.Nombre;
        curso.PeriodoAcademico = validacion.PeriodoAcademico;
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (EsConflictoDeUnicidad(exception))
        {
            return new ResultadoCurso(
                cursoId, "Ya existe un curso con ese nombre y período académico.");
        }

        return new ResultadoCurso(cursoId);
    }

    public async Task<CursoDetalleViewModel?> ObtenerDetalleAsync(
        Guid docenteId, Guid cursoId, CancellationToken cancellationToken = default)
    {
        var curso = await _db.Cursos
            .AsNoTracking()
            .Where(item => item.Id == cursoId &&
                CohortesVisibles(docenteId).Any(cohorte => cohorte.CursoId == item.Id))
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
            PuedeAdministrar = cohortes.Any(cohorte => cohorte.PuedeAdministrar),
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
            .Where(item => item.Id == cursoId &&
                CohortesVisibles(docenteId).Any(cohorte => cohorte.CursoId == item.Id))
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
        if (!cursoExiste ||
            !await CohortesVisibles(docenteId)
                .AnyAsync(cohorte => cohorte.CursoId == cursoId, cancellationToken))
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

    private static (string Nombre, string PeriodoAcademico, string? Error) ValidarDatosCurso(
        string? nombre, string? periodoAcademico)
    {
        var nombreNormalizado = nombre?.Trim() ?? string.Empty;
        var periodoNormalizado = periodoAcademico?.Trim() ?? string.Empty;
        if (nombreNormalizado.Length == 0)
            return (nombreNormalizado, periodoNormalizado, "Ingresa el nombre del curso.");
        if (nombreNormalizado.Length > 150)
            return (nombreNormalizado, periodoNormalizado, "El nombre no puede superar los 150 caracteres.");
        if (periodoNormalizado.Length == 0)
            return (nombreNormalizado, periodoNormalizado, "Ingresa el período académico.");
        if (periodoNormalizado.Length > 20)
            return (nombreNormalizado, periodoNormalizado, "El período académico no puede superar los 20 caracteres.");

        return (nombreNormalizado, periodoNormalizado, null);
    }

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
