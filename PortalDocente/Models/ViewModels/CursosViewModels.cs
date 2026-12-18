using System.ComponentModel.DataAnnotations;

namespace PortalDocente.Models.ViewModels;

public class CursosIndexViewModel
{
    public IReadOnlyList<CursoResumenViewModel> Cursos { get; set; }
        = Array.Empty<CursoResumenViewModel>();
}

public class CursoResumenViewModel
{
    public Guid Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string PeriodoAcademico { get; set; } = string.Empty;
    public int TotalEstudiantes { get; set; }
    public bool PuedeAdministrar { get; set; }
}

public class CursoFormularioViewModel
{
    [Required(ErrorMessage = "Ingresa el nombre del curso.")]
    [StringLength(150, ErrorMessage = "El nombre no puede superar los 150 caracteres.")]
    [Display(Name = "Nombre del curso")]
    public string Nombre { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa el período académico.")]
    [StringLength(20, ErrorMessage = "El período académico no puede superar los 20 caracteres.")]
    [Display(Name = "Período académico")]
    public string PeriodoAcademico { get; set; } = string.Empty;
}

public class CursoDetalleViewModel
{
    public Guid Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string PeriodoAcademico { get; set; } = string.Empty;
    public int TotalEstudiantes { get; set; }
    public int TotalPartidas { get; set; }
    public decimal? PromedioPuntuacion { get; set; }
    public bool PuedeAdministrar { get; set; }
    public IReadOnlyList<CohorteCursoViewModel> Cohortes { get; set; }
        = Array.Empty<CohorteCursoViewModel>();
}

public class CohorteCursoViewModel
{
    public Guid Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public bool PuedeAdministrar { get; set; }
    public IReadOnlyList<EstudianteCursoViewModel> Estudiantes { get; set; }
        = Array.Empty<EstudianteCursoViewModel>();
}

public class EstudianteCursoViewModel
{
    public Guid Id { get; set; }
    public string NombreCompleto { get; set; } = string.Empty;
    public string Correo { get; set; } = string.Empty;
    public string? CodigoInstitucional { get; set; }
    public int Partidas { get; set; }
    public DateTimeOffset? UltimaActividad { get; set; }
    public decimal? PromedioPuntuacion { get; set; }
}

public class AsignarEstudiantesViewModel
{
    public Guid CursoId { get; set; }
    public string CursoNombre { get; set; } = string.Empty;
    public string PeriodoAcademico { get; set; } = string.Empty;
    public string? Busqueda { get; set; }
    public int PaginaActual { get; set; }
    public int TotalPaginas { get; set; }
    public int TotalEstudiantes { get; set; }
    public int TamanioPagina { get; set; }
    public Guid? CohorteId { get; set; }
    public List<Guid> EstudianteIds { get; set; } = [];
    public IReadOnlyList<CohorteAsignableViewModel> Cohortes { get; set; }
        = Array.Empty<CohorteAsignableViewModel>();
    public IReadOnlyList<EstudianteAsignableViewModel> Estudiantes { get; set; }
        = Array.Empty<EstudianteAsignableViewModel>();
}

public class CohorteAsignableViewModel
{
    public Guid Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
}

public class EstudianteAsignableViewModel
{
    public Guid Id { get; set; }
    public string NombreCompleto { get; set; } = string.Empty;
    public string Correo { get; set; } = string.Empty;
    public string? CodigoInstitucional { get; set; }
}
