using Newtonsoft.Json;

namespace prueba.Data;

public static class EstadoPago
{
    public const string Pendiente = "pendiente";
    public const string Confirmado = "confirmado";
    public const string Cancelado = "cancelado";

    public static string Etiqueta(string? e) => e switch
    {
        Pendiente => "Pendiente",
        Confirmado => "Confirmado",
        Cancelado => "Cancelado",
        _ => string.IsNullOrEmpty(e) ? "-" : e
    };

    public static string Badge(string? e) => e == Confirmado ? "bg-success" : "bg-warning text-dark";
}

public static class MetodoPago
{
    public const string Tarjeta = "tarjeta";
    public const string Transferencia = "transferencia";
    public const string Deposito = "deposito";

    public static readonly string[] Todos = { Tarjeta, Transferencia, Deposito };

    public static string Etiqueta(string? m) => m switch
    {
        Tarjeta => "Tarjeta (simulado)",
        Transferencia => "Transferencia",
        Deposito => "Depósito",
        _ => string.IsNullOrEmpty(m) ? "-" : m
    };
}

public class Pago
{
    [JsonProperty("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString();

    [JsonProperty("id_participante")]
    public string IdParticipante { get; set; } = "";

    [JsonProperty("id_ponencia")]
    public string IdPonencia { get; set; } = "";

    [JsonProperty("monto")]
    public decimal Monto { get; set; }

    [JsonProperty("metodo_pago")]
    public string MetodoPago { get; set; } = "";

    [JsonProperty("fecha_pago")]
    public DateTime FechaPago { get; set; } = DateTime.UtcNow;

    [JsonProperty("estado_pago")]
    public string EstadoPago { get; set; } = Data.EstadoPago.Pendiente;

    [JsonProperty("comprobante_url")]
    public string ComprobanteUrl { get; set; } = "";

    [JsonProperty("referencia")]
    public string Referencia { get; set; } = "";

    [JsonProperty("concepto")]
    public string Concepto { get; set; } = "";
}