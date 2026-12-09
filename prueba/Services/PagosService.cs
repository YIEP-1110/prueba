using Microsoft.Azure.Cosmos;
using prueba.Data;

namespace prueba.Services;

public interface IPagosService
{
    Task<Pago[]> GetPagosAsync();
    Task AddPagoAsync(Pago pago);
    Task ConfirmarAsync(string id, string IdParticipante);
}

public class PagosService : IPagosService
{
    private readonly Container _container;
    private readonly ILogger<PagosService> _logger;

    public PagosService(CosmosClient client, IConfiguration config, ILogger<PagosService> logger)
    {
        _container = client.GetContainer(
            config["ConnectionStrings2:CosmosDb_Database"],
            config["ConnectionStrings2:CosmosDb_Container_Pagos"]);
        _logger = logger;
    }

    public async Task<Pago[]> GetPagosAsync()
    {
        try
        {
            var resultado = new List<Pago>();
            using var it = _container.GetItemQueryIterator<Pago>("SELECT * FROM c");
            while (it.HasMoreResults)
                resultado.AddRange(await it.ReadNextAsync());
            return resultado.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error leyendo pagos de Cosmos DB");
            throw;
        }
    }

    public Task AddPagoAsync(Pago pago) =>
        _container.CreateItemAsync(pago, new PartitionKey(pago.IdParticipante));

    public async Task ConfirmarAsync(string id, string IdParticipante)
    {
        await _container.PatchItemAsync<Pago>(
            id,
            new PartitionKey(IdParticipante),
            new[] { PatchOperation.Set("/confirmado", true) });
    }
}