using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using prueba.Data;

namespace prueba.Services;

public sealed record CertificadoPdf(string NombreArchivo, byte[] Contenido, CertificadoActividad Datos);

public interface ICertificadosService
{
    Task<CertificadoPdf> GenerarAsync(string idUsuario, string idActividad);
}

public sealed class CertificadosService : ICertificadosService
{
    private readonly IActividadesService _actividades;
    private readonly IParticipantesCrudService _participantes;

    public CertificadosService(IActividadesService actividades, IParticipantesCrudService participantes)
    {
        _actividades = actividades;
        _participantes = participantes;
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public async Task<CertificadoPdf> GenerarAsync(string idUsuario, string idActividad)
    {
        await _actividades.CargarAsync();
        var inscripcion = _actividades.ObtenerInscripciones(idUsuario)
            .FirstOrDefault(i => i.IdActividad == idActividad);
        if (inscripcion is null || inscripcion.Estado != EstadoInscripcion.Pagada)
            throw new InvalidOperationException("El certificado requiere una inscripción pagada.");
        if (!inscripcion.AsistenciaConfirmada)
            throw new InvalidOperationException("Confirma tu asistencia con el código temporal para generar el certificado.");

        var actividad = _actividades.ObtenerPrograma().FirstOrDefault(a => a.Id == idActividad)
            ?? throw new InvalidOperationException("La actividad no existe.");
        var participante = await _participantes.GetByUsuarioAsync(idUsuario)
            ?? throw new InvalidOperationException("Completa primero tus datos de participante.");

        var nombre = string.Join(" ", new[] { participante.Nombre, participante.Apellido_paterno, participante.Apellido_materno }
            .Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
        var esPonente = (participante.Tipo_participacion ?? "").Contains("ponente", StringComparison.OrdinalIgnoreCase);
        var datos = new CertificadoActividad
        {
            IdUsuario = idUsuario,
            IdActividad = idActividad,
            Rol = esPonente ? "ponente" : "asistente"
        };

        var pdf = Document.Create(document => document.Page(page =>
        {
            page.Margin(50);
            page.Header().AlignCenter().Text("CERTIFICADO DE PARTICIPACIÓN").Bold().FontSize(22).FontColor(Colors.Blue.Darken2);
            page.Content().PaddingVertical(50).Column(column =>
            {
                column.Item().AlignCenter().Text("Se otorga el presente certificado a").FontSize(14);
                column.Item().PaddingTop(20).AlignCenter().Text(nombre).Bold().FontSize(28);
                column.Item().PaddingTop(20).AlignCenter().Text($"por su participación como {datos.Rol} en la actividad").FontSize(14);
                column.Item().PaddingTop(12).AlignCenter().Text(actividad.Nombre).Bold().FontSize(20);
                column.Item().PaddingTop(12).AlignCenter().Text($"Fecha: {actividad.Inicio?.ToString("dd/MM/yyyy") ?? actividad.Fecha}").FontSize(13);
                column.Item().PaddingTop(35).AlignCenter().Text($"Código de verificación: {datos.CodigoVerificacion}").FontSize(11);
            });
            page.Footer().AlignCenter().Text("Documento generado por el sistema de congresos").FontSize(9).FontColor(Colors.Grey.Darken1);
        })).GeneratePdf();

        return new CertificadoPdf($"certificado-{actividad.Id}-{datos.CodigoVerificacion}.pdf", pdf, datos);
    }
}
