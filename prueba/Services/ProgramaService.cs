using prueba.Components.Pages;
using prueba.Data;

namespace prueba.Services;

public record ResumenSync(int Asignadas, int SinLugar);

public record LugaresCategoria(int Capacidad, int Ocupados)
{
    public int Disponibles => Math.Max(0, Capacidad - Ocupados);
}

public interface IProgramaService
{
    Task<ResumenSync> SincronizarAsync();

    Task<LugaresCategoria> LugaresAsync(string idCongreso, string categoria);

    Task<IReadOnlyList<Actividad>> SincronizarActividadesAsync();
}

public class ProgramaService : IProgramaService
{
    private static readonly SemaphoreSlim Candado = new(1, 1);

    private readonly ICongresoService _congreso;
    private readonly IPonenciasCrudService _ponencias;
    private readonly IParticipantesCrudService _participantes;
    private readonly IPagosService _pagos;
    private readonly IActividadesService _actividades;

    public ProgramaService(ICongresoService congreso, IPonenciasCrudService ponencias,
        IParticipantesCrudService participantes, IPagosService pagos, IActividadesService actividades)
    {
        _congreso = congreso;
        _ponencias = ponencias;
        _participantes = participantes;
        _pagos = pagos;
        _actividades = actividades;
    }

    private static bool Igual(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public async Task<LugaresCategoria> LugaresAsync(string idCongreso, string categoria)
    {
        var c = await _congreso.GetPorIdAsync(idCongreso) ?? new Congreso();
        var capacidad = c.HorarioDe(categoria)?.Capacidad() ?? 0;
        var ocupados = (await _ponencias.GetAllAsync())
            .Count(p => p.IdCongreso == idCongreso
                        && Igual(p.Categoria, categoria)
                        && p.Estado != EstadoPonencia.Rechazada);
        return new LugaresCategoria(capacidad, ocupados);
    }

    public async Task<IReadOnlyList<Actividad>> SincronizarActividadesAsync()
    {
        await _actividades.CargarAsync();
        await SincronizarAsync();

        var ponencias = await _ponencias.GetAllAsync();
        var participantes = await _participantes.GetAllAsync();
        var salas = _actividades.ObtenerSalas();
        var nombresPonentes = participantes
            .Where(x => x.Ponente is not null)
            .GroupBy(x => x.Ponente!.IdPonente, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => $"{g.First().Nombre} {g.First().Apellido_paterno}".Trim(),
                StringComparer.OrdinalIgnoreCase);

        var actividades = ponencias
            .Where(p => p.Estado == EstadoPonencia.Aceptada
                        && p.SlotIndex.HasValue
                        && p.FechaPresentacion.HasValue)
            .Select(p =>
            {
                var sala = salas.FirstOrDefault(s => string.Equals(
                    s.Nombre.Trim(), p.SedeAsignada.Trim(), StringComparison.OrdinalIgnoreCase));
                var nombrePonente = nombresPonentes.GetValueOrDefault(p.IdPonente, p.IdPonente);

                return new Actividad
                {
                    Id = $"ponencia:{p.Id}",
                    Nombre = p.Titulo,
                    Descripcion = p.Resumen,
                    Fecha = p.FechaPresentacion!.Value.ToString("dd/MM/yyyy"),
                    Horario = $"{p.HoraInicio} - {p.HoraFin}",
                    Lugar = p.SedeAsignada,
                    Categoria = p.Categoria,
                    IdSala = sala?.Id ?? "",
                    NombrePonente = nombrePonente,
                    Inicio = p.FechaPresentacion.Value.Date,
                    Fin = p.FechaPresentacion.Value.Date,
                    Precio = 0,
                    CupoMaximo = sala?.CupoMaximo ?? 0
                };
            })
            .ToList();

        _actividades.ReemplazarPrograma(actividades);
        return _actividades.ObtenerPrograma();
    }

    private static bool Aplicar(Ponencia p, Congreso c, HorarioCategoria h)
    {
        var (ini, fin) = h.Slot(p.SlotIndex!.Value);
        var sede = c.SedeDe(p.Categoria) ?? "";
        var fecha = h.Fecha?.Date;

        var cambio = p.SedeAsignada != sede || p.FechaPresentacion != fecha
                     || p.HoraInicio != ini || p.HoraFin != fin;

        p.SedeAsignada = sede;
        p.FechaPresentacion = fecha;
        p.HoraInicio = ini;
        p.HoraFin = fin;
        return cambio;
    }

    public async Task<ResumenSync> SincronizarAsync()
    {
        await Candado.WaitAsync();
        try
        {
            var congresos = (await _congreso.GetTodosAsync()).ToDictionary(c => c.Id);
            if (!congresos.ContainsKey("congreso"))
                congresos["congreso"] = await _congreso.GetAsync();

            var ponencias = await _ponencias.GetAllAsync();
            var confirmados = (await _pagos.GetAllAsync())
                .Where(x => x.EstadoPago == EstadoPago.Confirmado).ToList();

            var participantes = await _participantes.GetAllAsync();
            var ponentesConPagoGeneral = participantes
                .Where(x => confirmados.Any(p => p.IdParticipante == x.Id
                                                 && string.IsNullOrWhiteSpace(p.IdPonencia)))
                .Select(x => x.Ponente?.IdPonente)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var pagoPorPonencia = confirmados
                .Where(x => !string.IsNullOrWhiteSpace(x.IdPonencia))
                .GroupBy(x => x.IdPonencia)
                .ToDictionary(g => g.Key, g => g.Min(x => x.FechaPago));

            var pagoPorPonente = participantes
                .Where(x => x.Ponente is not null
                            && ponentesConPagoGeneral.Contains(x.Ponente.IdPonente))
                .ToDictionary(
                    x => x.Ponente!.IdPonente,
                    x => confirmados
                        .Where(p => p.IdParticipante == x.Id
                                    && string.IsNullOrWhiteSpace(p.IdPonencia))
                        .Min(p => p.FechaPago),
                    StringComparer.OrdinalIgnoreCase);

            bool TienePago(Ponencia p) => pagoPorPonencia.ContainsKey(p.Id)
                || pagoPorPonente.ContainsKey(p.IdPonente);

            DateTime FechaPago(Ponencia p) => pagoPorPonencia.TryGetValue(p.Id, out var fecha)
                ? fecha
                : pagoPorPonente[p.IdPonente];

            foreach (var p in ponencias.Where(x => x.SlotIndex.HasValue).ToList())
            {
                var congreso = congresos.GetValueOrDefault(p.IdCongreso);
                var h = congreso?.HorarioDe(p.Categoria);
                var vigente = p.Estado != EstadoPonencia.Rechazada
                              && h is not null && h.Fecha.HasValue
                              && p.SlotIndex!.Value < h.Capacidad()
                              && p.Estado == EstadoPonencia.Aceptada
                              && TienePago(p);

                if (!vigente)
                {
                    p.LimpiarHorario();
                    await _ponencias.GuardarAsync(p);
                }
                else if (Aplicar(p, congreso!, h!))
                {
                    await _ponencias.GuardarAsync(p);
                }
            }

            int asignadas = 0, sinLugar = 0;
            var pendientes = ponencias
                .Where(x => !x.SlotIndex.HasValue
                            && x.Estado != EstadoPonencia.Rechazada
                            && x.Estado == EstadoPonencia.Aceptada
                            && TienePago(x))
                .OrderBy(FechaPago)
                .ThenBy(x => x.FechaRegistro)
                .ToList();

            foreach (var p in pendientes)
            {
                var congreso = congresos.GetValueOrDefault(p.IdCongreso);
                var h = congreso?.HorarioDe(p.Categoria);
                if (congreso is null || h is null || !h.Fecha.HasValue || h.Capacidad() < 1) { sinLugar++; continue; }

                var usados = ponencias
                    .Where(x => x.SlotIndex.HasValue
                                && x.IdCongreso == p.IdCongreso
                                && Igual(x.Categoria, p.Categoria))
                    .Select(x => x.SlotIndex!.Value).ToHashSet();

                var idx = Enumerable.Range(0, h.Capacidad()).FirstOrDefault(i => !usados.Contains(i), -1);
                if (idx < 0) { sinLugar++; continue; }

                p.SlotIndex = idx;
                Aplicar(p, congreso, h);
                await _ponencias.GuardarAsync(p);
                asignadas++;
            }

            return new ResumenSync(asignadas, sinLugar);
        }
        finally { Candado.Release(); }
    }
}