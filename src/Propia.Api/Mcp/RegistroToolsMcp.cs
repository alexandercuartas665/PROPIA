using System.Text.Json;

namespace Propia.Api.Mcp;

/// <summary>
/// Las tools MCP de la copropiedad, en un solo lugar: el servidor /mcp vive en la API y en el Web, y una tool que falte en
/// cualquiera de los dos no existe para los agentes aunque compile. Una clase nueva de tools se agrega AQUI.
/// </summary>
public static class RegistroToolsMcp
{
    public static IMcpServerBuilder ConToolsDeCopropiedad(this IMcpServerBuilder mcp, JsonSerializerOptions json) => mcp
        .WithTools<MiCopropiedadConsultaTools>(json)
        .WithTools<MiCopropiedadCreacionTools>(json)
        .WithTools<MiCopropiedadEdicionTools>(json)
        .WithTools<ServiciosConsultaTools>(json)
        .WithTools<ServiciosCreacionTools>(json)
        .WithTools<VerificarResidenciaTools>(json)
        .WithTools<PqrsdAgenteTools>(json)
        .WithTools<PqrsdEquipoTools>(json)
        .WithTools<TareasEquipoTools>(json)
        .WithTools<MantenimientoSegurosEquipoTools>(json)
        .WithTools<PatyArchivoTools>(json)
        .WithTools<PatyArchivoCreacionTools>(json)
        .WithTools<ComunicadosEquipoTools>(json)
        .WithTools<TareasAgenteTools>(json)
        .WithTools<AsistenteConsultaTools>(json)
        .WithTools<AsistenteCarteraTools>(json)
        .WithTools<AsistenteIndicadoresTools>(json);
}
