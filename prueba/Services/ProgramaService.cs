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

    Task<LugaresCategoria> LugaresAsync(string categoria);
}

public class ProgramaService : IProgramaService
{
    private static readonly SemaphoreSlim Candado = new(1, 1);   

    private readonly ICongresoService _congreso;
    private readonly IPonenciasCrudService _ponencias;
    private readonly IParticipantesCrudService _participantes;
    private readonly IPagosService _pagos;

    public ProgramaService(ICongresoService congreso, IPonenciasCrudService ponencias,
        IParticipantesCrudService participantes, IPagosService pagos)
    {
        _congreso = congreso;
        _ponencias = ponencias;
        _participantes = participantes;
        _pagos = pagos;
    }

    private static bool Igual(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public async Task<LugaresCategoria> LugaresAsync(string categoria)
    {
        var c = await _congreso.GetAsync();
        var capacidad = c.HorarioDe(categoria)?.Capacidad() ?? 0;
        var ocupados = (await _ponencias.GetAllAsync())
            .Count(p => Igual(p.Categoria, categoria) && p.Estado != EstadoPonencia.Rechazada);
        return new LugaresCategoria(capacidad, ocupados);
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
            var congreso = await _congreso.GetAsync();
            var ponencias = await _ponencias.GetAllAsync();
            var participantes = await _participantes.GetAllAsync();
            var confirmados = (await _pagos.GetAllAsync())
                .Where(x => x.EstadoPago == EstadoPago.Confirmado).ToList();

            var pagoPorPonente = new Dictionary<string, DateTime>();
            foreach (var part in participantes.Where(x => x.Ponente != null))
            {
                var pg = confirmados.Where(x => x.IdParticipante == part.Id)
                                    .OrderBy(x => x.FechaPago).FirstOrDefault();
                if (pg != null) pagoPorPonente[part.Ponente!.IdPonente] = pg.FechaPago;
            }

            foreach (var p in ponencias.Where(x => x.SlotIndex.HasValue).ToList())
            {
                var h = congreso.HorarioDe(p.Categoria);
                var vigente = p.Estado != EstadoPonencia.Rechazada
                              && h is not null && h.Fecha.HasValue
                              && p.SlotIndex!.Value < h.Capacidad()
                              && pagoPorPonente.ContainsKey(p.IdPonente);

                if (!vigente)
                {
                    p.LimpiarHorario();
                    await _ponencias.GuardarAsync(p);
                }
                else if (Aplicar(p, congreso, h!))
                {
                    await _ponencias.GuardarAsync(p);
                }
            }

            int asignadas = 0, sinLugar = 0;
            var pendientes = ponencias
                .Where(x => !x.SlotIndex.HasValue
                            && x.Estado != EstadoPonencia.Rechazada
                            && pagoPorPonente.ContainsKey(x.IdPonente))
                .OrderBy(x => pagoPorPonente[x.IdPonente])
                .ThenBy(x => x.FechaRegistro)
                .ToList();

            foreach (var p in pendientes)
            {
                var h = congreso.HorarioDe(p.Categoria);
                if (h is null || !h.Fecha.HasValue || h.Capacidad() < 1) { sinLugar++; continue; }

                var usados = ponencias
                    .Where(x => x.SlotIndex.HasValue && Igual(x.Categoria, p.Categoria))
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