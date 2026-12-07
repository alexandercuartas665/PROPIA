using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.MiCopropiedad;   // contrato de config de columnas reusado (Unidad*CampoConfig*)
using Propia.Application.Tareas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.MiCopropiedad;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Tareas;

// Particion de TareasService por area (clase parcial: comparte _db/_tenantContext/_http/_noti
// y GetUsuarioActualId del archivo principal). Mismo comportamiento.
public partial class TareasService
{
    // Tableros de trabajo (creacion, miembros, configuracion).
    // ===================== Tableros de trabajo =====================

    private static string? ColorEstadoBase(string nombre) => nombre switch
    {
        EstadoTareaBase.Pendiente => "#94a3b8",
        EstadoTareaBase.EnProgreso => "#3b82f6",
        EstadoTareaBase.EnRevision => "#f59e0b",
        EstadoTareaBase.Bloqueada => "#ef4444",
        EstadoTareaBase.Completada => "#22c55e",
        EstadoTareaBase.Cancelada => "#6b7280",
        _ => "#94a3b8"
    };

    private static string Iniciales(string? nombre)
    {
        var parts = (nombre ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts.Length == 1) return parts[0].Substring(0, Math.Min(2, parts[0].Length)).ToUpperInvariant();
        return ("" + parts[0][0] + parts[1][0]).ToUpperInvariant();
    }

    private async Task SembrarEstadosTableroAsync(Guid tableroId, CancellationToken ct)
    {
        foreach (var (nombre, orden, esTerminal) in EstadoTareaBase.Base)
            _db.TareasEstados.Add(new TareaEstado
            {
                TableroId = tableroId,
                Nombre = nombre,
                Orden = orden,
                EsTerminal = esTerminal,
                EsBase = true,
                Activo = true,
                Color = ColorEstadoBase(nombre)
            });
        await _db.SaveChangesAsync(ct);
    }

    // Fase 2: siembra las 4 prioridades de fabrica en un tablero nuevo (espeja SembrarEstadosTableroAsync).
    private async Task SembrarPrioridadesTableroAsync(Guid tableroId, CancellationToken ct)
    {
        foreach (var (enumV, nombre, orden, color) in PrioridadTareaBase.Base)
            _db.TareasPrioridades.Add(new TareaPrioridad
            {
                TableroId = tableroId,
                Nombre = nombre,
                Orden = orden,
                Color = color,
                EsBase = true,
                BaseValor = (int)enumV,
                Activo = true
            });
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Crea el tablero "General" si no existe y migra estados/tareas legacy (TableroId null) a el.</summary>
    private async Task<Guid> AsegurarTableroDefaultAsync(CancellationToken ct)
    {
        var existing = await _db.Tableros.OrderBy(t => t.Orden).Select(t => t.Id).FirstOrDefaultAsync(ct);
        if (existing != Guid.Empty) return existing;

        var t = new Tablero { Nombre = "General", Descripcion = "Tablero principal de tareas.", Color = "#6D4FE3", Orden = 0, Activo = true, EsGeneral = true };
        _db.Tableros.Add(t);
        await _db.SaveChangesAsync(ct);

        // Migrar estados y tareas legacy (sin tablero) al tablero por defecto.
        await _db.TareasEstados.Where(e => e.TableroId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.TableroId, t.Id), ct);
        // Fase 2: las prioridades base recien sembradas (sin tablero) tambien se enganchan al General.
        await _db.TareasPrioridades.Where(p => p.TableroId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.TableroId, t.Id), ct);
        await _db.Tareas.Where(x => x.TableroId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.TableroId, t.Id), ct);
        // Fase 3: en una instalacion nueva no hay prioridades legacy que enganchar; sembrar las 4 de fabrica
        // AQUI garantiza que CrearTareaAsync (que resuelve la prioridad por la opcion del tablero) siempre
        // encuentre la base, sin depender de que antes se haya abierto el board.
        if (!await _db.TareasPrioridades.AnyAsync(p => p.TableroId == t.Id, ct))
            await SembrarPrioridadesTableroAsync(t.Id, ct);
        await SembrarCampoContratistaAsync(t.Id, ct);   // 2a
        return t.Id;
    }

    /// <summary>
    /// 2a: campo "Contratista" (tipo Directorio) del tablero, al final de sus campos. Idempotente: no lo crea si ya
    /// hay un campo con esa etiqueta (activo o archivado). Los tableros que ya existian lo recibieron por migracion.
    /// </summary>
    private async Task SembrarCampoContratistaAsync(Guid tableroId, CancellationToken ct)
    {
        if (await _db.TableroCampos.AnyAsync(c => c.TableroId == tableroId && c.Label == CampoContratista.Label, ct)) return;
        var orden = (await _db.TableroCampos.Where(c => c.TableroId == tableroId).Select(c => (int?)c.Orden).MaxAsync(ct) ?? 0) + 1;
        _db.TableroCampos.Add(new TableroCampo
        {
            TableroId = tableroId,
            Label = CampoContratista.Label,
            Orden = orden,
            Tipo = TipoCampoTablero.Directorio,
            Columna = 1,
            Descripcion = CampoContratista.Descripcion,
        });
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Id del tablero GENERAL (singleton por copropiedad). Get-or-create + migracion perezosa: si aun
    /// no hay ninguno marcado EsGeneral, marca el tablero por defecto existente (o lo crea). Es el
    /// tablero que abre el modulo "Tareas" y donde caen las tareas de otros modulos (con su Origen).
    /// </summary>
    public async Task<Guid> AsegurarTableroGeneralAsync(CancellationToken ct)
    {
        var general = await _db.Tableros.Where(t => t.EsGeneral).OrderBy(t => t.Orden).Select(t => t.Id).FirstOrDefaultAsync(ct);
        if (general != Guid.Empty) return general;
        // Migracion: el tablero por defecto existente pasa a ser el general (marca EsGeneral).
        var defId = await AsegurarTableroDefaultAsync(ct);
        await _db.Tableros.Where(t => t.Id == defId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.EsGeneral, true), ct);
        return defId;
    }

    private async Task<TableroDto> MapTableroAsync(Tablero t, CancellationToken ct)
    {
        var nCards = await _db.Tareas.AsNoTracking().CountAsync(x => x.TableroId == t.Id && x.PadreId == null && !x.Eliminada, ct);
        var usuariosIds = await _db.TableroUsuarios.AsNoTracking().Where(u => u.TableroId == t.Id).Select(u => u.PersonaId).ToListAsync(ct);
        var personas = await _db.Personas.AsNoTracking().Where(p => usuariosIds.Contains(p.Id))
            .Select(p => new { p.Id, Nombre = p.Nombres + " " + p.Apellidos }).ToListAsync(ct);
        var usuarios = personas.Select(p => new TableroUsuarioDto(p.Id, p.Nombre.Trim(), Iniciales(p.Nombre))).ToList();
        // Solo campos ACTIVOS: los archivados quedan fuera del modal, columnas y filtros (datos conservados).
        var campos = await _db.TableroCampos.AsNoTracking().Where(c => c.TableroId == t.Id && c.Activo)
            .OrderBy(c => c.Orden)
            .Select(c => new TableroCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.MostrarEnFiltro, c.Columna, c.Descripcion, c.Requerido, c.ValorPorDefecto, c.PermiteVarios, c.CamposSuma, c.Activo))
            .ToListAsync(ct);
        return new TableroDto(t.Id, t.Nombre, t.Descripcion, t.Color, t.Orden, nCards, usuarios, campos, t.EsGeneral);
    }

    private static int ClampColumna(int c) => c < 1 ? 1 : (c > 2 ? 2 : c);

    // ---- Formula: fuentes de SISTEMA de la tarea + validacion + computo (motor compartido CampoFormulaConfig) ----
    // OJO: las claves son las del catalogo de la UI (ColumnasSistemaCatalogo en TableroTareas.razor), NO las
    // de TareaCamposSistema: 'due' = fecha de vencimiento, 'valor' = Moneda. 'prog' es Texto en ese catalogo
    // (porcentaje calculado para mostrar), asi que no es fuente de formula.
    private static readonly IReadOnlyDictionary<string, TipoCampoTablero> FuentesSistemaTarea =
        new Dictionary<string, TipoCampoTablero>(StringComparer.Ordinal)
        { ["due"] = TipoCampoTablero.Fecha, ["valor"] = TipoCampoTablero.Moneda };

    // Las fuentes cd: son los OTROS campos del MISMO tablero Numero/Moneda/Fecha; mas los de sistema.
    private async Task<string?> PrepararOpcionesTareaAsync(Guid tableroId, TipoCampoTablero tipo, string? opciones, Guid? excluirId, CancellationToken ct)
    {
        if (tipo != TipoCampoTablero.Formula) return string.IsNullOrWhiteSpace(opciones) ? null : opciones.Trim();
        var cfg = CampoFormulaConfig.Parse(opciones)
            ?? throw new InvalidOperationException("La formula necesita una operacion y al menos un campo fuente.");
        var defs = (await _db.TableroCampos.AsNoTracking().Where(c => c.TableroId == tableroId && c.Activo && (excluirId == null || c.Id != excluirId))
            .Select(c => new { c.Id, c.Tipo }).ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Tipo);
        var err = CampoFormulaConfig.Validar(cfg, clave =>
        {
            if (clave.StartsWith("cd:", StringComparison.Ordinal))
                return Guid.TryParse(clave[3..], out var g) && defs.TryGetValue(g, out var t) ? t : (TipoCampoTablero?)null;
            return FuentesSistemaTarea.TryGetValue(clave, out var ts) ? ts : (TipoCampoTablero?)null;
        });
        if (err is not null) throw new InvalidOperationException(err);
        return cfg.Serializar();
    }

    private static string? ComputarFormulaTarea(string? opciones, IReadOnlyDictionary<Guid, string?> cd, int progreso, DateOnly? vence, decimal? valor)
        => CampoFormulaConfig.ComputarTexto(opciones, clave =>
        {
            if (clave.StartsWith("cd:", StringComparison.Ordinal))
                return Guid.TryParse(clave[3..], out var g) && cd.TryGetValue(g, out var v) ? CampoFormulaConfig.ParseFuente(v) : (decimal?)null;
            return clave switch { "due" => vence?.DayNumber, "valor" => valor, _ => (decimal?)null };
        });

    // Agrega a los valores (cd:) de UNA tarea los valores CALCULADOS de los campos Formula de su tablero.
    private IReadOnlyList<TareaCampoValorDto> ConFormulasTarea(
        IReadOnlyList<TareaCampoValorDto>? valores, int progreso, DateOnly? vence, decimal? valor,
        IReadOnlyList<(Guid Id, string? Opciones)> formulaDefs)
    {
        var baseList = valores ?? Array.Empty<TareaCampoValorDto>();
        if (formulaDefs.Count == 0) return baseList;
        // GroupBy: tolera filas repetidas del mismo campo (sin indice unico); antes ToDictionary lanzaba y la lista
        // de tareas respondia 500 (2026-11-26).
        var cd = (IReadOnlyDictionary<Guid, string?>)baseList.GroupBy(v => v.CampoId).ToDictionary(g => g.Key, g => g.Last().Valor);
        var res = baseList.ToList();
        foreach (var fd in formulaDefs)
        {
            var txt = ComputarFormulaTarea(fd.Opciones, cd, progreso, vence, valor);
            if (txt is not null) res.Add(new TareaCampoValorDto(fd.Id, txt));
        }
        return res;
    }

    public async Task<TableroCampoDto> AgregarCampoAsync(Guid tableroId, GuardarCampoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Label) || req.Label.Trim().Length < 2)
            throw new InvalidOperationException("Etiqueta minimo 2 caracteres.");
        var lab = req.Label.Trim();
        if (!await _db.Tableros.AnyAsync(t => t.Id == tableroId, ct))
            throw new InvalidOperationException("Tablero no encontrado.");
        if (await _db.TableroCampos.AnyAsync(c => c.TableroId == tableroId && c.Label == lab && c.Activo, ct))
            throw new InvalidOperationException("Ya existe un campo con esa etiqueta.");
        var orden = (await _db.TableroCampos.Where(c => c.TableroId == tableroId).Select(c => (int?)c.Orden).MaxAsync(ct) ?? 0) + 1;
        var c2 = new TableroCampo
        {
            TableroId = tableroId,
            Label = lab,
            Orden = orden,
            Tipo = req.Tipo,
            Opciones = await PrepararOpcionesTareaAsync(tableroId, req.Tipo, req.Opciones, null, ct),
            MostrarEnFiltro = req.MostrarEnFiltro,
            Columna = ClampColumna(req.Columna),
            Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim(),
            Requerido = req.Requerido,
            ValorPorDefecto = string.IsNullOrWhiteSpace(req.ValorPorDefecto) ? null : req.ValorPorDefecto.Trim(),
            PermiteVarios = req.PermiteVarios,
            CamposSuma = string.IsNullOrWhiteSpace(req.CamposSuma) ? null : req.CamposSuma.Trim()
        };
        _db.TableroCampos.Add(c2);
        await _db.SaveChangesAsync(ct);
        return new TableroCampoDto(c2.Id, c2.Label, c2.Orden, c2.Tipo, c2.Opciones, c2.MostrarEnFiltro, c2.Columna, c2.Descripcion, c2.Requerido, c2.ValorPorDefecto, c2.PermiteVarios, c2.CamposSuma, c2.Activo);
    }

    // Adopcion Selector de Campos (hibrido, opcion A): este PUT es el que usa el gestor de campos compartido.
    // MERGE de SOLO la presentacion (Label/Tipo/Opciones/Orden). NO toca los flags avanzados (Requerido,
    // ValorPorDefecto, PermiteVarios, MostrarEnFiltro, Columna, Descripcion, CamposSuma): los edita
    // ActualizarCampoAvanzadoAsync. Antes sobrescribia el registro completo y editar el label desde el
    // componente habria borrado esos flags (regresion).
    public async Task<bool> ActualizarCampoAsync(Guid tableroId, Guid campoId, ActualizarCampoDefRequest req, CancellationToken ct)
    {
        var c = await _db.TableroCampos.FirstOrDefaultAsync(x => x.Id == campoId && x.TableroId == tableroId, ct);
        if (c is null) return false;
        if (string.IsNullOrWhiteSpace(req.Label) || req.Label.Trim().Length < 2)
            throw new InvalidOperationException("Etiqueta minimo 2 caracteres.");
        var lab = req.Label.Trim();
        if (await _db.TableroCampos.AnyAsync(x => x.TableroId == tableroId && x.Label == lab && x.Id != campoId && x.Activo, ct))
            throw new InvalidOperationException("Ya existe un campo con esa etiqueta.");
        c.Label = lab;
        c.Tipo = req.Tipo;
        c.Opciones = await PrepararOpcionesTareaAsync(tableroId, req.Tipo, req.Opciones, campoId, ct);
        c.Orden = req.Orden;
        if (req.Descripcion is not null) c.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // Adopcion Selector de Campos (hibrido): este PUT lo usa el editor retenido del tablero. MERGE de SOLO
    // los flags avanzados; NO toca Label/Tipo/Opciones/Orden (los edita el gestor compartido).
    public async Task<bool> ActualizarCampoAvanzadoAsync(Guid tableroId, Guid campoId, ActualizarCampoAvanzadoRequest req, CancellationToken ct)
    {
        var c = await _db.TableroCampos.FirstOrDefaultAsync(x => x.Id == campoId && x.TableroId == tableroId, ct);
        if (c is null) return false;
        c.MostrarEnFiltro = req.MostrarEnFiltro;
        c.Columna = ClampColumna(req.Columna);
        c.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        c.Requerido = req.Requerido;
        c.ValorPorDefecto = string.IsNullOrWhiteSpace(req.ValorPorDefecto) ? null : req.ValorPorDefecto.Trim();
        c.PermiteVarios = req.PermiteVarios;
        c.CamposSuma = string.IsNullOrWhiteSpace(req.CamposSuma) ? null : req.CamposSuma.Trim();
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Inserta/actualiza los valores de campos personalizados de una tarjeta (solo campos validos del tablero).</summary>
    private async Task ReemplazarCamposValoresAsync(Guid tareaId, IReadOnlyList<TareaCampoValorDto>? valores, CancellationToken ct)
    {
        if (valores is null) return;
        var tableroId = await _db.Tareas.Where(t => t.Id == tareaId).Select(t => t.TableroId).FirstOrDefaultAsync(ct);
        var tipos = await _db.TableroCampos.Where(c => c.TableroId == tableroId).Select(c => new { c.Id, c.Tipo }).ToDictionaryAsync(c => c.Id, c => c.Tipo, ct);
        var existentes = await _db.TareaCampoValores.Where(v => v.TareaId == tareaId).ToListAsync(ct);
        foreach (var v in valores)
        {
            if (!tipos.TryGetValue(v.CampoId, out var tipo)) continue;
            var val = string.IsNullOrWhiteSpace(v.Valor) ? null : v.Valor.Trim();
            var ex = existentes.FirstOrDefault(x => x.TableroCampoId == v.CampoId);
            // Directorio (2026-11-24): el valor es un tercero del directorio de ESTE tenant. Solo se valida si cambia
            // (un texto viejo, de cuando el campo era texto libre, no bloquea guardar el resto de la tarea).
            if (tipo == TipoCampoTablero.Directorio && val is not null && val != ex?.Valor)
                await CamposAvanzados.ValidarValorAsync(_db, tipo, val, ct);
            if (ex is null)
            {
                if (val is not null)
                    _db.TareaCampoValores.Add(new TareaCampoValor { TareaId = tareaId, TableroCampoId = v.CampoId, Valor = val });
            }
            else
            {
                ex.Valor = val;
                ex.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<bool> EliminarCampoAsync(Guid tableroId, Guid campoId, CancellationToken ct)
    {
        var c = await _db.TableroCampos.FirstOrDefaultAsync(x => x.Id == campoId && x.TableroId == tableroId, ct);
        if (c is null) return false;
        await _db.TareaCampoValores.Where(v => v.TableroCampoId == campoId).ExecuteDeleteAsync(ct);
        _db.TableroCampos.Remove(c);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Archiva (activo=false) o restaura (activo=true) un campo. Los valores capturados se
    /// conservan; el campo solo desaparece/aparece del modal, columnas y filtros (distinto de eliminar).</summary>
    public async Task<bool> SetCampoActivoAsync(Guid tableroId, Guid campoId, bool activo, CancellationToken ct)
    {
        var c = await _db.TableroCampos.FirstOrDefaultAsync(x => x.Id == campoId && x.TableroId == tableroId, ct);
        if (c is null) return false;
        if (activo && await _db.TableroCampos.AnyAsync(x => x.TableroId == tableroId && x.Id != campoId && x.Label == c.Label && x.Activo, ct))
            throw new InvalidOperationException($"Ya existe un campo activo llamado '{c.Label}'. Renombra uno antes de restaurar.");
        c.Activo = activo;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Lista los campos ARCHIVADOS (activo=false) de un tablero, para poder restaurarlos.</summary>
    public async Task<IReadOnlyList<TableroCampoDto>> ListarCamposArchivadosAsync(Guid tableroId, CancellationToken ct) =>
        await _db.TableroCampos.AsNoTracking().Where(c => c.TableroId == tableroId && !c.Activo)
            .OrderBy(c => c.Label)
            .Select(c => new TableroCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.MostrarEnFiltro, c.Columna, c.Descripcion, c.Requerido, c.ValorPorDefecto, c.PermiteVarios, c.CamposSuma, c.Activo))
            .ToListAsync(ct);

    /// <summary>Definiciones de campos PROPIOS ACTIVOS de un tablero, en orden canonico. El gestor de campos
    /// compartido (Selector de Campos) hace GET a esta ruta para listarlas; hoy salen embebidas en el board,
    /// aqui se exponen como endpoint estandar. RLS acota por tenant (solo campos del tablero de esta copropiedad).</summary>
    public async Task<IReadOnlyList<TableroCampoDto>> ListarCamposActivosAsync(Guid tableroId, CancellationToken ct) =>
        await _db.TableroCampos.AsNoTracking().Where(c => c.TableroId == tableroId && c.Activo)
            .OrderBy(c => c.Orden)
            .Select(c => new TableroCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.MostrarEnFiltro, c.Columna, c.Descripcion, c.Requerido, c.ValorPorDefecto, c.PermiteVarios, c.CamposSuma, c.Activo))
            .ToListAsync(ct);

    // ===================== Config de presentacion de COLUMNAS del tablero =====================
    // Per-tenant + per-tablero (compartida por la copropiedad; RLS acota por tenant, el WHERE por tablero).
    // Analogo a MiCopropiedadService.*CamposConfig* pero llaveado por tablero en vez de por 'entidad': el
    // scope es el tableroId de la ruta, asi que la 'entidad' del DTO se ignora (se responde "tablero"). El
    // gestor de campos compartido (Selector de Campos, opcion A) las consume via RutaConfig. La UI manda la
    // fila COMPLETA (estado deseado), por eso se asigna tal cual; la clave del upsert es (tablero, campo_clave).
    // 'campo_clave' es la columna de sistema (titulo/est/resp/...) o el campo propio ("cd:{id}").
    public async Task<IReadOnlyList<UnidadCampoConfigDto>> ListarColumnasConfigAsync(Guid tableroId, CancellationToken ct) =>
        await _db.TableroCamposConfig.AsNoTracking()
            .Where(c => c.TableroId == tableroId)
            .Select(c => new UnidadCampoConfigDto(c.CampoClave, c.Alias, c.Opciones, c.Tipo, c.Formato, c.Oculto, c.Orden, "tablero", null))
            .ToListAsync(ct);

    public async Task<UnidadCampoConfigDto> GuardarColumnaConfigAsync(Guid tableroId, GuardarUnidadCampoConfigRequest req, CancellationToken ct)
    {
        if (!await _db.Tableros.AnyAsync(t => t.Id == tableroId, ct))
            throw new InvalidOperationException("Tablero no encontrado.");
        var clave = (req.CampoClave ?? "").Trim();
        if (clave.Length == 0) throw new InvalidOperationException("CampoClave obligatorio.");
        var c = await _db.TableroCamposConfig.FirstOrDefaultAsync(x => x.TableroId == tableroId && x.CampoClave == clave, ct);
        if (c is null)
        {
            c = new TableroCampoConfig { TableroId = tableroId, CampoClave = clave };
            _db.TableroCamposConfig.Add(c);
        }
        AplicarColumnaConfig(c, req);
        await _db.SaveChangesAsync(ct);
        return new UnidadCampoConfigDto(c.CampoClave, c.Alias, c.Opciones, c.Tipo, c.Formato, c.Oculto, c.Orden, "tablero");
    }

    // Guarda VARIAS filas en una sola transaccion. Lo usa el reordenamiento por flechas/drag del gestor, que
    // manda la fila completa de cada columna (no solo su posicion): de lo contrario las filas creadas al vuelo
    // tomarian el default de 'oculto' y una columna oculta se haria visible sola al reordenar. Dedup por clave.
    public async Task<IReadOnlyList<UnidadCampoConfigDto>> GuardarColumnasConfigLoteAsync(
        Guid tableroId, List<GuardarUnidadCampoConfigRequest> filas, CancellationToken ct)
    {
        if (!await _db.Tableros.AnyAsync(t => t.Id == tableroId, ct))
            throw new InvalidOperationException("Tablero no encontrado.");
        if (filas is null || filas.Count == 0) return await ListarColumnasConfigAsync(tableroId, ct);

        var pedidos = new List<(string Clave, GuardarUnidadCampoConfigRequest Req)>();
        foreach (var req in filas)
        {
            var clave = (req?.CampoClave ?? "").Trim();
            if (clave.Length == 0) continue;
            if (pedidos.Any(p => p.Clave == clave)) continue;   // gana la primera aparicion
            pedidos.Add((clave, req!));
        }
        if (pedidos.Count == 0) return await ListarColumnasConfigAsync(tableroId, ct);

        var claves = pedidos.Select(p => p.Clave).ToList();
        var existentes = await _db.TableroCamposConfig
            .Where(x => x.TableroId == tableroId && claves.Contains(x.CampoClave))
            .ToListAsync(ct);
        foreach (var (clave, req) in pedidos)
        {
            var c = existentes.FirstOrDefault(x => x.CampoClave == clave);
            if (c is null)
            {
                c = new TableroCampoConfig { TableroId = tableroId, CampoClave = clave };
                _db.TableroCamposConfig.Add(c);
            }
            AplicarColumnaConfig(c, req);
        }
        await _db.SaveChangesAsync(ct);
        return await ListarColumnasConfigAsync(tableroId, ct);
    }

    private static void AplicarColumnaConfig(TableroCampoConfig c, GuardarUnidadCampoConfigRequest req)
    {
        c.Alias = string.IsNullOrWhiteSpace(req.Alias) ? null : req.Alias.Trim();
        c.Opciones = string.IsNullOrWhiteSpace(req.Opciones)
            ? null
            : string.Join('\n', req.Opciones.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        c.Tipo = req.Tipo;
        c.Formato = string.IsNullOrWhiteSpace(req.Formato) ? null : req.Formato.Trim();
        c.Oculto = req.Oculto;
        c.Orden = req.Orden;
    }

    /// <summary>Sube (direccion &lt; 0) o baja (direccion &gt;= 0) un campo, intercambiando el
    /// Orden con el campo vecino. Normaliza los ordenes a 0..n-1 para tolerar huecos/empates.</summary>
    public async Task<bool> ReordenarCampoAsync(Guid tableroId, Guid campoId, int direccion, CancellationToken ct)
    {
        var campos = await _db.TableroCampos.Where(c => c.TableroId == tableroId)
            .OrderBy(c => c.Orden).ThenBy(c => c.Id).ToListAsync(ct);
        for (int i = 0; i < campos.Count; i++) campos[i].Orden = i;
        var idx = campos.FindIndex(c => c.Id == campoId);
        if (idx < 0) return false;
        var swap = idx + (direccion < 0 ? -1 : 1);
        if (swap < 0 || swap >= campos.Count) return false;   // ya esta en el extremo
        (campos[idx].Orden, campos[swap].Orden) = (campos[swap].Orden, campos[idx].Orden);
        campos[idx].UpdatedAt = campos[swap].UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<TableroDto>> ListarTablerosAsync(CancellationToken ct)
    {
        await AsegurarEstadosBaseAsync(ct);
        await AsegurarTableroGeneralAsync(ct);
        var tableros = await _db.Tableros.AsNoTracking().Where(t => t.Activo).OrderBy(t => t.Orden).ToListAsync(ct);
        var result = new List<TableroDto>(tableros.Count);
        foreach (var t in tableros) result.Add(await MapTableroAsync(t, ct));
        return result;
    }

    public async Task<TableroDto?> GetTableroAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.Tableros.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return t is null ? null : await MapTableroAsync(t, ct);
    }

    private async Task SetTableroUsuariosAsync(Guid tableroId, IReadOnlyList<Guid>? personaIds, CancellationToken ct)
    {
        var nuevos = (personaIds ?? Array.Empty<Guid>()).Distinct().ToList();
        // H-2: valida contra el tenant SOLO los PersonaId que no eran ya miembros del tablero. Los ya
        // miembros se preservan (incluye invitados externos agregados por correo, cross-tenant deliberado:
        // ver S-20 en AgregarUsuarioTableroPorCorreoAsync); reenviar la lista completa en un "Actualizar
        // tablero" no debe expulsarlos. Solo bloquea meter por la lista una persona nueva de otra copropiedad.
        var yaMiembros = (await _db.TableroUsuarios.AsNoTracking()
            .Where(u => u.TableroId == tableroId)
            .Select(u => u.PersonaId)
            .ToListAsync(ct)).ToHashSet();
        foreach (var pid in nuevos.Where(p => !yaMiembros.Contains(p)))
            await ValidarPersonaDelTenantAsync(pid, "usuarios del tablero", ct);

        await _db.TableroUsuarios.Where(u => u.TableroId == tableroId).ExecuteDeleteAsync(ct);
        foreach (var pid in nuevos)
            _db.TableroUsuarios.Add(new TableroUsuario { TableroId = tableroId, PersonaId = pid });
        await _db.SaveChangesAsync(ct);
    }

    public async Task<TableroDto> CrearTableroAsync(GuardarTableroRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("Nombre del tablero requerido.");
        var maxOrden = await _db.Tableros.AnyAsync(ct) ? await _db.Tableros.MaxAsync(t => t.Orden, ct) : -1;
        var t = new Tablero
        {
            Nombre = req.Nombre.Trim(),
            Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim(),
            Color = string.IsNullOrWhiteSpace(req.Color) ? "#6D4FE3" : req.Color.Trim(),
            Orden = maxOrden + 1,
            Activo = true
        };
        _db.Tableros.Add(t);
        await _db.SaveChangesAsync(ct);
        await SetTableroUsuariosAsync(t.Id, req.UsuarioPersonaIds, ct);
        // 2b: quien crea el tablero queda como miembro (si no, un no-Administrador perderia de vista su propio tablero).
        // Es el usuario de la sesion en esta copropiedad: entra directo, sin la validacion de Directorio de los elegidos
        // a mano (un usuario sin vinculo en el Directorio no podria crear tableros).
        if (Guid.TryParse(_http.HttpContext?.User?.FindFirstValue("persona_id"), out var creador)
            && !await _db.TableroUsuarios.AnyAsync(u => u.TableroId == t.Id && u.PersonaId == creador, ct))
        {
            _db.TableroUsuarios.Add(new TableroUsuario { TableroId = t.Id, PersonaId = creador });
            await _db.SaveChangesAsync(ct);
        }
        await SembrarCampoContratistaAsync(t.Id, ct);   // 2a
        await SembrarEstadosTableroAsync(t.Id, ct);
        await SembrarPrioridadesTableroAsync(t.Id, ct);   // Fase 2: 4 prioridades de fabrica
        return (await GetTableroAsync(t.Id, ct))!;
    }

    public async Task<bool> ActualizarTableroAsync(Guid id, GuardarTableroRequest req, CancellationToken ct)
    {
        var t = await _db.Tableros.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return false;
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("Nombre del tablero requerido.");
        t.Nombre = req.Nombre.Trim();
        t.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        t.Color = string.IsNullOrWhiteSpace(req.Color) ? t.Color : req.Color.Trim();
        t.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await SetTableroUsuariosAsync(t.Id, req.UsuarioPersonaIds, ct);
        return true;
    }

    // Enlazar/desenlazar una persona a un tablero (2.5.D: gestion de tableros desde el usuario).
    public async Task<bool> AgregarUsuarioTableroAsync(Guid tableroId, Guid personaId, CancellationToken ct)
    {
        var existe = await _db.Tableros.AnyAsync(t => t.Id == tableroId, ct);
        if (!existe) return false;
        // H-2: enlazar directo exige que la persona sea de esta copropiedad (el invite cross-tenant va por
        // AgregarUsuarioTableroPorCorreoAsync, otro flujo).
        await ValidarPersonaDelTenantAsync(personaId, "usuario del tablero", ct);
        var ya = await _db.TableroUsuarios.AnyAsync(u => u.TableroId == tableroId && u.PersonaId == personaId, ct);
        if (!ya)
        {
            _db.TableroUsuarios.Add(new TableroUsuario { TableroId = tableroId, PersonaId = personaId });
            await _db.SaveChangesAsync(ct);
        }
        return true;
    }

    public async Task<AgregarPorCorreoResultado> AgregarUsuarioTableroPorCorreoAsync(Guid tableroId, string email, CancellationToken ct)
    {
        email = (email ?? "").Trim();
        if (email.Length == 0 || !email.Contains('@'))
            return new AgregarPorCorreoResultado(false, "Escribe un correo valido.", null, false);
        if (!await _db.Tableros.AnyAsync(t => t.Id == tableroId, ct))
            return new AgregarPorCorreoResultado(false, "Tablero no encontrado.", null, false);

        // Usuario del sistema = cuenta con login (asp_net_users) con persona asociada. Es GLOBAL
        // (sin tenant): se busca por el correo normalizado exacto, aunque sea de otro cliente.
        var norm = email.ToUpperInvariant();
        var personaId = await _db.Users.IgnoreQueryFilters()
            .Where(u => u.NormalizedEmail == norm && u.PersonaId != null)
            .Select(u => u.PersonaId)
            .FirstOrDefaultAsync(ct);
        if (personaId is not Guid pid)
            return new AgregarPorCorreoResultado(false,
                "No hay un usuario del sistema con ese correo (debe tener cuenta activa en la plataforma).", null, false);

        // S-20: NO devolvemos el nombre real de la persona (seria una fuga de PII de cuentas de
        // otros tenants al invitador). Usamos el propio correo como etiqueta de confirmacion. La
        // existencia de la cuenta sigue siendo inferible (es inherente al alta-por-correo); un flujo
        // por token de invitacion enviado al invitado eliminaria tambien ese residual.
        var ya = await _db.TableroUsuarios.AnyAsync(u => u.TableroId == tableroId && u.PersonaId == pid, ct);
        if (!ya)
        {
            _db.TableroUsuarios.Add(new TableroUsuario { TableroId = tableroId, PersonaId = pid });
            await _db.SaveChangesAsync(ct);
        }
        return new AgregarPorCorreoResultado(true, null, email, ya);
    }

    public async Task<bool> QuitarUsuarioTableroAsync(Guid tableroId, Guid personaId, CancellationToken ct)
    {
        var n = await _db.TableroUsuarios.Where(u => u.TableroId == tableroId && u.PersonaId == personaId).ExecuteDeleteAsync(ct);
        return n > 0;
    }

    public async Task<bool> EliminarTableroAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.Tableros.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return false;
        // Soft-delete: ocultamos el tablero pero conservamos sus tarjetas/estados.
        t.Activo = false;
        t.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<TableroBoardDto?> GetTableroBoardAsync(Guid tableroId, CancellationToken ct, bool verCerradas = false,
        string? origenCodigo = null, Guid? origenEntidadId = null)
    {
        await AsegurarTableroDefaultAsync(ct);
        var t = await _db.Tableros.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tableroId && x.Activo, ct);
        if (t is null) return null;
        var dto = await MapTableroAsync(t, ct);
        var estados = await _db.TareasEstados.AsNoTracking().Where(e => e.TableroId == tableroId)
            .OrderBy(e => e.Orden).ThenBy(e => e.Nombre)
            .Select(e => new EstadoTareaDto(e.Id, e.Nombre, e.Color, e.Orden, e.EsTerminal, e.EsBase, e.Activo))
            .ToListAsync(ct);
        // Fase 2: prioridades configurables del tablero (si faltan por ser legacy, se siembran perezosamente).
        if (!await _db.TareasPrioridades.AnyAsync(p => p.TableroId == tableroId, ct))
            await SembrarPrioridadesTableroAsync(tableroId, ct);
        var prioridades = await _db.TareasPrioridades.AsNoTracking().Where(p => p.TableroId == tableroId)
            .OrderBy(p => p.Orden).ThenBy(p => p.Nombre)
            .Select(p => new PrioridadTareaDto(p.Id, p.Nombre, p.Color, p.Orden, p.EsBase, p.Activo, p.BaseValor))
            .ToListAsync(ct);
        var tareas = await ListarTareasAsync(null, null, null, null, null, null, ct, tableroId, verCerradas, origenCodigo, origenEntidadId);
        return new TableroBoardDto(dto, estados, tareas, prioridades);
    }

    public async Task<bool> ActualizarProgresoAsync(Guid tareaId, int progreso, CancellationToken ct)
    {
        var t = await _db.Tareas.FirstOrDefaultAsync(x => x.Id == tareaId, ct);
        if (t is null) return false;
        // El progreso de una tarea PADRE se deriva de sus hijas; solo las hojas se editan directo.
        var tieneHijos = await _db.Tareas.AnyAsync(x => x.PadreId == tareaId && !x.Eliminada, ct);
        if (!tieneHijos)
        {
            t.Progreso = Math.Clamp(progreso, 0, 100);
            t.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
        await RecomputarProgresoAncestrosAsync(t.PadreId, ct);
        return true;
    }

    /// <summary>Recalcula el progreso de los ancestros (padre, abuelo...) como promedio del progreso
    /// efectivo de sus hijas directas. Una hija en estado Completada cuenta como 100%.</summary>
    private async Task RecomputarProgresoAncestrosAsync(Guid? padreId, CancellationToken ct)
    {
        var changed = false;
        while (padreId is { } pid)
        {
            var padre = await _db.Tareas.FirstOrDefaultAsync(x => x.Id == pid && !x.Eliminada, ct);
            if (padre is null) break;
            var hijos = await _db.Tareas.Where(x => x.PadreId == pid && !x.Eliminada)
                .Select(x => new { x.Progreso, Nombre = x.Estado!.Nombre }).ToListAsync(ct);
            if (hijos.Count > 0)
            {
                var prom = (int)Math.Round(hijos.Average(h => h.Nombre == EstadoTareaBase.Completada ? 100.0 : h.Progreso));
                if (padre.Progreso != prom) { padre.Progreso = prom; padre.UpdatedAt = DateTimeOffset.UtcNow; changed = true; }
            }
            padreId = padre.PadreId;
        }
        if (changed) await _db.SaveChangesAsync(ct);
    }

    /// <summary>Progreso de una tarea calculado desde sus subtareas (misma regla que RecomputarProgresoAncestrosAsync);
    /// null si no tiene subtareas.</summary>
    private async Task<int?> ProgresoDesdeSubtareasAsync(Guid tareaId, CancellationToken ct)
    {
        var hijos = await _db.Tareas.Where(x => x.PadreId == tareaId && !x.Eliminada)
            .Select(x => new { x.Progreso, Nombre = x.Estado!.Nombre }).ToListAsync(ct);
        if (hijos.Count == 0) return null;
        return (int)Math.Round(hijos.Average(h => h.Nombre == EstadoTareaBase.Completada ? 100.0 : h.Progreso));
    }
}
