namespace MediCore.Web.Domain.Entities;

/// <summary>Especialidad médica del catálogo (RF-06). No se borra: se desactiva, porque los médicos la referencian.</summary>
public class Especialidad
{
    public int Id { get; set; }

    public string Nombre { get; set; } = string.Empty;

    public bool Activa { get; set; } = true;
}
