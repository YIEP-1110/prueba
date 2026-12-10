using Microsoft.Azure.Cosmos;
using prueba.Data;

namespace prueba.Services;

public sealed record ResultadoInscripcion(bool Correcta, string Mensaje);
public sealed record CodigoAsistencia(string Codigo, DateTime Expira);

public interface IActividadesService
{
    Task CargarAsync();
    void ReemplazarPrograma(IReadOnlyList<Actividad> actividades);
    IReadOnlyList<Actividad> ObtenerPrograma();
    IReadOnlyList<Sala> ObtenerSalas();
    IReadOnlyList<InscripcionActividad> ObtenerInscripciones(string idUsuario);
    IReadOnlyList<InscripcionActividad> ObtenerInscripcionesActividad(string idActividad);
    bool EstaInscrito(string idUsuario, string idActividad);
    ResultadoInscripcion InscribirConResultado(string idUsuario, string idActividad);
    bool Inscribir(string idUsuario, string idActividad);
    bool Pagar(string idUsuario, string idActividad, string metodo = MetodoPago.Tarjeta);
    bool Cancelar(string idUsuario, string idActividad);
    bool ConfirmarAsistencia(string idUsuario, string idActividad, string codigo);
    CodigoAsistencia GenerarCodigoAsistencia(string idActividad);
    bool ValidarHorario(string idActividad, string idSala, DateTime inicio, DateTime fin, out string error);
    Task GuardarSalaAsync(Sala sala);
    Task GuardarActividadAsync(Actividad actividad);
}

public sealed class ActividadesService : IActividadesService
{
    private static readonly TimeSpan DuracionReserva = TimeSpan.FromMinutes(15);
    private readonly List<Sala> _salas =
    [
        new() { Id = "auditorio", Nombre = "Auditorio principal", CupoMaximo = 200 },
        new() { Id = "sala-1", Nombre = "Sala 1", CupoMaximo = 40 },
        new() { Id = "sala-2", Nombre = "Sala 2", CupoMaximo = 30 }
    ];

    private readonly List<Actividad> _programa = [];

    private readonly List<InscripcionActividad> _inscripciones = [];
    private readonly Dictionary<string, CodigoAsistencia> _codigos = [];
    private readonly object _sync = new();
    private readonly Container _salasContainer;
    private readonly Container _actividadesContainer;
    private readonly SemaphoreSlim _carga = new(1, 1);
    private bool _contenedoresCreados;

    public ActividadesService(CosmosClient client, IConfiguration config)
    {
        var databaseName = config["ConnectionStrings2:CosmosDb_Database"];
        if (string.IsNullOrWhiteSpace(databaseName))
            throw new InvalidOperationException("Configura ConnectionStrings2:CosmosDb_Database para guardar salas y actividades.");

        var database = client.GetDatabase(databaseName);
        _salasContainer = database.GetContainer(config["ConnectionStrings2:CosmosDb_Container_Salas"] ?? "Salas");
        _actividadesContainer = database.GetContainer(config["ConnectionStrings2:CosmosDb_Container_Actividades"] ?? "Actividades");
    }

    public async Task CargarAsync()
    {
        await _carga.WaitAsync();
        try
        {
            await CrearContenedoresSiHaceFaltaAsync();

            var salas = await LeerTodosAsync<Sala>(_salasContainer);
            if (salas.Count == 0)
            {
                salas = _salas.ToList();
                foreach (var sala in salas)
                    await _salasContainer.UpsertItemAsync(sala, new PartitionKey(sala.Id));
            }

            var actividades = await LeerTodosAsync<Actividad>(_actividadesContainer);
            lock (_sync)
            {
                _salas.Clear();
                _salas.AddRange(salas);
                _programa.RemoveAll(a => !EsPonencia(a));
                _programa.AddRange(actividades);
                ActualizarCupos();
            }
        }
        finally
        {
            _carga.Release();
        }
    }

    private async Task CrearContenedoresSiHaceFaltaAsync()
    {
        if (_contenedoresCreados) return;

        var database = _salasContainer.Database;
        await database.CreateContainerIfNotExistsAsync(new ContainerProperties(_salasContainer.Id, "/id"));
        // El contenedor existente usa /fecha como clave de partición; crear con /id
        // no lo modifica y provoca una excepción de incompatibilidad.
        await database.CreateContainerIfNotExistsAsync(new ContainerProperties(_actividadesContainer.Id, "/fecha"));
        _contenedoresCreados = true;
    }

    private static async Task<List<T>> LeerTodosAsync<T>(Container container)
    {
        var iterator = container.GetItemQueryIterator<T>(new QueryDefinition("SELECT * FROM c"));
        var elementos = new List<T>();
        while (iterator.HasMoreResults)
            elementos.AddRange(await iterator.ReadNextAsync());
        return elementos;
    }

    private static bool EsPonencia(Actividad actividad) => actividad.Id.StartsWith("ponencia:", StringComparison.Ordinal);

    public void ReemplazarPrograma(IReadOnlyList<Actividad> actividades)
    {
        lock (_sync)
        {
            _programa.RemoveAll(EsPonencia);
            _programa.AddRange(actividades);
            ActualizarCupos();
        }
    }

    public IReadOnlyList<Actividad> ObtenerPrograma()
    {
        lock (_sync)
        {
            LimpiarReservasVencidas();
            ActualizarCupos();
            return _programa.ToList();
        }
    }

    public IReadOnlyList<Sala> ObtenerSalas()
    {
        lock (_sync) return _salas.ToList();
    }

    public IReadOnlyList<InscripcionActividad> ObtenerInscripciones(string idUsuario)
    {
        lock (_sync)
        {
            LimpiarReservasVencidas();
            return _inscripciones.Where(i => i.IdUsuario == idUsuario && i.Estado != EstadoInscripcion.Cancelada).ToList();
        }
    }

    public IReadOnlyList<InscripcionActividad> ObtenerInscripcionesActividad(string idActividad)
    {
        lock (_sync)
        {
            LimpiarReservasVencidas();
            return _inscripciones.Where(i => i.IdActividad == idActividad && i.Estado != EstadoInscripcion.Cancelada).ToList();
        }
    }

    public bool EstaInscrito(string idUsuario, string idActividad)
    {
        lock (_sync)
        {
            LimpiarReservasVencidas();
            return _inscripciones.Any(i => i.IdUsuario == idUsuario && i.IdActividad == idActividad && i.Estado != EstadoInscripcion.Cancelada);
        }
    }

    public ResultadoInscripcion InscribirConResultado(string idUsuario, string idActividad)
    {
        lock (_sync)
        {
            LimpiarReservasVencidas();
            var actividad = _programa.FirstOrDefault(a => a.Id == idActividad);
            if (actividad is null) return new(false, "La actividad no existe.");
            if (EstaInscritoSinBloqueo(idUsuario, idActividad)) return new(false, "Ya estás inscrito en esta actividad.");
            if (actividad.CupoMaximo <= 0) return new(false, "La actividad no tiene cupo configurado.");
            if (actividad.Inscritos >= actividad.CupoMaximo) return new(false, "Cupo lleno.");
            if (actividad.Inicio.HasValue && actividad.Fin.HasValue &&
                _inscripciones.Any(i => i.IdUsuario == idUsuario && i.Estado != EstadoInscripcion.Cancelada &&
                    _programa.Any(a => a.Id == i.IdActividad && SeTraslapan(actividad, a))))
                return new(false, "Tu horario se traslapa con otra actividad.");

            var ahora = DateTime.UtcNow;
            _inscripciones.Add(new InscripcionActividad
            {
                IdUsuario = idUsuario,
                IdActividad = idActividad,
                Monto = actividad.Precio,
                Estado = actividad.Precio == 0 ? EstadoInscripcion.Pagada : EstadoInscripcion.Pendiente,
                PagoRealizado = actividad.Precio == 0,
                FechaPago = actividad.Precio == 0 ? ahora : null,
                ReservaHasta = actividad.Precio == 0 ? null : ahora.Add(DuracionReserva)
            });
            ActualizarCupos();
            return new(true, actividad.Precio == 0 ? "La inscripción se confirmó correctamente." : "Cupo reservado durante 15 minutos. Completa el pago para confirmar.");
        }
    }

    public bool Inscribir(string idUsuario, string idActividad) => InscribirConResultado(idUsuario, idActividad).Correcta;

    public bool Pagar(string idUsuario, string idActividad, string metodo = MetodoPago.Tarjeta)
    {
        lock (_sync)
        {
            LimpiarReservasVencidas();
            var inscripcion = _inscripciones.FirstOrDefault(i => i.IdUsuario == idUsuario && i.IdActividad == idActividad && i.Estado == EstadoInscripcion.Pendiente);
            var actividad = _programa.FirstOrDefault(a => a.Id == idActividad);
            if (inscripcion is null || actividad is null || actividad.Inscritos > actividad.CupoMaximo) return false;
            inscripcion.Estado = EstadoInscripcion.Pagada;
            inscripcion.PagoRealizado = true;
            inscripcion.MetodoPago = metodo;
            inscripcion.FechaPago = DateTime.UtcNow;
            inscripcion.ReservaHasta = null;
            ActualizarCupos();
            return true;
        }
    }

    public bool Cancelar(string idUsuario, string idActividad)
    {
        lock (_sync)
        {
            var inscripcion = _inscripciones.FirstOrDefault(i => i.IdUsuario == idUsuario && i.IdActividad == idActividad && i.Estado != EstadoInscripcion.Cancelada);
            if (inscripcion is null) return false;
            inscripcion.Estado = EstadoInscripcion.Cancelada;
            inscripcion.ReservaHasta = null;
            ActualizarCupos();
            return true;
        }
    }

    public bool ConfirmarAsistencia(string idUsuario, string idActividad, string codigo)
    {
        lock (_sync)
        {
            if (!_codigos.TryGetValue(idActividad, out var valido) || valido.Expira < DateTime.UtcNow || !string.Equals(valido.Codigo, codigo.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
            var inscripcion = _inscripciones.FirstOrDefault(i => i.IdUsuario == idUsuario && i.IdActividad == idActividad && i.Estado == EstadoInscripcion.Pagada);
            if (inscripcion is null) return false;
            inscripcion.AsistenciaConfirmada = true;
            inscripcion.FechaAsistencia = DateTime.UtcNow;
            return true;
        }
    }

    public CodigoAsistencia GenerarCodigoAsistencia(string idActividad)
    {
        lock (_sync)
        {
            if (!_programa.Any(a => a.Id == idActividad)) throw new InvalidOperationException("La actividad no existe.");
            var codigo = new CodigoAsistencia(Random.Shared.Next(100000, 999999).ToString(), DateTime.UtcNow.AddMinutes(15));
            _codigos[idActividad] = codigo;
            return codigo;
        }
    }

    public bool ValidarHorario(string idActividad, string idSala, DateTime inicio, DateTime fin, out string error)
    {
        lock (_sync)
        {
            error = "";
            if (fin <= inicio) { error = "La hora final debe ser posterior a la inicial."; return false; }
            var conflicto = _programa.Any(a => a.Id != idActividad && a.IdSala == idSala && a.Inicio.HasValue && a.Fin.HasValue &&
                a.Inicio.Value.Date == inicio.Date && inicio < a.Fin.Value && fin > a.Inicio.Value);
            if (conflicto) { error = "La sala ya tiene otra actividad en ese horario."; return false; }
            return true;
        }
    }

    public async Task GuardarSalaAsync(Sala sala)
    {
        if (sala.CupoMaximo <= 0 || string.IsNullOrWhiteSpace(sala.Nombre)) throw new InvalidOperationException("La sala requiere nombre y cupo máximo.");
        sala.Nombre = sala.Nombre.Trim();
        await CrearContenedoresSiHaceFaltaAsync();
        await _salasContainer.UpsertItemAsync(sala, new PartitionKey(sala.Id));

        lock (_sync)
        {
            var actual = _salas.FirstOrDefault(s => s.Id == sala.Id);
            if (actual is null) _salas.Add(sala);
            else { actual.Nombre = sala.Nombre; actual.CupoMaximo = sala.CupoMaximo; }
            foreach (var actividad in _programa.Where(a => a.IdSala == sala.Id)) actividad.CupoMaximo = sala.CupoMaximo;
            ActualizarCupos();
        }
    }

    public async Task GuardarActividadAsync(Actividad actividad)
    {
        lock (_sync)
        {
            var sala = _salas.FirstOrDefault(s => s.Id == actividad.IdSala) ?? throw new InvalidOperationException("Selecciona una sala válida.");
            if (!ValidarHorario(actividad.Id, actividad.IdSala, actividad.Inicio ?? default, actividad.Fin ?? default, out var error)) throw new InvalidOperationException(error);
            actividad.Lugar = sala.Nombre;
            actividad.CupoMaximo = sala.CupoMaximo;
        }

        if (string.IsNullOrWhiteSpace(actividad.Fecha))
            throw new InvalidOperationException("La actividad requiere una fecha para guardarse en Cosmos DB.");

        await CrearContenedoresSiHaceFaltaAsync();
        await _actividadesContainer.UpsertItemAsync(actividad, new PartitionKey(actividad.Fecha));

        lock (_sync)
        {
            var actual = _programa.FirstOrDefault(a => a.Id == actividad.Id);
            if (actual is null) _programa.Add(actividad);
            else
            {
                var index = _programa.IndexOf(actual);
                _programa[index] = actividad;
            }
            ActualizarCupos();
        }
    }

    private void LimpiarReservasVencidas()
    {
        foreach (var i in _inscripciones.Where(i => i.Estado == EstadoInscripcion.Pendiente && i.ReservaHasta <= DateTime.UtcNow).ToList())
        {
            i.Estado = EstadoInscripcion.Cancelada;
            i.ReservaHasta = null;
        }
        ActualizarCupos();
    }

    private void ActualizarCupos()
    {
        foreach (var actividad in _programa)
        {
            actividad.Inscritos = _inscripciones.Count(i => i.IdActividad == actividad.Id && (i.Estado == EstadoInscripcion.Pagada || i.Estado == EstadoInscripcion.Pendiente));
            actividad.EstadoCupo = actividad.Inscritos >= actividad.CupoMaximo ? EstadoActividad.Llena : EstadoActividad.Disponible;
        }
    }

    private bool EstaInscritoSinBloqueo(string idUsuario, string idActividad) =>
        _inscripciones.Any(i => i.IdUsuario == idUsuario && i.IdActividad == idActividad && i.Estado != EstadoInscripcion.Cancelada);

    private static bool SeTraslapan(Actividad a, Actividad b) =>
        a.Inicio!.Value.Date == b.Inicio!.Value.Date && a.Inicio.Value < b.Fin!.Value && a.Fin!.Value > b.Inicio.Value;
}
