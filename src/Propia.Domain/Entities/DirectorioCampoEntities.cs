using Propia.Domain.Common;
using Propia.Domain.Enums;

namespace Propia.Domain.Entities;

/// <summary>
/// Campo propio (columna personalizada) del Directorio de terceros, a nivel de copropiedad. Catalogo
/// PROPIO de Terceros (personas y empresas), separado del de Residentes: el valor cuelga de la persona o
/// la empresa en la copropiedad, tenga o no unidad (manual Terceros, hallazgo T21).
/// </summary>
public class DirectorioCampoDefinicion : TenantEntity
{
    public string Label { get; set; } = string.Empty;
    public int Orden { get; set; }
    public TipoCampoTablero Tipo { get; set; } = TipoCampoTablero.Texto;
    public string? Opciones { get; set; }
    /// <summary>Nota/ayuda del campo (opcional).</summary>
    public string? Descripcion { get; set; }
}

/// <summary>Valor de un campo propio del Directorio para una persona o una empresa de la copropiedad.</summary>
public class DirectorioCampoValor : TenantEntity
{
    public Guid DefinicionId { get; set; }
    public DirectorioCampoDefinicion? Definicion { get; set; }
    public EntidadDirectorio EntidadTipo { get; set; }
    /// <summary>Persona.Id o Empresa.Id (segun EntidadTipo).</summary>
    public Guid EntidadId { get; set; }
    public string? Valor { get; set; }
}
