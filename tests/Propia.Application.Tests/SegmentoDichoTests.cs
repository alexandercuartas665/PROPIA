using System.Text;
using Propia.Application.Comunicaciones;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Destinatarios de un comunicado dichos en palabras: lo que no se entiende se pregunta, nunca se amplia.</summary>
public class SegmentoDichoTests
{
    private static readonly Guid U1 = Guid.NewGuid();
    private static readonly SegmentoOpcionesDto Op = new(
        new[] { new SegmentoUnidadOpcionDto(U1, "1-0101"), new SegmentoUnidadOpcionDto(Guid.NewGuid(), "1-0102"), new SegmentoUnidadOpcionDto(Guid.NewGuid(), "2-0102") },
        new[] { "1", "2" }, new[] { 1, 3 }, new[] { "Consejo de administraci\u00f3n" });

    private static string Texto(params string[] dichos)
    {
        var (s, error) = SegmentoDicho.Leer(dichos, Op);
        return error ?? string.Join(" + ", s.Select(x => SegmentoComunicado.Texto(x.Tipo, x.ValorJson)).OrderBy(x => x, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("todos", "Toda la comunidad")]
    [InlineData("Toda la comunidad", "Toda la comunidad")]
    [InlineData("a todos los propietarios", "Propietarios")]
    [InlineData("inquilinos", "Arrendatarios")]
    [InlineData("Residentes de la Torre 2", "Residentes + Torre 2")]
    [InlineData("propietarios en mora", "En mora + Propietarios")]
    [InlineData("los que est\u00e1n al d\u00eda", "Al d\u00eda")]
    [InlineData("con acuerdo de pago", "Con acuerdo de pago")]
    [InlineData("piso 3", "Piso 3")]
    [InlineData("unidad 1-0101", "Unidad 1-0101")]
    [InlineData("apto 0101", "Unidad 1-0101")]
    [InlineData("etiqueta Consejo de Administracion", "Etiqueta: Consejo de administraci\u00f3n")]
    public void Entiende(string dicho, string esperado) => Assert.Equal(esperado, Texto(dicho));

    [Theory]
    [InlineData("propietarios de parqueaderos", "parqueaderos")]
    [InlineData("torre 9", "No existe la torre '9'")]
    [InlineData("torre 1 y 2", "No entendi '2'")]
    [InlineData("piso 8", "Ninguna unidad esta en el piso 8")]
    [InlineData("unidad 0102", "varias unidades")]
    [InlineData("unidad 9-999", "No existe la unidad")]
    [InlineData("etiqueta vecinos", "No existe la etiqueta")]
    [InlineData("los de la", "No entendi los destinatarios")]
    public void Lo_que_no_se_entiende_es_un_error_y_no_amplia_los_destinatarios(string dicho, string motivo) => Assert.Contains(motivo, Texto(dicho));

    [Fact]
    public void Suma_varios_sin_repetir_y_rechaza_mezclar_todos_con_un_grupo()
    {
        Assert.Equal("Arrendatarios + Propietarios", Texto("propietarios", "arrendatarios", "Propietarios"));
        Assert.Contains("mezclan", Texto("todos", "torre 1"));
        Assert.Contains("Falta saber a quien", Texto());
        Assert.Contains("Falta saber a quien", Texto(" "));
        Assert.Contains(U1.ToString(), SegmentoDicho.Leer(new[] { "unidad 1-0101" }, Op).Segmentos.Single().ValorJson);
        Assert.Null(SegmentoComunicado.Validar(TipoSegmento.Unidad, SegmentoDicho.Leer(new[] { "unidad 1-0101" }, Op).Segmentos.Single().ValorJson));
    }

    [Fact]
    public void El_tipo_del_archivo_sale_de_su_contenido()
    {
        Assert.Equal("application/pdf", ArchivoComunicado.Tipo(Encoding.ASCII.GetBytes("%PDF-1.7 x"))!.Value.Mime);
        Assert.Equal(".png", ArchivoComunicado.Tipo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1 })!.Value.Extension);
        Assert.Equal(".jpg", ArchivoComunicado.Tipo(new byte[] { 0xFF, 0xD8, 0xFF, 1 })!.Value.Extension);
        Assert.Null(ArchivoComunicado.Tipo(Encoding.ASCII.GetBytes("<html>")));
        Assert.Null(ArchivoComunicado.Tipo(Array.Empty<byte>()));
    }
}
