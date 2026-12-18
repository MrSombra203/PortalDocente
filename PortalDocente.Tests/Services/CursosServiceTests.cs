using Microsoft.EntityFrameworkCore;
using PortalDocente.Data;
using PortalDocente.Data.Entities;
using PortalDocente.Services;
using Xunit;

namespace PortalDocente.Tests.Services;

public class CursosServiceTests
{
    [Fact]
    public async Task CrearCursoAsync_CreaCursoGrupoPropioYDetalleInicialSinEstadisticas()
    {
        await using var db = CrearBaseDeDatos();
        await ProgresoConsultaTestData.SeedAsync(db, 0);
        var servicio = new CursosService(db);

        var resultado = await servicio.CrearCursoAsync(
            ProgresoConsultaTestData.DocenteId, "Logística Internacional", "2026-S2");

        Assert.Null(resultado.Error);
        Assert.NotNull(resultado.CursoId);
        var curso = await db.Cursos.SingleAsync(item => item.Id == resultado.CursoId);
        var cohorte = await db.Cohortes.SingleAsync(item => item.CursoId == curso.Id);
        Assert.Equal("Logística Internacional", curso.Nombre);
        Assert.Equal("2026-S2", curso.PeriodoAcademico);
        Assert.Equal(ProgresoConsultaTestData.DocenteId, cohorte.DocenteId);
        Assert.StartsWith("Grupo personal ", cohorte.Nombre);

        var detalle = await servicio.ObtenerDetalleAsync(
            ProgresoConsultaTestData.DocenteId, curso.Id);
        Assert.NotNull(detalle);
        Assert.Equal(0, detalle.TotalEstudiantes);
        Assert.Equal(0, detalle.TotalPartidas);
        Assert.Null(detalle.PromedioPuntuacion);
        Assert.Empty(Assert.Single(detalle.Cohortes).Estudiantes);

        var listado = await servicio.ListarAsync(ProgresoConsultaTestData.DocenteId);
        Assert.Contains(listado.Cursos, item => item.Id == curso.Id);
    }

    [Fact]
    public async Task ActualizarCursoAsync_SoloPermiteEditarCursosConGrupoPropio()
    {
        await using var db = CrearBaseDeDatos();
        await ProgresoConsultaTestData.SeedAsync(db, 0);
        var cursoPropio = await db.Cursos.SingleAsync();
        var fecha = DateTimeOffset.UtcNow;
        var otroUsuario = CrearUsuario("otro-docente@example.test", "Otro docente");
        var otroDocente = new Docente
        {
            Id = Guid.NewGuid(),
            UsuarioId = otroUsuario.Id,
            Usuario = otroUsuario,
            CreadoEn = fecha
        };
        var cursoAjeno = new Curso
        {
            Id = Guid.NewGuid(),
            Nombre = "Curso ajeno",
            PeriodoAcademico = "2026-S2",
            CreadoEn = fecha
        };
        db.AddRange(otroUsuario, otroDocente, cursoAjeno);
        db.Cohortes.Add(new Cohorte
        {
            Id = Guid.NewGuid(),
            CursoId = cursoAjeno.Id,
            Curso = cursoAjeno,
            DocenteId = otroDocente.Id,
            Docente = otroDocente,
            Nombre = "Grupo del otro docente",
            CreadoEn = fecha
        });
        await db.SaveChangesAsync();

        var servicio = new CursosService(db);
        var actualizado = await servicio.ActualizarCursoAsync(
            ProgresoConsultaTestData.DocenteId, cursoPropio.Id, "Curso editado", "2027-S1");

        Assert.Null(actualizado.Error);
        Assert.Equal(cursoPropio.Id, actualizado.CursoId);
        Assert.Equal("Curso editado", cursoPropio.Nombre);
        Assert.Equal("2027-S1", cursoPropio.PeriodoAcademico);

        var edicionAjena = await servicio.ObtenerFormularioEdicionAsync(
            ProgresoConsultaTestData.DocenteId, cursoAjeno.Id);
        Assert.Null(edicionAjena);
        var intentoAjeno = await servicio.ActualizarCursoAsync(
            ProgresoConsultaTestData.DocenteId, cursoAjeno.Id, "No autorizado", "2027-S1");
        Assert.True(intentoAjeno.NoEncontrado);
        Assert.Equal("Curso ajeno", cursoAjeno.Nombre);

        var listado = await servicio.ListarAsync(ProgresoConsultaTestData.DocenteId);
        Assert.DoesNotContain(listado.Cursos, item => item.Id == cursoAjeno.Id);
        Assert.Null(await servicio.ObtenerDetalleAsync(
            ProgresoConsultaTestData.DocenteId, cursoAjeno.Id));
    }

    [Fact]
    public async Task CrearCursoAsync_RechazaNombreYPeriodoDuplicados()
    {
        await using var db = CrearBaseDeDatos();
        await ProgresoConsultaTestData.SeedAsync(db, 0);
        var servicio = new CursosService(db);

        var resultado = await servicio.CrearCursoAsync(
            ProgresoConsultaTestData.DocenteId, "Curso de pruebas", "periodo-test");

        Assert.Null(resultado.CursoId);
        Assert.NotNull(resultado.Error);
        Assert.Single(db.Cursos);

        var vacio = await servicio.CrearCursoAsync(
            ProgresoConsultaTestData.DocenteId, " ", " ");
        Assert.Null(vacio.CursoId);
        Assert.NotNull(vacio.Error);
        Assert.Single(db.Cursos);
    }

    [Fact]
    public async Task AsignarAsync_RechazaCursoSinAccesoExplicito()
    {
        await using var db = CrearBaseDeDatos();
        await ProgresoConsultaTestData.SeedAsync(db, 0);
        var fecha = DateTimeOffset.UtcNow;
        var cursoAjeno = new Curso
        {
            Id = Guid.NewGuid(),
            Nombre = "Curso ajeno",
            PeriodoAcademico = "2026-S2",
            CreadoEn = fecha
        };
        db.Cursos.Add(cursoAjeno);
        await db.SaveChangesAsync();

        var servicio = new CursosService(db);
        var detalle = await servicio.ObtenerDetalleAsync(
            ProgresoConsultaTestData.DocenteId, cursoAjeno.Id);
        var asignacion = await servicio.AsignarAsync(
            ProgresoConsultaTestData.DocenteId, cursoAjeno.Id, null, [Guid.NewGuid()]);

        Assert.Null(detalle);
        Assert.NotNull(asignacion.Error);
        Assert.Empty(await db.Cohortes.Where(item => item.CursoId == cursoAjeno.Id).ToListAsync());
    }

    [Fact]
    public async Task AsignarAsync_AsignaVariosEstudiantesYElDetalleUsaPartidasReales()
    {
        await using var db = CrearBaseDeDatos();
        await ProgresoConsultaTestData.SeedAsync(db, 0);
        var curso = await db.Cursos.SingleAsync();
        var cohorte = await db.Cohortes.SingleAsync();
        var estudiantes = new[]
        {
            CrearEstudiante("uno@example.test", "Estudiante Uno"),
            CrearEstudiante("dos@example.test", "Estudiante Dos")
        };
        db.AddRange(estudiantes.SelectMany(estudiante => new object[]
        {
            estudiante.Usuario,
            estudiante
        }));
        await db.SaveChangesAsync();

        var servicio = new CursosService(db);
        var resultado = await servicio.AsignarAsync(
            ProgresoConsultaTestData.DocenteId,
            curso.Id,
            cohorte.Id,
            estudiantes.Select(estudiante => estudiante.Id).ToArray());

        Assert.Null(resultado.Error);
        Assert.Equal(2, resultado.Asignados);
        Assert.Equal(2, await db.CursosEstudiantes.CountAsync(matricula =>
            matricula.Estado == "activo" && matricula.CohorteId == cohorte.Id));

        var duplicados = await servicio.AsignarAsync(
            ProgresoConsultaTestData.DocenteId,
            curso.Id,
            cohorte.Id,
            estudiantes.Select(estudiante => estudiante.Id).ToArray());
        Assert.NotNull(duplicados.Error);
        Assert.Equal(2, duplicados.YaAsignados);
        Assert.Equal(2, await db.CursosEstudiantes.CountAsync(matricula =>
            matricula.Estado == "activo" && matricula.CohorteId == cohorte.Id));

        var ahora = DateTimeOffset.UtcNow;
        var escenario = new Escenario
        {
            Id = Guid.NewGuid(),
            CohorteId = cohorte.Id,
            Nombre = "Escenario real",
            CreadoEn = ahora,
            ActualizadoEn = ahora
        };
        var nivel = new Nivel
        {
            Id = Guid.NewGuid(),
            EscenarioId = escenario.Id,
            Escenario = escenario,
            Numero = 1
        };
        var partida = new Partida
        {
            Id = Guid.NewGuid(),
            EstudianteId = estudiantes[0].Id,
            NivelId = nivel.Id,
            Nivel = nivel,
            FechaCreacion = ahora,
            FechaRecepcion = ahora,
            Finalizada = true
        };
        db.Partidas.Add(partida);
        db.Kpis.Add(new Kpi
        {
            Id = Guid.NewGuid(),
            PartidaId = partida.Id,
            PuntuacionGlobal = 84,
            FechaCreacion = ahora
        });
        await db.SaveChangesAsync();

        var detalle = await servicio.ObtenerDetalleAsync(ProgresoConsultaTestData.DocenteId, curso.Id);
        Assert.NotNull(detalle);
        Assert.Equal(2, detalle.TotalEstudiantes);
        Assert.Equal(1, detalle.TotalPartidas);
        Assert.Equal(84m, detalle.PromedioPuntuacion);
        var estudiantesEnCurso = Assert.Single(detalle.Cohortes).Estudiantes;
        var conActividad = Assert.Single(estudiantesEnCurso, item => item.Id == estudiantes[0].Id);
        var sinActividad = Assert.Single(estudiantesEnCurso, item => item.Id == estudiantes[1].Id);
        Assert.Equal(1, conActividad.Partidas);
        Assert.Equal(84m, conActividad.PromedioPuntuacion);
        Assert.Equal(0, sinActividad.Partidas);
        Assert.Null(sinActividad.UltimaActividad);
        Assert.Null(sinActividad.PromedioPuntuacion);

        var progresoSinPartidas = await new ProgresoConsultaService(db)
            .ObtenerProgresoAsync(ProgresoConsultaTestData.DocenteId, estudiantes[1].Id);
        Assert.NotNull(progresoSinPartidas);
        Assert.False(progresoSinPartidas.TieneProgreso);
    }

    [Fact]
    public async Task AsignarAsync_CreaGrupoPropioParaCursoCompartidoYPermiteVariosCursos()
    {
        await using var db = CrearBaseDeDatos();
        await ProgresoConsultaTestData.SeedAsync(db, 0);
        var docenteId = ProgresoConsultaTestData.DocenteId;
        var fecha = DateTimeOffset.UtcNow;
        var otroUsuario = CrearUsuario("otro-docente@example.test", "Otro docente");
        var otroDocente = new Docente
        {
            Id = Guid.NewGuid(),
            UsuarioId = otroUsuario.Id,
            Usuario = otroUsuario,
            CreadoEn = fecha
        };
        var cursoCompartido = new Curso
        {
            Id = Guid.NewGuid(),
            Nombre = "Curso compartido",
            PeriodoAcademico = "2026-B",
            CreadoEn = fecha
        };
        var cohorteCompartida = new Cohorte
        {
            Id = Guid.NewGuid(),
            CursoId = cursoCompartido.Id,
            Curso = cursoCompartido,
            DocenteId = otroDocente.Id,
            Docente = otroDocente,
            Nombre = "Grupo existente",
            CreadoEn = fecha
        };
        var accesoCompartido = new CohorteDocente
        {
            DocenteId = docenteId,
            CohorteId = cohorteCompartida.Id,
            Docente = await db.Docentes.SingleAsync(),
            Cohorte = cohorteCompartida,
            AsignadaEn = fecha
        };
        var estudiante = CrearEstudiante("alumno@example.test", "Estudiante");
        db.AddRange(otroUsuario, otroDocente, cursoCompartido, cohorteCompartida, accesoCompartido);
        db.AddRange(estudiante.Usuario, estudiante);
        await db.SaveChangesAsync();

        var servicio = new CursosService(db);
        var cursoCompartidoVisible = await servicio.ObtenerDetalleAsync(
            docenteId, cursoCompartido.Id);
        Assert.NotNull(cursoCompartidoVisible);
        Assert.False(cursoCompartidoVisible.PuedeAdministrar);
        Assert.Null(await servicio.ObtenerFormularioEdicionAsync(
            docenteId, cursoCompartido.Id));
        var cursosVisibles = await servicio.ListarAsync(docenteId);
        Assert.Contains(cursosVisibles.Cursos, curso => curso.Id == cursoCompartido.Id);

        var asignacion = await servicio.AsignarAsync(
            docenteId, cursoCompartido.Id, null, [estudiante.Id]);

        Assert.Null(asignacion.Error);
        Assert.Equal(1, asignacion.Asignados);
        var cohortesCurso = await db.Cohortes
            .Where(cohorte => cohorte.CursoId == cursoCompartido.Id)
            .OrderBy(cohorte => cohorte.DocenteId)
            .ToListAsync();
        Assert.Equal(2, cohortesCurso.Count);
        var grupoPropio = Assert.Single(cohortesCurso, cohorte => cohorte.DocenteId == docenteId);
        Assert.StartsWith("Grupo personal ", grupoPropio.Nombre);
        Assert.Equal(1, await db.CursosEstudiantes.CountAsync(matricula =>
            matricula.CohorteId == grupoPropio.Id && matricula.EstudianteId == estudiante.Id));
        Assert.Equal(1, await db.CohortesDocentes.CountAsync(asignacionCohorte =>
            asignacionCohorte.CohorteId == cohorteCompartida.Id));

        var mismoCurso = await servicio.AsignarAsync(
            docenteId, cursoCompartido.Id, grupoPropio.Id, [estudiante.Id]);
        Assert.NotNull(mismoCurso.Error);
        Assert.Equal(1, await db.CursosEstudiantes.CountAsync(matricula =>
            matricula.Cohorte.CursoId == cursoCompartido.Id &&
            matricula.EstudianteId == estudiante.Id &&
            matricula.Estado == "activo"));

        var cursoPropio = await db.Cursos.SingleAsync(curso => curso.Nombre == "Curso de pruebas");
        var otroCurso = await servicio.AsignarAsync(
            docenteId, cursoPropio.Id, null, [estudiante.Id]);
        Assert.Null(otroCurso.Error);
        Assert.Equal(1, otroCurso.Asignados);
        Assert.Equal(2, await db.CursosEstudiantes.CountAsync(matricula =>
            matricula.EstudianteId == estudiante.Id && matricula.Estado == "activo"));

        var intentoEnGrupoAjeno = await servicio.AsignarAsync(
            docenteId, cursoCompartido.Id, cohorteCompartida.Id, [estudiante.Id]);
        Assert.NotNull(intentoEnGrupoAjeno.Error);
    }

    [Fact]
    public async Task BuscarEstudiantesAsync_ExcluyeMatrículasActivasDelCursoYFiltraEstudiantesInactivos()
    {
        await using var db = CrearBaseDeDatos();
        await ProgresoConsultaTestData.SeedAsync(db, 1);
        var curso = await db.Cursos.SingleAsync();
        var inactivo = CrearEstudiante("inactivo@example.test", "Inactivo");
        inactivo.Usuario.Activo = false;
        db.AddRange(inactivo.Usuario, inactivo);
        await db.SaveChangesAsync();

        var resultado = await new CursosService(db).BuscarEstudiantesAsync(
            ProgresoConsultaTestData.DocenteId, curso.Id, null, 1, null);

        Assert.NotNull(resultado);
        Assert.Equal(0, resultado.TotalEstudiantes);
        Assert.Empty(resultado.Estudiantes);
        Assert.Single(resultado.Cohortes);
        Assert.NotNull(resultado.CohorteId);
    }

    private static PortalDbContext CrearBaseDeDatos()
    {
        var options = new DbContextOptionsBuilder<PortalDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new PortalDbContext(options);
    }

    private static Estudiante CrearEstudiante(string correo, string nombre)
    {
        var usuario = CrearUsuario(correo, nombre);
        return new Estudiante
        {
            Id = Guid.NewGuid(),
            UsuarioId = usuario.Id,
            Usuario = usuario,
            CodigoInstitucional = "COD-TEST",
            CreadoEn = DateTimeOffset.UtcNow
        };
    }

    private static Usuario CrearUsuario(string correo, string nombre) => new()
    {
        Id = Guid.NewGuid(),
        Correo = correo,
        PasswordHash = "hash de prueba",
        NombreCompleto = nombre,
        Activo = true,
        CreadoEn = DateTimeOffset.UtcNow,
        ActualizadoEn = DateTimeOffset.UtcNow
    };
}
