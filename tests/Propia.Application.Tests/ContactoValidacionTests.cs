using Propia.Application.Directorio;
using Xunit;

namespace Propia.Application.Tests;

// T9 (manual de Terceros): formato de correo y telefono en el Directorio.
public class ContactoValidacionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ana@correo.com")]
    [InlineData("ana.perez+pqr@empresa.com.co")]
    public void Correos_validos(string? email) => Assert.True(ContactoValidacion.EmailValido(email));

    [Theory]
    [InlineData("sin-arroba")]
    [InlineData("a@b")]
    [InlineData("ana@@correo.com")]
    [InlineData("ana @correo.com")]
    [InlineData("ana@correo.")]
    public void Correos_invalidos(string email) => Assert.False(ContactoValidacion.EmailValido(email));

    [Theory]
    [InlineData(null)]
    [InlineData("3001112233")]
    [InlineData("+57 300 111 2233")]
    [InlineData("(604) 444-5566")]
    [InlineData("604 444 5566 ext 12")]
    [InlineData("4445566")]
    public void Telefonos_validos(string? tel) => Assert.True(ContactoValidacion.TelefonoValido(tel));

    [Theory]
    [InlineData("12")]
    [InlineData("123456")]
    [InlineData("300-ABC-2233")]
    [InlineData("1234567890123456")]
    public void Telefonos_invalidos(string tel) => Assert.False(ContactoValidacion.TelefonoValido(tel));

    [Fact]
    public void Validar_lanza_con_mensaje_claro()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ContactoValidacion.Validar("sin-arroba", null));
        Assert.Contains("correo", ex.Message);
        ex = Assert.Throws<InvalidOperationException>(() => ContactoValidacion.Validar(null, "12"));
        Assert.Contains("d\u00edgitos", ex.Message);
    }

    [Fact]
    public void OrNull_descarta_lo_mal_escrito() // datos leidos por la IA: no frenan el alta
    {
        Assert.Null(ContactoValidacion.EmailONull("sin-arroba"));
        Assert.Equal("ana@correo.com", ContactoValidacion.EmailONull(" ana@correo.com "));
        Assert.Null(ContactoValidacion.TelefonoONull("12"));
    }
}
