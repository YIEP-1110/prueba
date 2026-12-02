using Microsoft.Azure.Cosmos;
using prueba.Data;

namespace prueba.Services;

public interface ICongresoService
{
    Task<Congreso> GetAsync();  
    Task GuardarDatosAsync(string titulo, string? sede, DateTime? inicio, DateTime? fin, decimal cuota);
    Task AgregarCategoriaAsync(string nombre);
    Task QuitarCategoriaAsync(string nombre);
    Task GuardarCategoriaAsync(string categoria, string? sede, HorarioCategoria? horario);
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

    private Task SaveAsync(Congreso c) => _container.UpsertItemAsync(c, new PartitionKey(DocId));

    public async Task GuardarDatosAsync(string titulo, string? sede, DateTime? inicio, DateTime? fin, decimal cuota)
    {
        if (string.IsNullOrWhiteSpace(titulo))
            throw new InvalidOperationException("El título del congreso es obligatorio.");
        if (inicio.HasValue && fin.HasValue && fin < inicio)
            throw new InvalidOperationException("La fecha de fin no puede ser anterior a la de inicio.");
        if (cuota < 0)
            throw new InvalidOperationException("La cuota no puede ser negativa.");

        var c = await GetAsync();   // conserva categorías, sedes y horarios
        c.Titulo = titulo.Trim();
        c.Sede = sede?.Trim() ?? "";
        c.FechaInicio = inicio;
        c.FechaFin = fin;
        c.Cuota = cuota;
        await SaveAsync(c);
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
        await SaveAsync(c);
    }

    public async Task QuitarCategoriaAsync(string nombre)
    {
        var c = await GetAsync();
        c.Categorias.RemoveAll(x => string.Equals(x, nombre, StringComparison.OrdinalIgnoreCase));
        foreach (var k in c.Sedes.Keys.Where(k => string.Equals(k, nombre, StringComparison.OrdinalIgnoreCase)).ToList())
            c.Sedes.Remove(k);
        foreach (var k in c.Horarios.Keys.Where(k => string.Equals(k, nombre, StringComparison.OrdinalIgnoreCase)).ToList())
            c.Horarios.Remove(k);
        await SaveAsync(c);
    }

    public async Task GuardarCategoriaAsync(string categoria, string? sede, HorarioCategoria? horario)
    {
        sede = sede?.Trim() ?? "";
        if (sede.Length > 150) throw new InvalidOperationException("La sede es demasiado larga (máx. 150).");

        var c = await GetAsync();
        var cat = c.Categorias.FirstOrDefault(x => string.Equals(x, categoria, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("La categoría no existe.");

        if (c.Categorias.Count(x => string.Equals(x, cat, StringComparison.OrdinalIgnoreCase)) > 1)
            throw new InvalidOperationException("No puede haber categorías duplicadas.");

        if (sede.Length == 0) c.Sedes.Remove(cat); else c.Sedes[cat] = sede;

        var vacio = horario is null
            || (!horario.Fecha.HasValue
                && string.IsNullOrWhiteSpace(horario.HoraInicio)
                && string.IsNullOrWhiteSpace(horario.HoraFin)
                && horario.DuracionMin <= 0);

        if (vacio)
        {
            c.Horarios.Remove(cat);
        }
        else
        {
            if (!horario!.Fecha.HasValue)
                throw new InvalidOperationException("Indica la fecha de la categoría.");
            if (!horario.TryRango(out var ini, out var fin))
                throw new InvalidOperationException("Revisa las horas: la de fin debe ser posterior a la de inicio.");
            if (horario.DuracionMin < 5 || horario.DuracionMin > 480)
                throw new InvalidOperationException("La duración de cada ponencia debe estar entre 5 y 480 minutos.");
            if (horario.Capacidad() < 1)
                throw new InvalidOperationException("La ventana de horas no alcanza para ninguna ponencia con esa duración.");

            var duplicado = c.Categorias
                .Where(x => !string.Equals(x, cat, StringComparison.OrdinalIgnoreCase))
                .Any(x => string.Equals(c.SedeDe(x), sede, StringComparison.OrdinalIgnoreCase)
                    && c.HorarioDe(x) is { } otro
                    && otro.Fecha?.Date == horario.Fecha.Value.Date
                    && string.Equals(otro.HoraInicio, ini.ToString(@"hh\:mm"), StringComparison.Ordinal)
                    && string.Equals(otro.HoraFin, fin.ToString(@"hh\:mm"), StringComparison.Ordinal));

            if (duplicado)
                throw new InvalidOperationException("La sede ya tiene otra categoría con el mismo horario.");

            c.Horarios[cat] = new HorarioCategoria
            {
                Fecha = horario.Fecha.Value.Date,
                HoraInicio = ini.ToString(@"hh\:mm"),
                HoraFin = fin.ToString(@"hh\:mm"),
                DuracionMin = horario.DuracionMin
            };
        }

        await SaveAsync(c);
    }
}