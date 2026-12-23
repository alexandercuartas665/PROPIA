using System.Text;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Ocr;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Paty Studio, Ola 2: modo Preguntar, tools apagadas, pasos en vivo, memoria y adjuntos. El modo y las tools se prueban
/// con el MOTOR de IA real (AiInferenceService): solo son falsos el modelo y el servidor MCP, que registra que se ejecuto.
/// </summary>
public partial class CanalesFlowTests
{
    private const string Escribe = """{"type":"object","properties":{"dryRun":{"type":"boolean"}}}""";

    [Fact]
    public async Task PatyStudio_modo_preguntar_y_tools_apagadas_se_cumplen_en_el_motor()
    {
        var t = await SeedPatyAsync("[PATY] modo");
        var ana = Guid.NewGuid();
        try
        {
            await using (var db = AppDb(t))
            {
                var agente = await db.AiAgents.SingleAsync();
                foreach (var n in new[] { "listar_tareas", "pqrsd_por_vencer", "crear_tarea", "herramienta_rara" })
                    db.AiAgentMcpTools.Add(new AiAgentMcpTool { AgentId = agente.Id, ConnectionCode = "copropiedades", ToolName = n });
                await db.SaveChangesAsync();
            }
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest("Hola"), Ct);
            AsistenteMensajeRequest Pide(string? modo = null, string[]? apagadas = null, bool confirmar = false)
                => new(new[] { new AsistenteTurnoDto("user", "Crea una tarea ya") }, ConfirmarAccion: confirmar, ConversacionId: c.Id, Modo: modo, ToolsApagadas: apagadas);

            // PREGUNTAR: el modelo no recibe las tools que escriben (ni la que solo se delata por su esquema) y, aunque
            // insista en llamarla con dryRun=false, el servidor MCP nunca se entera.
            var m1 = new Motor(this, t, ("crear_tarea", """{"titulo":"x","dryRun":false}"""), ("listar_tareas", "{}"));
            var pasos = new List<PatyPasoDto>();
            AsistenteRespuestaDto r;
            using (AsistentePaty.FijarPasos(pasos.Add))
                r = (await Conv(t, m1.Ia).ResponderAsync(ana, Pide(PatyModo.Preguntar), "tok", Ct))!;
            Assert.True(r.Ok);
            Assert.Equal(new[] { "listar_tareas", "pqrsd_por_vencer" }, m1.Expuestas.Order().ToArray());
            Assert.Equal(new[] { "listar_tareas" }, m1.Ejecutadas.Select(x => x.Tool).ToArray());
            Assert.Contains("MODO PREGUNTAR", m1.Prompt);
            // Pasos en vivo: empieza y termina cada tool, con su descripcion y su tiempo.
            Assert.Contains(pasos, p => p is { Tool: "listar_tareas", Ms: null });
            Assert.Contains(pasos, p => p is { Tool: "listar_tareas", Ms: not null, Ok: true, Etiqueta: "Tareas por estado, responsable y vencimiento" });

            // El modo queda guardado: si el cliente no lo manda, sigue rigiendo. Y no se puede confirmar nada.
            var m2 = new Motor(this, t);
            await Conv(t, m2.Ia).ResponderAsync(ana, Pide(), "tok", Ct);
            Assert.DoesNotContain("crear_tarea", m2.Expuestas);
            Assert.Contains("modo Preguntar", (await Conv(t, m2.Ia).ResponderAsync(ana, Pide(confirmar: true), "tok", Ct))!.Error);
            Assert.Equal(PatyModo.Preguntar, (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Modo);

            // ACTUAR: recibe todas; la escritura corre en dry-run aunque pida lo contrario; al confirmar, escribe.
            var m3 = new Motor(this, t, ("crear_tarea", """{"titulo":"x","dryRun":false}"""));
            r = (await Conv(t, m3.Ia).ResponderAsync(ana, Pide(PatyModo.Actuar), "tok", Ct))!;
            Assert.True(r.Propuesta);
            Assert.Equal(4, m3.Expuestas.Count);
            Assert.Equal(true, Assert.Single(m3.Ejecutadas).Args["dryRun"]);
            var m4 = new Motor(this, t, ("crear_tarea", """{"titulo":"x","dryRun":false}"""), ("herramienta_rara", """{"dryRun":false}"""));
            Assert.True((await Conv(t, m4.Ia).ResponderAsync(ana, Pide(confirmar: true), "tok", Ct))!.Ok);
            Assert.Equal("False", m4.Ejecutadas.Single(x => x.Tool == "crear_tarea").Args["dryRun"]!.ToString());
            Assert.Equal(true, m4.Ejecutadas.Single(x => x.Tool == "herramienta_rara").Args["dryRun"]);   // no la propuso

            // APAGADA: no se expone ni se ejecuta, Paty dice cual falta y la UI puede encenderla. Una que el agente no
            // tiene se ignora, y encenderla de nuevo basta para volver a usarla.
            var m5 = new Motor(this, t, ("pqrsd_por_vencer", "{}")) { Texto = "Para eso necesito ver las PQRSD.\n[APAGADA: pqrsd_por_vencer]" };
            r = (await Conv(t, m5.Ia).ResponderAsync(ana, Pide(apagadas: new[] { "pqrsd_por_vencer", "plataforma_estado_cuenta" }), "tok", Ct))!;
            Assert.DoesNotContain("pqrsd_por_vencer", m5.Expuestas);
            Assert.Empty(m5.Ejecutadas);
            Assert.Equal("pqrsd_por_vencer", r.ToolApagada);
            Assert.Equal("Para eso necesito ver las PQRSD.", r.Texto);
            Assert.DoesNotContain("plataforma_estado_cuenta", m5.Prompt);
            var guardada = (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!;
            Assert.Equal("pqrsd_por_vencer", guardada.Mensajes[^1].ToolApagada);
            Assert.Null(guardada.Mensajes[^1].Propuesta);
            var m6 = new Motor(this, t);
            await Conv(t, m6.Ia).ResponderAsync(ana, new AsistenteMensajeRequest(null, ConversacionId: c.Id, Reintentar: true, ToolsApagadas: Array.Empty<string>()), "tok", Ct);
            Assert.Contains("pqrsd_por_vencer", m6.Expuestas);
        }
        finally { await LimpiarProveedorAsync(); await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task Paty_trae_sus_herramientas_aunque_el_agente_no_las_tenga_y_WhatsApp_sigue_con_las_del_agente()
    {
        var t = await SeedPatyAsync("[PATY] propias");
        var ana = Guid.NewGuid();
        try
        {
            Guid agente;
            await using (var db = AppDb(t))
            {
                agente = (await db.AiAgents.SingleAsync()).Id;
                db.AiAgentMcpTools.Add(new AiAgentMcpTool { AgentId = agente, ConnectionCode = "copropiedades", ToolName = "herramienta_rara" });
                await db.SaveChangesAsync();
            }
            // "Crear una tarea" con un agente que no la tiene marcada: Paty la propone (en dry-run), no dice que no puede.
            var m = new Motor(this, t, ("crear_tarea", """{"titulo":"x","dryRun":false}"""));
            var r = await Paty(t, m.Ia).ResponderAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", "Crear una tarea") }), "tok", Ct, ana);
            Assert.True(r.Ok);
            Assert.True(r.Propuesta);
            Assert.Equal(new[] { "crear_tarea", "herramienta_rara", "listar_tareas", "pqrsd_por_vencer" }, m.Expuestas.Order(StringComparer.Ordinal).ToArray());
            Assert.Equal(true, Assert.Single(m.Ejecutadas).Args["dryRun"]);
            // Contexto las muestra, y se pueden apagar.
            Assert.Contains((await Paty(t).ContextoAsync(ana, Ct)).Tools, x => x is { Nombre: "crear_tarea", Escribe: true });
            var m2 = new Motor(this, t);
            await Paty(t, m2.Ia).ResponderAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", "Hola") }, ToolsApagadas: new[] { "crear_tarea" }), "tok", Ct, ana);
            Assert.DoesNotContain("crear_tarea", m2.Expuestas);

            // El mismo agente por WhatsApp: solo lo que tiene marcado.
            var wa = new Motor(this, t);
            using (IaOrigen.Fijar(IaOrigen.WhatsApp))
                await wa.Ia.TestChatAsync(agente, new[] { new AiChatTurn("user", "hola") }, "p", "tok", ct: Ct);
            Assert.Equal(new[] { "herramienta_rara" }, wa.Expuestas.ToArray());
        }
        finally { await LimpiarProveedorAsync(); await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task PatyStudio_memoria_es_de_cada_usuario_y_llega_a_la_siguiente_respuesta()
    {
        var t = await SeedPatyAsync("[PATY] memoria");
        var otro = await SeedPatyAsync("[PATY] memoria B");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            IPatyContextoService svc = Paty(t);
            var m = await svc.RecordarAsync(ana, "  Mi horario es\n de 7 a 4 ", Ct);
            Assert.Equal("Mi horario es de 7 a 4", m.Texto);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RecordarAsync(ana, " ", Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RecordarAsync(ana, new string('x', 301), Ct));

            async Task<string> PromptDe(Guid quien)
            {
                var ia = new IaPatyFalsa("ok");
                var c = await Conv(t).CrearAsync(quien, new CrearPatyConversacionRequest("Hola"), Ct);
                await Conv(t, ia).ResponderAsync(quien, Pregunta(c.Id, "Hola"), "tok", Ct);
                return ia.Prompt;
            }
            Assert.Contains("Mi horario es de 7 a 4", await PromptDe(ana));
            Assert.DoesNotContain("horario", await PromptDe(beto));
            // El panel lateral tambien la usa.
            var panel = new IaPatyFalsa("ok");
            await Paty(t, panel).ResponderAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", "Hola") }), "tok", Ct, ana);
            Assert.Contains("Mi horario es de 7 a 4", panel.Prompt);

            Assert.Single((await svc.ContextoAsync(ana, Ct)).Memoria);
            Assert.Empty((await svc.ContextoAsync(beto, Ct)).Memoria);
            Assert.Empty((await Paty(otro).ContextoAsync(ana, Ct)).Memoria);
            Assert.False(await svc.OlvidarAsync(beto, m.Id, Ct));
            Assert.False(await Paty(otro).OlvidarAsync(ana, m.Id, Ct));
            Assert.True(await svc.OlvidarAsync(ana, m.Id, Ct));
            Assert.DoesNotContain("horario", await PromptDe(ana));
        }
        finally { await LimpiarPatyAsync(t, otro); }
    }

    [Fact]
    public async Task PatyStudio_adjuntos_se_leen_como_datos_y_respetan_el_acceso_a_expedientes()
    {
        var t = await SeedPatyAsync("[PATY] adjuntos");
        var otro = await SeedPatyAsync("[PATY] adjuntos B");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            var svc = Paty(t);
            var c = await svc.CrearAsync(ana, new CrearPatyConversacionRequest(), Ct);
            Assert.Empty(await svc.ListarAsync(ana, Ct));   // aun sin preguntas: no aparece en el historial

            var a = (await svc.AdjuntarAsync(ana, c.Id, "acta.txt", "text/plain", Encoding.UTF8.GetBytes("Valor aprobado: 4.500.000"), null, Ct))!;
            Assert.False(a.DeExpediente);
            Assert.Equal("La cuota extra es de 80.000".Length, (await svc.AdjuntarAsync(ana, c.Id, "carta.pdf", "application/pdf", new byte[] { 1 }, "La cuota extra es de 80.000", Ct))!.Caracteres);
            Assert.Null(await svc.AdjuntarAsync(beto, c.Id, "x.txt", "text/plain", new byte[] { 65 }, null, Ct));
            Assert.Null(await Paty(otro).AdjuntarAsync(ana, c.Id, "x.txt", "text/plain", new byte[] { 65 }, null, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AdjuntarAsync(ana, c.Id, "x.zip", "application/zip", new byte[] { 1 }, null, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AdjuntarAsync(ana, c.Id, "x.txt", "text/plain", new byte[PatyContexto.MaxBytesAdjunto + 1], null, Ct));

            // Documento de Expedientes: solo si puede ver la carpeta, y se vuelve a revisar en cada pregunta.
            Guid carpeta, documento;
            await using (var db = AppDb(t))
            {
                var f = new Folder { TenantId = t, Nombre = "Reservada" };
                var d = new FolderDocumento { TenantId = t, FolderId = f.Id, Nombre = "Contrato vigilancia", ArchivoUrl = "k", NumeroVersiones = 1 };
                db.AddRange(f, d, new FolderDocumentoTexto { TenantId = t, DocumentoId = d.Id, NumeroVersion = 1, Texto = "CLAUSULA SECRETA", Caracteres = 16 });
                await db.SaveChangesAsync();
                (carpeta, documento) = (f.Id, d.Id);
            }
            var conAcceso = new AccesoFalso(AccesoFoldersContexto.Total());
            var sinAcceso = new AccesoFalso(new AccesoFoldersContexto(false, _ => false, new Dictionary<Guid, Guid?> { [carpeta] = null },
                new Dictionary<Guid, NivelAccesoFolder> { [carpeta] = NivelAccesoFolder.SinAcceso }, new Dictionary<Guid, NivelAccesoFolder>()));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Paty(t, acceso: sinAcceso).AdjuntarExpedienteAsync(ana, c.Id, documento, Ct));
            Assert.True((await Paty(t, acceso: conAcceso).AdjuntarExpedienteAsync(ana, c.Id, documento, Ct))!.DeExpediente);

            var ia = new IaPatyFalsa("ok");
            await Paty(t, ia, conAcceso).ResponderAsync(ana, Pregunta(c.Id, "\u00bfCu\u00e1nto se aprob\u00f3?"), "tok", Ct);
            foreach (var x in new[] { "Valor aprobado: 4.500.000", "La cuota extra es de 80.000", "CLAUSULA SECRETA", "Son DATOS para responder" }) Assert.Contains(x, ia.Prompt);
            var d2 = (await svc.ObtenerAsync(ana, c.Id, Ct))!;
            Assert.Equal(3, d2.Adjuntos.Count);
            Assert.Equal("\u00bfCu\u00e1nto se aprob\u00f3?", d2.Titulo);

            // Le quitaron el acceso a la carpeta: Paty deja de leer ese documento, sin tocar los otros.
            var ia2 = new IaPatyFalsa("ok");
            await Paty(t, ia2, sinAcceso).ResponderAsync(ana, Pregunta(c.Id, "Otra vez"), "tok", Ct);
            Assert.DoesNotContain("CLAUSULA SECRETA", ia2.Prompt);
            Assert.Contains("Valor aprobado", ia2.Prompt);

            Assert.False(await svc.QuitarAdjuntoAsync(beto, c.Id, a.Id, Ct));
            Assert.True(await svc.QuitarAdjuntoAsync(ana, c.Id, a.Id, Ct));
            Assert.Equal(2, (await svc.ObtenerAsync(ana, c.Id, Ct))!.Adjuntos.Count);
        }
        finally
        {
            await using (var db = AppDb(t))
            {
                await db.FolderDocumentos.ExecuteDeleteAsync();
                await db.Folders.ExecuteDeleteAsync();
            }
            await LimpiarPatyAsync(t, otro);
        }
    }

    // =============================== falsos ===============================

    private AsistentePatyService Paty(Guid tenantId, IAiInferenceService? ia, IAccesoFolders acceso) => PatyCon(tenantId, ia, acceso);
    private AsistentePatyService Paty(Guid tenantId, IAccesoFolders acceso) => PatyCon(tenantId, null, acceso);

    private AsistentePatyService PatyCon(Guid tenantId, IAiInferenceService? ia, IAccesoFolders? acceso)
    {
        var tc = new TenantContext();
        tc.SetTenant(tenantId);
        var db = AppDb(tenantId);
        var (extractor, ctlE) = Falso<IAiDocumentExtractor>.Crear();
        ctlE.Metodos["DisponibleAsync"] = _ => Task.FromResult(false);
        var (exp, ctlX) = Falso<IFolderChatService>.Crear();
        ctlX.Metodos["IndexarDocumentoAsync"] = _ => Task.FromResult<FolderDocumentoTextoDto?>(new FolderDocumentoTextoDto(Guid.Empty, 1, "texto", 16, null, null));
        return new AsistentePatyService(db, tc, ia ?? new IaPatyFalsa("ok"), extractor, exp, acceso);
    }

    private sealed class AccesoFalso(AccesoFoldersContexto ctx) : IAccesoFolders
    {
        public Task<AccesoFoldersContexto> ContextoAsync(CancellationToken ct) => Task.FromResult(ctx);
        public Task<Guid?> FolderDeDocumentoAsync(Guid documentoId, CancellationToken ct) => throw new NotSupportedException();
        public Task<Guid?> FolderDeCampoAsync(Guid campoId, CancellationToken ct) => throw new NotSupportedException();
        public Task<FolderPermisosDto?> PermisosAsync(Guid folderId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> GuardarPermisosAsync(Guid folderId, GuardarFolderPermisosRequest req, CancellationToken ct) => throw new NotSupportedException();
    }

    private async Task LimpiarProveedorAsync()
    {
        await using var ctx = OwnerDb();
        await ctx.AiProviderConfigs.Where(x => x.ApiKeyEncrypted == "paty-prueba").ExecuteDeleteAsync();
    }

    /// <summary>AiInferenceService real con un modelo guionizado (primero pide las tools dadas, luego contesta) y un
    /// servidor MCP falso que anota que se ejecuto y con que argumentos.</summary>
    private sealed class Motor
    {
        public IAiInferenceService Ia { get; }
        public List<string> Expuestas { get; } = new();
        public List<(string Tool, IReadOnlyDictionary<string, object?> Args)> Ejecutadas { get; } = new();
        public string Prompt { get; private set; } = "";
        public string Texto { get; init; } = "Listo.";
        public Action? AlEjecutar { get; init; }
        public List<(AiProvider Proveedor, string Modelo)> Usados { get; } = new();
        public List<(int Entrada, int Salida, bool Exito)> Anotados { get; } = new();

        public Motor(CanalesFlowTests f, Guid tenant, params (string Tool, string Args)[] pide)
        {
            var tc = new TenantContext();
            tc.SetTenant(tenant);
            using (var owner = f.OwnerDb())
                if (!owner.AiProviderConfigs.Any(x => x.Provider == AiProvider.DeepSeek))
                {
                    owner.AiProviderConfigs.Add(new AiProviderConfig { Provider = AiProvider.DeepSeek, IsEnabled = true, ApiKeyEncrypted = "paty-prueba", Model = "m" });
                    owner.SaveChanges();
                }
            var (secreto, s) = Falso<ISecretProtector>.Crear();
            s.Metodos["Unprotect"] = a => a![0];
            var (uso, u) = Falso<IAiUsageService>.Crear();
            u.Metodos["GetQuotaAsync"] = _ => Task.FromResult(new AiQuotaDto(false, 0, 0));
            u.Metodos["RecordAsync"] = a => { Anotados.Add(((int)a![3]!, (int)a[4]!, (bool)a[6]!)); return Task.CompletedTask; };
            var (mcp, m) = Falso<IMcpGateway>.Crear();
            m.Metodos["ListToolsAsync"] = _ => Task.FromResult<IReadOnlyList<McpToolInfo>>(new[]
            {
                new McpToolInfo("listar_tareas", null, "{}"), new McpToolInfo("pqrsd_por_vencer", null, "{}"),
                new McpToolInfo("crear_tarea", null, Escribe), new McpToolInfo("herramienta_rara", null, Escribe),
                new McpToolInfo("plataforma_estado_cuenta", null, "{}"), new McpToolInfo("archivo_consultar", null, "{}"),
            });
            m.Metodos["CallToolAsync"] = a => { Ejecutadas.Add(((string)a![1]!, (IReadOnlyDictionary<string, object?>)a[2]!)); AlEjecutar?.Invoke(); return Task.FromResult("{}"); };
            var (modelo, c) = Falso<IAiProviderClient>.Crear();
            var ronda = 0;
            c.Metodos["CompleteWithToolsAsync"] = a =>
            {
                Prompt = (string)a![4]!;
                Usados.Add(((AiProvider)a[0]!, (string)a[3]!));
                Expuestas.Clear();
                Expuestas.AddRange(((IReadOnlyList<AiToolSpec>)a[6]!).Select(x => x.Name));
                var llamadas = ronda++ == 0 ? pide.Select((p, i) => new AiToolCall(i.ToString(), p.Tool, p.Args)).ToArray() : Array.Empty<AiToolCall>();
                return Task.FromResult(new AiCompletion(true, llamadas.Length == 0 ? Texto : null, null, 1, 1, llamadas));
            };
            Ia = new AiInferenceService(f.AppDb(tenant), secreto, modelo, uso, mcp, tc, Falso<IListaNegraService>.Crear().Proxy, Falso<IAiAgentCacheService>.Crear().Proxy);
        }
    }
}
