using Propia.Application.InfraestructuraIa;

namespace Propia.Web.Services;

/// <summary>
/// Estado del asistente Paty en el circuito del usuario (scoped): configuracion (nombre + agente), la
/// conversacion del panel lateral (vive en memoria hasta que pasa a pantalla completa, ver ConversacionId), si el panel esta abierto y el contexto que
/// fija la pagina actual (modulo + registro en foco). La isla PatyAsistente (MainLayout) hace las llamadas al
/// API; las paginas (PatyCard, Tareas) solo piden cosas por aqui y escuchan Cambio.
/// </summary>
public sealed class PatyEstado
{
    public sealed record Mensaje(
        bool Yo,
        string Texto,
        IReadOnlyList<string> Herramientas,
        bool Propuesta,
        IReadOnlyList<AsistenteEnlaceDto> Enlaces,
        IReadOnlyList<string> Sugerencias,
        bool Error = false)
    {
        /// <summary>Propuesta ya respondida (Crear o Cancelar): pierde sus botones.</summary>
        public bool Resuelta { get; set; }
        /// <summary>Respuesta a "redacta una actualizacion" en una tarea en foco: ofrece "Usar en el chat".</summary>
        public bool Borrador { get; set; }
        /// <summary>Documento, widget o integracion que creo la respuesta: se abre en /paty.</summary>
        public (string Icono, string Titulo)? Artefacto { get; init; }
    }

    /// <summary>Tarjeta "Hola, soy Paty" del Inicio y de Mi Copropiedad. OCULTA por ahora (Alex, 2026-12-23) mientras define que
    /// hace Paty dentro del tablero de indicadores. Para volver a mostrarla: true. Con la tarjeta oculta tampoco se ofrece fijar
    /// widgets en el Inicio, porque ahi es donde se ven. El boton flotante y /paty no dependen de esto.</summary>
    public static bool TarjetaVisible => false;

    public AsistenteConfigDto? Config { get; private set; }
    public List<Mensaje> Mensajes { get; } = new();
    /// <summary>Conversacion guardada que muestra el panel. Null = nueva: se crea con la primera pregunta o el primer archivo.</summary>
    public Guid? ConversacionId { get; set; }
    /// <summary>Modulo (PatyModulos.Clave) cuya conversacion esta en el panel: cada modulo tiene la suya. Null = sin cargar.</summary>
    public string? ModuloCargado { get; private set; }
    /// <summary>Archivos de la conversacion.</summary>
    public List<PatyAdjuntoDto> Adjuntos { get; } = new();
    public bool Abierto { get; private set; }
    public bool Ocupado { get; set; }
    /// <summary>La copropiedad tiene un agente activo para Paty (si no, no se muestra nada).</summary>
    public bool Disponible => Config?.Agente is not null;
    public string Nombre => Config?.Nombre ?? AsistentePaty.NombrePorDefecto;

    // Contexto de la pagina actual.
    public string? Modulo { get; private set; }
    public string? RegistroTipo { get; private set; }
    public Guid? RegistroId { get; private set; }
    public Guid? TableroId { get; private set; }
    /// <summary>Texto "En foco" (ej. "T-2026-0012 - Revisar bomba"). Null = sin registro en foco.</summary>
    public string? Foco { get; private set; }
    /// <summary>La pagina con un registro en foco puede recibir un borrador ("Usar en el chat"). Null = no aplica.</summary>
    public Func<string, Task>? UsarEnChat { get; private set; }

    /// <summary>Algo cambio (configuracion, mensajes, panel o contexto): los componentes se repintan.</summary>
    public event Action? Cambio;
    /// <summary>El usuario confirmo una propuesta en el panel y estas tools escribieron: la pagina abierta recarga lo suyo.</summary>
    public event Action<IReadOnlyList<string>>? DatosCambiaron;
    /// <summary>Una pagina (PatyCard) pidio preguntar: la isla abre el panel y envia el texto.</summary>
    public event Func<string, Task>? PreguntaPedida;
    /// <summary>Una pagina pidio abrir el menu "Cambiar agente".</summary>
    public event Action? MenuAgentePedido;

    public void FijarConfig(AsistenteConfigDto? cfg) { Config = cfg; Avisar(); }

    public void Abrir() { Abierto = true; Avisar(); }
    public void Cerrar() { Abierto = false; Avisar(); }

    public void NuevaConversacion() { Mensajes.Clear(); Adjuntos.Clear(); ConversacionId = null; Avisar(); }

    /// <summary>El panel pasa a otro modulo: queda vacio hasta cargar la ultima conversacion de ese modulo. Una respuesta en
    /// curso del anterior sigue en el servidor y aparece en su historial.</summary>
    public void CambiarModulo(string modulo) { ModuloCargado = modulo; Ocupado = false; NuevaConversacion(); }

    public void FijarContexto(string? modulo, string? registroTipo = null, Guid? registroId = null, Guid? tableroId = null,
        string? foco = null, Func<string, Task>? usarEnChat = null)
    {
        if (Modulo == modulo && RegistroTipo == registroTipo && RegistroId == registroId && TableroId == tableroId && Foco == foco
            && UsarEnChat == usarEnChat) return;
        Modulo = modulo; RegistroTipo = registroTipo; RegistroId = registroId; TableroId = tableroId; Foco = foco; UsarEnChat = usarEnChat;
        Avisar();
    }

    /// <summary>Quita el registro en foco (ej. se cerro el modal de la tarea) sin tocar el modulo.</summary>
    public void QuitarFoco() => FijarContexto(Modulo, null, null, TableroId, null, null);

    public async Task PreguntarAsync(string texto)
    {
        if (PreguntaPedida is { } h) await h(texto);
    }

    public void AvisarDatos(IReadOnlyList<string> tools) => DatosCambiaron?.Invoke(tools);

    public void PedirMenuAgente() => MenuAgentePedido?.Invoke();

    public void Avisar() => Cambio?.Invoke();
}
