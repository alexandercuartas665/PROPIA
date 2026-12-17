using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Firmas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Propia.Infrastructure.Firmas;

// Sello del sobre: cuando firma el ultimo, se arma el PDF final = documento original (intacto) + "Hoja de firmas y
// evidencias" (QuestPDF) unidos con DocumentOperation (qpdf, incluido en QuestPDF). El hash del original no cambia;
// el PDF final lleva su propio SHA-256 (FirmadoHash). Si algo falla, el sobre queda Firmado igual y se registra el
// error en la trazabilidad: el documento original y las firmas siguen guardados.
public partial class FirmasService
{
    private static readonly TimeSpan Co = TimeSpan.FromHours(-5);

    private async Task SellarAsync(SolicitudFirma s, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        s.SelladoAt = ahora;
        try
        {
            var original = await _storage.DownloadAsync(s.DocumentoKey, ct) ?? throw new InvalidOperationException("No se encontr\u00f3 el documento original.");
            var firmas = new Dictionary<Guid, byte[]>();
            foreach (var f in s.Firmantes.Where(f => f.FirmaKey != null))
            {
                var b = await _storage.DownloadAsync(f.FirmaKey!, ct);
                if (b is not null) firmas[f.Id] = b;
            }
            var copropiedad = await _db.Tenants.AsNoTracking().Where(t => t.Id == s.TenantId).Select(t => t.Nombre).FirstOrDefaultAsync(ct) ?? "";
            var final = UnirConEvidencias(original, HojaEvidencias(s, firmas, copropiedad, ahora));
            s.FirmadoKey = $"tenants/{s.TenantId:N}/firmas/{s.Id:N}/firmado.pdf";
            using (var ms = new MemoryStream(final)) await _storage.UploadAsync(s.FirmadoKey, ms, "application/pdf", ct);
            s.FirmadoHash = Convert.ToHexString(SHA256.HashData(final)).ToLowerInvariant();
            Evento(s, TipoEventoFirma.Sellado, "Sistema", "Documento sellado y cerrado. Se gener\u00f3 el PDF final con la hoja de evidencias.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Firmas: no se pudo sellar el sobre {Sobre}", s.Id);
            s.FirmadoKey = null;
            s.FirmadoHash = null;
            Evento(s, TipoEventoFirma.Sellado, "Sistema", "Todas las firmas quedaron registradas, pero no se pudo generar el PDF sellado.");
        }
    }

    /// <summary>Une el original con la hoja de evidencias (qpdf via QuestPDF.DocumentOperation, sobre archivos temporales).</summary>
    private static byte[] UnirConEvidencias(byte[] original, byte[] evidencias)
    {
        var dir = Path.Combine(Path.GetTempPath(), "propia-firmas", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "original.pdf");
            var b = Path.Combine(dir, "evidencias.pdf");
            var o = Path.Combine(dir, "final.pdf");
            File.WriteAllBytes(a, original);
            File.WriteAllBytes(b, evidencias);
            DocumentOperation.LoadFile(a).MergeFile(b).Save(o);
            return File.ReadAllBytes(o);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temporal: no importa si queda */ }
        }
    }

    /// <summary>Hoja de firmas y evidencias (PDF de una o mas paginas).</summary>
    internal static byte[] HojaEvidencias(SolicitudFirma s, IReadOnlyDictionary<Guid, byte[]> firmas, string copropiedad, DateTimeOffset sellado)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        const string brand = "#6D4FE3", hi = "#1B2A3A", mid = "#516F90", low = "#7C98B6", borde = "#E1E8EE", suave = "#F7F5FE";
        static string F(DateTimeOffset? t) => t is { } v ? v.ToOffset(Co).ToString("dd/MM/yyyy HH:mm:ss") + " (hora Colombia)" : "\u2014";

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.Letter);
                page.Margin(36);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontFamily("Helvetica").FontSize(9).FontColor(hi));

                page.Header().Column(col =>
                {
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("Hoja de firmas y evidencias").FontSize(16).Bold().FontColor(brand);
                            c.Item().Text(copropiedad).FontSize(10).FontColor(mid);
                        });
                        r.ConstantItem(150).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text(s.Codigo).FontSize(12).Bold();
                            c.Item().AlignRight().Text(FirmasCatalogo.EstadoLabel(s.Estado)).FontSize(9).FontColor(mid);
                        });
                    });
                    col.Item().PaddingTop(8).LineHorizontal(1).LineColor(borde);
                });

                page.Content().PaddingTop(10).Column(col =>
                {
                    col.Spacing(10);

                    col.Item().Background(suave).Padding(10).Column(c =>
                    {
                        c.Spacing(3);
                        void Fila(string k, string v) => c.Item().Row(r =>
                        {
                            r.ConstantItem(150).Text(k).FontColor(mid);
                            r.RelativeItem().Text(v);
                        });
                        Fila("Documento", s.Titulo);
                        Fila("Tipo", s.TipoDocumento);
                        Fila("Archivo original", s.DocumentoNombre);
                        Fila("Hash del original (SHA-256)", s.DocumentoHash);
                        Fila("Solicitado por", s.CreadoPorNombre);
                        Fila("Creado", F(s.CreatedAt));
                        Fila("Enviado a firmar", F(s.EnviadoAt));
                        Fila("Orden de firma", FirmasCatalogo.ModalidadLabel(s.Modalidad));
                        if (!string.IsNullOrWhiteSpace(s.RelacionadoEtiqueta)) Fila("Relacionado con", s.RelacionadoEtiqueta!);
                        Fila("Sellado", F(sellado));
                    });

                    col.Item().Text("Firmantes").FontSize(11).Bold().FontColor(brand);
                    foreach (var f in s.Firmantes.OrderBy(x => x.Orden))
                    {
                        col.Item().Border(1).BorderColor(borde).Padding(8).Row(r =>
                        {
                            r.ConstantItem(170).Height(70).AlignMiddle().AlignCenter().Element(e =>
                            {
                                if (firmas.TryGetValue(f.Id, out var img))
                                {
                                    try { e.Image(img).FitArea(); }
                                    catch { e.Text(f.FirmaTexto ?? f.Nombre).Italic().FontSize(14); }
                                }
                                else e.Text("Sin imagen").FontColor(low);
                            });
                            r.ConstantItem(10);
                            r.RelativeItem().Column(c =>
                            {
                                c.Spacing(2);
                                c.Item().Text($"{f.Orden}. {f.Nombre}").Bold().FontSize(10);
                                c.Item().Text($"{f.Rol}" + (string.IsNullOrWhiteSpace(f.Email) ? "" : $" \u00b7 {f.Email}")).FontColor(mid);
                                c.Item().Text($"M\u00e9todo: {FirmasCatalogo.MetodoLabel(f.Metodo)} \u00b7 {(f.FirmaModo is { } m ? ModoTexto(m) : "\u2014")}");
                                c.Item().Text($"Firm\u00f3: {F(f.FirmadoAt)}");
                                c.Item().Text($"Abri\u00f3 el documento: {F(f.VistoAt)}").FontColor(mid);
                                c.Item().Text($"IP: {f.Ip ?? "\u2014"}").FontColor(mid);
                                if (!string.IsNullOrWhiteSpace(f.UserAgent))
                                    c.Item().Text($"Dispositivo: {f.UserAgent}").FontSize(7).FontColor(low);
                            });
                        });
                    }

                    col.Item().Text("Trazabilidad").FontSize(11).Bold().FontColor(brand);
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { cd.ConstantColumn(130); cd.ConstantColumn(130); cd.RelativeColumn(); });
                        foreach (var e in s.Eventos.OrderBy(x => x.Secuencia))
                        {
                            t.Cell().BorderBottom(1).BorderColor(borde).PaddingVertical(3).Text(e.CreatedAt == default ? F(sellado) : F(e.CreatedAt)).FontSize(7.5f).FontColor(mid);
                            t.Cell().BorderBottom(1).BorderColor(borde).PaddingVertical(3).Text(e.Quien).FontSize(8);
                            t.Cell().BorderBottom(1).BorderColor(borde).PaddingVertical(3).Text(e.Detalle).FontSize(8);
                        }
                    });
                });

                page.Footer().Column(c =>
                {
                    c.Item().LineHorizontal(1).LineColor(borde);
                    c.Item().PaddingTop(4).Text("Registro de firma electr\u00f3nica (Ley 527 de 1999 y Decreto 2364 de 2012). El hash SHA-256 identifica el documento original: cualquier cambio en el archivo produce un hash distinto. Operado por A&D GROUP S.A.S. - PROPIA.")
                        .FontSize(7).FontColor(low);
                });
            });
        });
        return doc.GeneratePdf();
    }
}
