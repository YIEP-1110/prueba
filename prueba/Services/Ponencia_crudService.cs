using Microsoft.Azure.Cosmos;
using prueba.Data;

namespace prueba.Services;

public interface IPonenciasCrudService
{
    Task<List<Ponencia>> GetAllAsync();
    Task<List<Ponencia>> GetByPonenteAsync(string idPonente);
    Task<Ponencia?> GetAsync(string id, string idPonente);

    Task RegistrarAsync(Ponencia p);          
    Task ActualizarDatosAsync(Ponencia p);    
    Task GuardarAsync(Ponencia p);            

    Task CambiarEstadoAsync(string id, string idPonente, string nuevoEstado, string? observaciones);

    Task DeleteAsync(string id, string idPonente);

}

public class PonenciasCrudService : IPonenciasCrudService
{
    private readonly Container _container;
    private readonly ICongresoService _congreso;

    public PonenciasCrudService(CosmosClient client, IConfiguration config, ICongresoService congreso)
    {
        _congreso = congreso;
        var db = config["ConnectionStrings2:CosmosDb_Database"];
        var cont = config["ConnectionStrings2:CosmosDb_Container_Ponencias"];
        _container = client.GetContainer(db, cont);
    }

    private async Task<List<Ponencia>> RunAsync(QueryDefinition q)
    {
        var it = _container.GetItemQueryIterator<Ponencia>(q);
        var lista = new List<Ponencia>();
        while (it.HasMoreResults) lista.AddRange(await it.ReadNextAsync());
        return lista;
    }

    public async Task<List<Ponencia>> GetAllAsync() =>
        (await RunAsync(new QueryDefinition("SELECT * FROM c")))
            .OrderByDescending(p => p.FechaRegistro).ToList();

    public Task<List<Ponencia>> GetByPonenteAsync(string idPonente) =>
        RunAsync(new QueryDefinition("SELECT * FROM c WHERE c.id_ponente = @p")
            .WithParameter("@p", idPonente));

    public async Task<Ponencia?> GetAsync(string id, string idPonente)
    {
        try
        {
            return (await _container.ReadItemAsync<Ponencia>(id, new PartitionKey(idPonente))).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private async Task ValidarCategoriaAsync(string idCongreso, string? categoria)
    {
        if (string.IsNullOrWhiteSpace(categoria))
            throw new InvalidOperationException("Selecciona una categoría.");

        var c = await _congreso.GetPorIdAsync(idCongreso)
            ?? throw new InvalidOperationException("El congreso no existe.");
        if (!c.Categorias.Any(x => string.Equals(x, categoria, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("La categoría no está entre las definidas para el congreso.");
    }

    private async Task ValidarLugarAsync(string idCongreso, string categoria, string? excluirId)
    {
        var c = await _congreso.GetPorIdAsync(idCongreso)
            ?? throw new InvalidOperationException("El congreso no existe.");
        var capacidad = c.HorarioDe(categoria)?.Capacidad() ?? 0;
        if (capacidad <= 0) return;

        var ocupados = (await GetAllAsync()).Count(x =>
            x.Id != excluirId
            && x.IdCongreso == idCongreso
            && string.Equals(x.Categoria, categoria, StringComparison.OrdinalIgnoreCase)
            && x.Estado != EstadoPonencia.Rechazada);

        if (ocupados >= capacidad)
            throw new InvalidOperationException("Ya no hay lugares disponibles en esta categoría.");
    }

    public async Task RegistrarAsync(Ponencia p)
    {
        if (string.IsNullOrWhiteSpace(p.IdPonente))
            throw new InvalidOperationException("La ponencia debe pertenecer a un ponente.");

        await ValidarCategoriaAsync(p.IdCongreso, p.Categoria);
        await ValidarLugarAsync(p.IdCongreso, p.Categoria, null);

        p.Estado = EstadoPonencia.Recibida;
        p.Observaciones = "";
        p.FechaRevision = null;
        p.FechaRegistro = DateTime.UtcNow;
        p.LimpiarHorario();
        await _container.CreateItemAsync(p, new PartitionKey(p.IdPonente));
    }

    public async Task ActualizarDatosAsync(Ponencia p)
    {
        var actual = await GetAsync(p.Id, p.IdPonente)
            ?? throw new InvalidOperationException("La ponencia no existe.");

        if (actual.Estado != EstadoPonencia.Recibida)
            throw new InvalidOperationException(
                $"La ponencia ya fue {actual.Estado}; solo se puede editar mientras esté 'recibida'.");

        var cambioCategoria = !string.Equals(actual.Categoria, p.Categoria, StringComparison.OrdinalIgnoreCase);
        if (cambioCategoria)
        {
            await ValidarCategoriaAsync(actual.IdCongreso, p.Categoria);
            await ValidarLugarAsync(actual.IdCongreso, p.Categoria, actual.Id);
            actual.LimpiarHorario();  
        }

        actual.Titulo = p.Titulo;
        actual.Resumen = p.Resumen;
        actual.Categoria = p.Categoria;
        actual.Coautores = p.Coautores?.Trim() ?? "";
        actual.ArchivoPdfUrl = p.ArchivoPdfUrl;

        await _container.ReplaceItemAsync(actual, actual.Id, new PartitionKey(actual.IdPonente));
    }

    public async Task GuardarAsync(Ponencia p) =>
        await _container.ReplaceItemAsync(p, p.Id, new PartitionKey(p.IdPonente));

    public async Task CambiarEstadoAsync(string id, string idPonente, string nuevoEstado, string? observaciones)
    {
        if (!EstadoPonencia.Todos.Contains(nuevoEstado))
            throw new InvalidOperationException("Estado no válido.");

        if (nuevoEstado == EstadoPonencia.Rechazada && string.IsNullOrWhiteSpace(observaciones))
            throw new InvalidOperationException("Indica el motivo del rechazo.");

        var actual = await GetAsync(id, idPonente)
            ?? throw new InvalidOperationException("La ponencia no existe.");

        actual.Estado = nuevoEstado;
        actual.Observaciones = observaciones?.Trim() ?? "";
        actual.FechaRevision = nuevoEstado == EstadoPonencia.Recibida ? null : DateTime.UtcNow;

        if (nuevoEstado == EstadoPonencia.Rechazada)
            actual.LimpiarHorario();   

        await _container.ReplaceItemAsync(actual, actual.Id, new PartitionKey(actual.IdPonente));
    }

    public async Task DeleteAsync(string id, string idPonente)
    {
        var actual = await GetAsync(id, idPonente);
        if (actual is null) return;

        if (actual.Estado == EstadoPonencia.Aceptada)
            throw new InvalidOperationException("No se puede eliminar una ponencia aceptada.");

        await _container.DeleteItemAsync<Ponencia>(id, new PartitionKey(idPonente));
    }
}