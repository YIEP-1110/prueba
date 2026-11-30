using Microsoft.Azure.Cosmos;
using prueba.Data;

namespace prueba.Services;

public interface ICongresoService
{
    Task<Congreso> GetAsync(); 
    Task GuardarDatosAsync(string titulo, string? sede, DateTime? inicio, DateTime? fin);
    Task AgregarCategoriaAsync(string nombre);
    Task QuitarCategoriaAsync(string nombre);
}

public class CongresoService : ICongresoService
{
    private const string DocId = "congreso";
    private readonly Container _container;

    public CongresoService(CosmosClient client, IConfiguration config)
    {
        var db = config["ConnectionStrings2:CosmosDb_Database"];
        var cont = config["ConnectionStrings2:CosmosDb_Container_Congreso"];
        _container = client.GetContainer(db, cont);
    }

    public async Task<Congreso> GetAsync()
    {
        try
        {
            return (await _container.ReadItemAsync<Congreso>(DocId, new PartitionKey(DocId))).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return new Congreso();
        }
    }

    public async Task GuardarDatosAsync(string titulo, string? sede, DateTime? inicio, DateTime? fin)
    {
        if (string.IsNullOrWhiteSpace(titulo))
            throw new InvalidOperationException("El título del congreso es obligatorio.");
        if (inicio.HasValue && fin.HasValue && fin < inicio)
            throw new InvalidOperationException("La fecha de fin no puede ser anterior a la de inicio.");

        var c = await GetAsync();   
        c.Titulo = titulo.Trim();
        c.Sede = sede?.Trim() ?? "";
        c.FechaInicio = inicio;
        c.FechaFin = fin;
        await _container.UpsertItemAsync(c, new PartitionKey(DocId));
    }

    public async Task AgregarCategoriaAsync(string nombre)
    {
        nombre = (nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("Escribe el nombre de la categoría.");
        if (nombre.Length > 80) throw new InvalidOperationException("La categoría es demasiado larga (máx. 80).");

        var c = await GetAsync();
        if (c.Categorias.Any(x => string.Equals(x, nombre, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Esa categoría ya existe.");

        c.Categorias.Add(nombre);
        c.Categorias = c.Categorias.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
        await _container.UpsertItemAsync(c, new PartitionKey(DocId));
    }

    public async Task QuitarCategoriaAsync(string nombre)
    {
        var c = await GetAsync();
        c.Categorias.RemoveAll(x => string.Equals(x, nombre, StringComparison.OrdinalIgnoreCase));
        await _container.UpsertItemAsync(c, new PartitionKey(DocId));
    }
}