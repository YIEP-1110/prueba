using Microsoft.Azure.Cosmos;
using prueba.Data;

namespace prueba.Services;

public interface IPagosService
{
    Task<List<Pago>> GetAllAsync();
    Task<List<Pago>> GetByParticipanteAsync(string idParticipante);
    Task<List<Pago>> GetByPonenciaAsync(string idPonencia);
    Task<Pago?> GetByIdAsync(string id);
    Task<bool> TienePagoConfirmadoAsync(string idParticipante);

    Task<Pago> RealizarPagoSimuladoAsync(string idParticipante, string metodo);
    Task<Pago> RealizarPagoPonenciaAsync(string idParticipante, string idPonente, string idPonencia, string metodo);
    Task ConfirmarAsync(string id);   
}

public class PagosService : IPagosService
{
    private readonly Container _container;
    private readonly ICongresoService _congreso;
    private readonly IPonenciasCrudService _ponencias;

    public PagosService(CosmosClient client, IConfiguration config, ICongresoService congreso,
        IPonenciasCrudService ponencias)
    {
        _congreso = congreso;
        _ponencias = ponencias;
        var db = config["ConnectionStrings2:CosmosDb_Database"];
        var cont = config["ConnectionStrings2:CosmosDb_Container_Pagos"];
        _container = client.GetContainer(db, cont);
    }

    private static PartitionKey Pk(string idParticipante) => new(idParticipante);
    private static string EstadoInicial(string metodo) =>
    metodo == MetodoPago.Tarjeta || metodo == MetodoPago.Transferencia
        ? Data.EstadoPago.Confirmado
        : Data.EstadoPago.Pendiente;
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

    public Task<List<Pago>> GetByPonenciaAsync(string idPonencia) =>
        RunAsync(new QueryDefinition("SELECT * FROM c WHERE c.id_ponencia = @p")
            .WithParameter("@p", idPonencia));

    public async Task<Pago?> GetByIdAsync(string id) =>
        (await RunAsync(new QueryDefinition("SELECT * FROM c WHERE c.id = @id")
            .WithParameter("@id", id))).FirstOrDefault();

    public async Task<bool> TienePagoConfirmadoAsync(string idParticipante) =>
        (await GetByParticipanteAsync(idParticipante))
            .Any(p => string.IsNullOrWhiteSpace(p.IdPonencia)
                      && p.EstadoPago == EstadoPago.Confirmado);

    public async Task<Pago> RealizarPagoSimuladoAsync(string idParticipante, string metodo)
    {
        if (!MetodoPago.Todos.Contains(metodo))
            throw new InvalidOperationException("Método de pago no válido.");

        var congreso = await _congreso.GetAsync();
        if (congreso.Cuota <= 0)
            throw new InvalidOperationException("El administrador aún no ha definido la cuota de inscripción.");

        var previos = (await GetByParticipanteAsync(idParticipante))
            .Where(p => string.IsNullOrWhiteSpace(p.IdPonencia))
            .ToList();
        if (previos.Any(p => p.EstadoPago == Data.EstadoPago.Confirmado))
            throw new InvalidOperationException("Ya tienes tu inscripción general pagada.");
        if (previos.Any(p => p.EstadoPago == Data.EstadoPago.Pendiente))
            throw new InvalidOperationException("Ya tienes un pago de inscripción pendiente de confirmación.");

        var pago = new Pago
        {
            IdParticipante = idParticipante,
            IdPonencia = string.Empty,
            Monto = congreso.Cuota,
            MetodoPago = metodo,
            FechaPago = DateTime.UtcNow,
            EstadoPago = EstadoInicial(metodo),
            Concepto = $"Inscripción general - {congreso.Titulo}",
            Referencia = $"PAG-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(10000, 99999)}"
        };
        pago.ComprobanteUrl = $"/comprobante/{pago.Id}";

        await _container.CreateItemAsync(pago, Pk(idParticipante));
        return pago;
    }
    public async Task<Pago> RealizarPagoPonenciaAsync(string idParticipante, string idPonente, string idPonencia, string metodo)
    {
        if (!MetodoPago.Todos.Contains(metodo))
            throw new InvalidOperationException("Método de pago no válido.");

        var ponencia = await _ponencias.GetAsync(idPonencia, idPonente)
            ?? throw new InvalidOperationException("La ponencia no existe.");
        if (ponencia.Estado != EstadoPonencia.Aceptada)
            throw new InvalidOperationException("Solo se puede pagar una ponencia aceptada.");

        var congreso = (!string.IsNullOrWhiteSpace(ponencia.IdCongreso)
            ? await _congreso.GetPorIdAsync(ponencia.IdCongreso)
            : null) ?? await _congreso.GetAsync();
        if (congreso.Cuota <= 0)
            throw new InvalidOperationException("El administrador aún no ha definido la cuota de este congreso.");

        var previos = await GetByPonenciaAsync(idPonencia);
        if (previos.Any(p => p.EstadoPago == Data.EstadoPago.Confirmado))
            throw new InvalidOperationException("Esta ponencia ya tiene su pago confirmado.");
        if (previos.Any(p => p.EstadoPago == Data.EstadoPago.Pendiente))
            throw new InvalidOperationException("Esta ponencia ya tiene un pago pendiente de confirmación.");

        var pago = new Pago
        {
            IdParticipante = idParticipante,
            IdPonencia = idPonencia,
            Monto = congreso.Cuota,
            MetodoPago = metodo,
            FechaPago = DateTime.UtcNow,
            EstadoPago = EstadoInicial(metodo),
            Concepto = $"Ponencia «{ponencia.Titulo}» - {congreso.Titulo}",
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