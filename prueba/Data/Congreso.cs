using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Newtonsoft.Json;

namespace prueba.Data;

public class HorarioCategoria
{
    [JsonProperty("fecha")]
    public DateTime? Fecha { get; set; }

    [JsonProperty("hora_inicio")]
    public string HoraInicio { get; set; } = "";   

    [JsonProperty("hora_fin")]
    public string HoraFin { get; set; } = "";      

    [JsonProperty("duracion_min")]
    public int DuracionMin { get; set; }

    public bool TryRango(out TimeSpan ini, out TimeSpan fin)
    {
        ini = default; fin = default;
        if (!TimeSpan.TryParse(HoraInicio, CultureInfo.InvariantCulture, out ini)) return false;
        if (!TimeSpan.TryParse(HoraFin, CultureInfo.InvariantCulture, out fin)) return false;
        return fin > ini;
    }

    // Cuántas ponencias caben en la ventana
    public int Capacidad()
    {
        if (DuracionMin <= 0 || !TryRango(out var ini, out var fin)) return 0;
        return (int)((fin - ini).TotalMinutes / DuracionMin);
    }

    // Hora de inicio y fin del lugar número i (0, 1, 2...)
    public (string Inicio, string Fin) Slot(int i)
    {
        TryRango(out var ini, out _);
        var s = ini + TimeSpan.FromMinutes(i * DuracionMin);
        var e = s + TimeSpan.FromMinutes(DuracionMin);
        return (s.ToString(@"hh\:mm"), e.ToString(@"hh\:mm"));
    }

    public HorarioCategoria Clonar() => new()
    {
        Fecha = Fecha,
        HoraInicio = HoraInicio,
        HoraFin = HoraFin,
        DuracionMin = DuracionMin
    };
}

public class Congreso
{
    [JsonProperty("id")]
    public string Id { get; set; } = "congreso";

    [JsonProperty("titulo")]
    [Required(ErrorMessage = "El título del congreso es obligatorio")]
    [StringLength(200)]
    public string Titulo { get; set; } = "";

    [JsonProperty("sede")]
    [StringLength(200)]
    public string Sede { get; set; } = "";

    [JsonProperty("fecha_inicio")]
    public DateTime? FechaInicio { get; set; }

    [JsonProperty("fecha_fin")]
    public DateTime? FechaFin { get; set; }

    [JsonProperty("cuota")]
    [Range(0, 1000000, ErrorMessage = "La cuota no es válida")]
    public decimal Cuota { get; set; }

    [JsonProperty("categorias")]
    public List<string> Categorias { get; set; } = new();

    [JsonProperty("sedes")]
    public Dictionary<string, string> Sedes { get; set; } = new();

    [JsonProperty("horarios")]
    public Dictionary<string, HorarioCategoria> Horarios { get; set; } = new();

    [JsonProperty("descripcion")]
    [StringLength(500)]
    public string Descripcion { get; set; } = "";
    [JsonProperty("publicado")]
    public bool Publicado { get; set; } = true;
    public string? SedeDe(string? categoria)
    {
        if (string.IsNullOrWhiteSpace(categoria)) return null;
        var kv = Sedes.FirstOrDefault(x => string.Equals(x.Key, categoria, StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(kv.Value) ? null : kv.Value;
    }

    public HorarioCategoria? HorarioDe(string? categoria)
    {
        if (string.IsNullOrWhiteSpace(categoria)) return null;
        return Horarios.FirstOrDefault(x => string.Equals(x.Key, categoria, StringComparison.OrdinalIgnoreCase)).Value;
    }
}