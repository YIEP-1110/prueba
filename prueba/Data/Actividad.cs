using Newtonsoft.Json;

namespace prueba.Data;

public sealed class Sala
{
    [JsonProperty("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nombre { get; set; } = "";
    public int CupoMaximo { get; set; }
}

public sealed class Actividad
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Descripcion { get; set; } = "";
    [JsonProperty("fecha")]
    public string Fecha { get; set; } = "";
    public string Horario { get; set; } = "";
    public string Lugar { get; set; } = "";
    public string Categoria { get; set; } = "";
    public string IdSala { get; set; } = "";
    public string NombrePonente { get; set; } = "";
    public DateTime? Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public decimal Precio { get; set; }
    public bool Activa { get; set; } = true;

    public string EstadoCupo { get; set; } = EstadoActividad.Disponible;
    public int CupoMaximo { get; set; }
    public int Inscritos { get; set; }
    public int CuposDisponibles => Math.Max(0, CupoMaximo - Inscritos);
}

public static class EstadoActividad
{
    public const string Disponible = "disponible";
    public const string Llena = "llena";
}

public static class EstadoInscripcion
{
    public const string Pendiente = "pendiente";
    public const string Pagada = "pagada";
    public const string Cancelada = "cancelada";
}

public sealed class InscripcionActividad
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string IdUsuario { get; set; } = "";
    public string IdActividad { get; set; } = "";
    public bool PagoRealizado { get; set; }
    public DateTime? FechaPago { get; set; }
    public string Estado { get; set; } = EstadoInscripcion.Pendiente;
    public decimal Monto { get; set; }
    public string MetodoPago { get; set; } = "";
    public DateTime FechaInscripcion { get; set; } = DateTime.UtcNow;
    public DateTime? ReservaHasta { get; set; }
    public bool AsistenciaConfirmada { get; set; }
    public DateTime? FechaAsistencia { get; set; }
}

public sealed class CertificadoActividad
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string IdUsuario { get; set; } = "";
    public string IdActividad { get; set; } = "";
    public string CodigoVerificacion { get; set; } = Guid.NewGuid().ToString("N");
    public string Rol { get; set; } = "asistente";
    public DateTime FechaGeneracion { get; set; } = DateTime.UtcNow;
}
