using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;

namespace prueba.Data;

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

    [JsonProperty("categorias")]
    public List<string> Categorias { get; set; } = new();
}