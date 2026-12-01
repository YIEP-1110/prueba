using Microsoft.Azure.Cosmos;
using prueba.Data;

namespace prueba.Services;

public interface IPagosService
{
    Task<List<Pago>> GetAllAsync();
    Task<List<Pago>> GetByParticipanteAsync(string idParticipante);
    Task<Pago?> GetByIdAsync(string id);
    Task<bool> TienePagoConfirmadoAsync(string idParticipante);

    Task<Pago> RealizarPagoSimuladoAsync(string idParticipante, string metodo);

    Task ConfirmarAsync(string id);   
}

public class PagosService : IPagosService
{
    private readonly Container _container;
    private readonly ICongresoService _congreso;

    public PagosService(CosmosClient client, IConfiguration config, ICongresoService congreso)
    {
        _congreso = congreso;
        var db = config["ConnectionStrings2:CosmosDb_Database"];
        var cont = config["ConnectionStrings2:CosmosDb_Container_Pagos"];
        _container = client.GetContainer(db, cont);
    }

    private static PartitionKey Pk(string idParticipante) => new(idParticipante);

    private async Task<List<Pago>> RunAsync(QueryDefinition q)
    {
        var it = _container.GetItemQueryIterator<Pago>(q);
        var lista = new List<Pago>();
        while (it.HasMoreResults) lista.AddRange(await it.ReadNextAsync());
        return lista;
    }

    public Task<List<Pago>> GetAllAsync() =>
        RunAsync(new QueryDefinition("SELECT * FROM c"));

    public Task<List<Pago>> GetByParticipanteAsync(string idParticipante) =>
        RunAsync(new QueryDefinition("SELECT * FROM c WHERE c.id_participante = @p")
            .WithParameter("@p", idParticipante));

    public async Task<Pago?> GetByIdAsync(string id) =>
        (await RunAsync(new QueryDefinition("SELECT * FROM c WHERE c.id = @id")
            .WithParameter("@id", id))).FirstOrDefault();

    public async Task<bool> TienePagoConfirmadoAsync(string idParticipante) =>
        (await RunAsync(new QueryDefinition(
            "SELECT * FROM c WHERE c.id_participante = @p AND c.estado_pago = @e")
            .WithParameter("@p", idParticipante)
            .WithParameter("@e", EstadoPago.Confirmado))).Count > 0;

    public async Task<Pago> RealizarPagoSimuladoAsync(string idParticipante, string metodo)
    {
        if (string.IsNullOrWhiteSpace(idParticipante))
            throw new InvalidOperationException("No se identificó al participante.");
        if (!MetodoPago.Todos.Contains(metodo))
            throw new InvalidOperationException("Método de pago no válido.");

        var congreso = await _congreso.GetAsync();
        if (congreso.Cuota <= 0)
            throw new InvalidOperationException("El administrador aún no ha definido la cuota de inscripción.");

        var previos = await GetByParticipanteAsync(idParticipante);
        if (previos.Any(p => p.EstadoPago == EstadoPago.Confirmado))
            throw new InvalidOperationException("Tu pago ya está confirmado.");
        if (previos.Any(p => p.EstadoPago == EstadoPago.Pendiente))
            throw new InvalidOperationException("Ya tienes un pago pendiente de confirmación.");

        var pago = new Pago
        {
            IdParticipante = idParticipante,
            Monto = congreso.Cuota,                      
            MetodoPago = metodo,
            FechaPago = DateTime.UtcNow,
            EstadoPago = metodo == MetodoPago.Tarjeta ? Data.EstadoPago.Confirmado : Data.EstadoPago.Pendiente,
            Concepto = $"Inscripción {congreso.Titulo}".Trim(),
            Referencia = $"PAG-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(10000, 99999)}"
        };
        pago.ComprobanteUrl = $"/comprobante/{pago.Id}";

        await _container.CreateItemAsync(pago, Pk(idParticipante));
        return pago;
    }

    public async Task ConfirmarAsync(string id)
    {
        var p = await GetByIdAsync(id) ?? throw new InvalidOperationException("El pago no existe.");
        p.EstadoPago = Data.EstadoPago.Confirmado;
        await _container.ReplaceItemAsync(p, p.Id, Pk(p.IdParticipante));
    }
}