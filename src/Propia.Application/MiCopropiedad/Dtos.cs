using Propia.Domain.Enums;

namespace Propia.Application.MiCopropiedad;

// ----- Identidad (seccion 1) -----
public record IdentidadDto(
    Guid Id, string Nombre, string? Nit, string? DigitoVerificacion,
    string? Direccion, string? Ciudad, string? Departamento,
    string? CodigoPropia, TipoCopropiedad? Tipo, Estrato? Estrato,
    string? FotoFachadaUrl, string? LogoUrl, string? Descripcion,
    // Identidad registral (spec v1.0)
    string? NumeroReglamentoPh, string? NotariaRegistro,
    string? MatriculaInmobiliaria, string? LicenciaConstruccion,
    DateOnly? FechaConstitucion,
    // Labels personalizables (spec v1.0)
    string? LabelAgrupacion, string? LabelPiso,
    // Contacto (spec v1.0)
    string? TelefonoContacto = null, string? EmailContacto = null,
    string? Pais = null,
    // Va al ULTIMO: ToIdentidadDto lo construye posicionalmente como (..., Pais, CertificadoMayorExtension).
    string? CertificadoMayorExtension = null);

public record ActualizarIdentidadRequest(
    string Nombre, string? Nit, string? DigitoVerificacion,
    string? Direccion, string? Ciudad, string? Departamento,
    TipoCopropiedad? Tipo, Estrato? Estrato,
    string? FotoFachadaUrl, string? LogoUrl, string? Descripcion,
    string? NumeroReglamentoPh, string? NotariaRegistro,
    string? MatriculaInmobiliaria, string? LicenciaConstruccion,
    DateOnly? FechaConstitucion,
    string? LabelAgrupacion, string? LabelPiso,
    string? TelefonoContacto = null, string? EmailContacto = null,
    string? Pais = null,
    string? CertificadoMayorExtension = null);

// ----- Distribucion: Unidades (seccion 2). El codigo de la unidad ES su Numero (texto libre). -----

// PropietarioNombre/PropietariosCount vienen resueltos en el listado (ListUnidadesAsync) para
// que la tabla de Distribucion pueda mostrar el propietario sin pedir las personas de cada
// unidad una por una. Van al final y con default: los demas consumidores no se enteran.
public record UnidadDto(
    Guid Id, string Numero, TipoUnidad Tipo,
    int? Piso,
    decimal CoeficientePropiedad, decimal? AreaM2,
    int? Habitaciones, int? Banos, int? Parqueaderos,
    string? Estado, string? Observaciones,
    string? MatriculaInmobiliaria = null, bool PagaAdministracion = true,
    decimal? CuotaMensual = null,
    string? PropietarioNombre = null, int PropietariosCount = 0,
    Guid? PrincipalId = null,     // si es un anexo (parqueadero/cuarto util), la unidad principal a la que pertenece
    string? ReferenciaPago = null,
    Guid? TipoCustomId = null, string? TipoCustomNombre = null,
    // Modulos contributivos (coeficientes adicionales por unidad). Van al final y con default
    // para no romper a los consumidores posicionales que ya existen.
    decimal? ModuloContributivo1 = null, decimal? ModuloContributivo2 = null,
    decimal? ModuloContributivo3 = null, decimal? ModuloContributivo4 = null,
    decimal? ModuloContributivo5 = null);

public record CrearUnidadRequest(
    string Numero, TipoUnidad Tipo, int? Piso,
    decimal CoeficientePropiedad, decimal? AreaM2,
    int? Habitaciones, int? Banos, int? Parqueaderos,
    string? Estado, string? Observaciones,
    string? MatriculaInmobiliaria = null, bool PagaAdministracion = true,
    decimal? CuotaMensual = null, string? ReferenciaPago = null,
    Guid? TipoCustomId = null,
    decimal? ModuloContributivo1 = null, decimal? ModuloContributivo2 = null,
    decimal? ModuloContributivo3 = null, decimal? ModuloContributivo4 = null,
    decimal? ModuloContributivo5 = null);

/// <summary>Actualiza la ficha completa de una unidad (todos los campos editables).</summary>
public record ActualizarUnidadRequest(
    string Numero, TipoUnidad Tipo, int? Piso,
    decimal CoeficientePropiedad, decimal? AreaM2,
    int? Habitaciones, int? Banos, int? Parqueaderos,
    string? Estado, string? Observaciones,
    string? MatriculaInmobiliaria, bool PagaAdministracion,
    decimal? CuotaMensual = null, string? ReferenciaPago = null,
    Guid? TipoCustomId = null,
    decimal? ModuloContributivo1 = null, decimal? ModuloContributivo2 = null,
    decimal? ModuloContributivo3 = null, decimal? ModuloContributivo4 = null,
    decimal? ModuloContributivo5 = null);

// ----- Vinculos entre unidades (seccion 2 - RN-09) -----
public record UnidadVinculoDto(
    Guid Id, Guid UnidadAsociadaId, string AsociadaNumero, TipoUnidad AsociadaTipo,
    bool IncluyeEnFacturacion);

public record CrearVinculoUnidadRequest(Guid UnidadAsociadaId, bool IncluyeEnFacturacion);

// ----- Personas vinculadas a una unidad (Propietario/Residente/Familiar/Arrendatario/Apoderado) -----
public record UnidadPersonaDto(
    Guid Id, Guid PersonaId, string PersonaNombre, string PersonaDocumento,
    string? PersonaEmail, string? PersonaTelefono,
    RolUnidadPersona Rol, bool Habita, string? Parentesco,
    string PersonaNombres = "", string PersonaApellidos = "",
    // El miembro puede ser persona natural o empresa (dueno/residente juridico). Para empresa,
    // PersonaId lleva Guid.Empty y EmpresaId el id; PersonaNombre/Documento muestran razon social/NIT.
    EntidadDirectorio EntidadTipo = EntidadDirectorio.Persona,
    Guid? EmpresaId = null,
    bool Activo = true);

// ----- Residentes: vista agregada de TODAS las personas de las unidades del tenant.
//       Cada fila es un UnidadPersona (persona o empresa) con el codigo de su unidad. -----
public record ResidenteResumenDto(
    Guid UnidadPersonaId, Guid UnidadId, string UnidadNumero, string UnidadCodigo,
    EntidadDirectorio EntidadTipo, Guid? PersonaId, Guid? EmpresaId,
    string Nombre, string Documento, string? Email, string? Telefono,
    RolUnidadPersona Rol, bool Habita, string? Parentesco, bool Activo);

// PersonaId llega cuando la persona se eligio con el SelectorPersona (ya existe y ya quedo
// vinculada a la copropiedad). En ese caso Documento/Nombres/Apellidos van vacios y no se
// usan: el selector solo devuelve el documento enmascarado, asi que no hay con que buscarla.
// Sin PersonaId se conserva el camino viejo de buscar-o-crear por documento.
public record AgregarPersonaUnidadRequest(
    string Documento, string Nombres, string Apellidos,
    string? Email, string? Telefono,
    RolUnidadPersona Rol, bool Habita = true, string? Parentesco = null,
    Guid? PersonaId = null,
    // Cuando el miembro es una empresa (dueno/residente juridico): EntidadTipo = Empresa y EmpresaId.
    // El selector resuelve la identidad, asi que por esta via Documento/Nombres/Apellidos van vacios.
    EntidadDirectorio EntidadTipo = EntidadDirectorio.Persona,
    Guid? EmpresaId = null,
    bool Activo = true,
    // Tipo de documento al CREAR la persona (la carga masiva lo trae en TIPO ID). Null = CC.
    TipoDocumento? TipoDocumento = null);

// ----- Campos personalizados de unidad: la DEFINICION es por copropiedad (catalogo compartido,
//       aplica a todas las unidades) y el VALOR es por unidad. -----
public record UnidadCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record CrearCampoDefinicionRequest(string Label, TipoCampoTablero Tipo = TipoCampoTablero.Texto, string? Opciones = null, string? Descripcion = null);
public record ActualizarCampoDefinicionRequest(string Label, TipoCampoTablero Tipo, string? Opciones, int Orden, string? Descripcion = null);
public record UnidadCampoDto(Guid DefinicionId, string Label, int Orden, string? Valor, TipoCampoTablero Tipo, string? Opciones);
public record SetCampoValorRequest(string? Valor);
// Valor plano (unidad+definicion) para pintar los campos dinamicos como columnas de la tabla sin N+1.
public record UnidadCampoValorFlatDto(Guid UnidadId, Guid DefinicionId, string? Valor);

// Fase 2: resuelve id -> nombre de las personas VINCULADAS al tenant (usuarios del tenant + personas del
// directorio), para que los campos Usuario/Directorio muestren el NOMBRE y no el Guid. Tenant-scoped: no
// expone personas de otros tenants.
public record PersonaVinculadaDto(Guid PersonaId, string NombreCompleto);

// ----- Configuracion de los CAMPOS FIJOS del sistema (alias + opciones de lista, ej. Estado). -----
// Etapa B: ademas del alias/opciones, la config guarda el tipo override, el formato y la
// visibilidad/orden POR COPROPIEDAD. Los parametros nuevos van AL FINAL y con default para no
// romper a los consumidores que ya construyen estos records posicionalmente.
// Entidad discrimina a que ficha pertenece el campo: unidad | personas | vehiculos | mascotas | terceros.
public record UnidadCampoConfigDto(
    string CampoClave, string? Alias, string? Opciones,
    TipoCampoTablero? Tipo = null, string? Formato = null, bool Oculto = false, int? Orden = null,
    string Entidad = "unidad", string? Descripcion = null);
public record GuardarUnidadCampoConfigRequest(
    string CampoClave, string? Alias, string? Opciones,
    TipoCampoTablero? Tipo = null, string? Formato = null, bool Oculto = false, int? Orden = null,
    string Entidad = "unidad", string? Descripcion = null);
// Orden de las columnas de la tabla de unidades: la lista llega completa y en orden.
// Conteo de unidades por valor de Estado (para advertir al quitar una opcion en uso).
public record UnidadEstadoUsoDto(string Estado, int Unidades);
// Renombrar un valor de Estado: migra el dato de las unidades que lo tienen.
public record RenombrarEstadoRequest(string Anterior, string Nuevo);
// Renombrar un tipo de unidad personalizado.
public record RenombrarTipoUnidadRequest(string Nombre);

// --- Campos dinamicos tipados de Equipos y Zonas (mismo patron que Unidad; requests genericos reutilizados) ---
public record EquipoCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record EquipoCampoDinDto(Guid DefinicionId, string Label, int Orden, string? Valor, TipoCampoTablero Tipo, string? Opciones);
public record EquipoCampoValorFlatDto(Guid EquipoActivoId, Guid DefinicionId, string? Valor);
public record ZonaCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record ZonaCampoDinDto(Guid DefinicionId, string Label, int Orden, string? Valor, TipoCampoTablero Tipo, string? Opciones);
public record ZonaCampoValorFlatDto(Guid ZonaComunId, Guid DefinicionId, string? Valor);
// Campos dinamicos de Mantenimiento: Programacion (cronograma) e Intervencion (mismo patron; requests genericos reutilizados).
public record ProgramacionCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record ProgramacionCampoDinDto(Guid DefinicionId, string Label, int Orden, string? Valor, TipoCampoTablero Tipo, string? Opciones);
public record ProgramacionCampoValorFlatDto(Guid ProgramacionTareaId, Guid DefinicionId, string? Valor);
public record IntervencionCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record IntervencionCampoDinDto(Guid DefinicionId, string Label, int Orden, string? Valor, TipoCampoTablero Tipo, string? Opciones);
public record IntervencionCampoValorFlatDto(Guid MantenimientoIntervencionId, Guid DefinicionId, string? Valor);
// Campos dinamicos propios de los USUARIOS del tenant (mismo patron que zonas/equipos; el registro
// del valor es el UsuarioTenant.Id).
public record UsuarioCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record UsuarioCampoValorFlatDto(Guid UsuarioTenantId, Guid DefinicionId, string? Valor);

// --- Campos dinamicos tipados de las entidades vinculadas a una unidad (personas, vehiculos,
//     mascotas, terceros). Mismo patron que equipos/zonas: la DEFINICION es por copropiedad y
//     el VALOR es por registro. Reusan CrearCampoDefinicionRequest/ActualizarCampoDefinicionRequest/
//     SetCampoValorRequest. ---
public record PersonaCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record PersonaCampoValorFlatDto(Guid UnidadPersonaId, Guid DefinicionId, string? Valor);
// Campos propios del Directorio de terceros (catalogo propio; valor por persona o empresa, con o sin unidad). T21.
public record DirectorioCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record DirectorioCampoValorFlatDto(Guid EntidadId, Guid DefinicionId, string? Valor);
public record VehiculoCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record VehiculoCampoValorFlatDto(Guid UnidadPlacaId, Guid DefinicionId, string? Valor);
public record MascotaCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record MascotaCampoValorFlatDto(Guid UnidadMascotaId, Guid DefinicionId, string? Valor);
public record TerceroCampoDefinicionDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion = null);
public record TerceroCampoValorFlatDto(Guid UnidadEmpleadaId, Guid DefinicionId, string? Valor);

// ----- Documentos / anexos de una unidad (archivo en blob + nombre) -----
public record UnidadDocumentoDto(Guid Id, string Nombre, string Url, long Tamano);

// ----- Prototipo v3, ficha de inmueble: bloques nuevos por unidad -----

// Placas habilitadas para ingreso (control de acceso de Porteria 2.12).
public record UnidadPlacaDto(Guid Id, string Placa, TipoVehiculo TipoVehiculo);

// Vista agregada de TODOS los vehiculos de la copropiedad (modulo /vehiculos), con la unidad a la
// que pertenecen. Mismo patron que ResidenteResumenDto: la ficha de la unidad sigue trabajando con
// UnidadPlacaDto; esto es solo para la tabla transversal.
public record VehiculoResumenDto(
    Guid PlacaId, Guid UnidadId, string UnidadNumero, string UnidadCodigo,
    string Placa, TipoVehiculo TipoVehiculo,
    // PropietarioNombre resuelto: override si PropietarioPersonaId no es null, si no el dueno de la unidad.
    string? PropietarioNombre, Guid? PropietarioPersonaId = null);
public record CrearUnidadPlacaRequest(string Placa, TipoVehiculo TipoVehiculo, Guid? PropietarioPersonaId = null);
// PUT es MERGE: lo que llega null no se toca.
public record ActualizarUnidadPlacaRequest(string? Placa = null, TipoVehiculo? TipoVehiculo = null);

// Propietario override (opcional) del vehiculo/mascota. PersonaId = null -> limpiar (vuelve al dueno de la unidad).
// Endpoint dedicado para no chocar con el MERGE del PUT general (null = "no tocar" vs null = "limpiar").
public record ActualizarPropietarioRequest(Guid? PersonaId);

// Arriendos y cobros mensuales de la unidad.
public record UnidadArriendoDto(Guid Id, string Concepto, decimal ValorMensual, string? Referencia);
public record CrearUnidadArriendoRequest(string Concepto, decimal ValorMensual, string? Referencia);

// Mascotas registradas en la unidad. TipoCustom = etiqueta propia del tenant (null = usa el enum Tipo).
public record UnidadMascotaDto(Guid Id, string Nombre, TipoMascota Tipo, string? Raza, string? TipoCustom = null);

// Vista agregada de TODAS las mascotas de la copropiedad (modulo /mascotas). Ver VehiculoResumenDto.
public record MascotaResumenDto(
    Guid MascotaId, Guid UnidadId, string UnidadNumero, string UnidadCodigo,
    string Nombre, TipoMascota Tipo, string? Raza,
    string? PropietarioNombre, string? TipoCustom = null, Guid? PropietarioPersonaId = null);
public record CrearUnidadMascotaRequest(string Nombre, TipoMascota Tipo, string? Raza, string? TipoCustom = null, Guid? PropietarioPersonaId = null);
// TipoCustom: null = no tocar (MERGE); "" = limpiar (vuelve al enum); texto = tipo propio.
public record ActualizarUnidadMascotaRequest(string? Nombre = null, TipoMascota? Tipo = null, string? Raza = null, string? TipoCustom = null);

// Empleada(s) de servicio de la unidad.
public record UnidadEmpleadaDto(Guid Id, string Nombre, string? Documento, string? Celular, string? Horario, Guid? PersonaId = null);
// PersonaId llega del SelectorPersona. Sin el, se conserva el alta por texto (una empleada
// puede registrarse antes de completar sus datos).
public record CrearUnidadEmpleadaRequest(string Nombre, string? Documento, string? Celular, string? Horario, Guid? PersonaId = null);

// ----- Prototipo v3 Oleada 2 -----
// Historico de titularidad (propietarios) de la unidad. Actual = Hasta es null.
public record UnidadTitularidadDto(Guid Id, string Nombre, string? Rol, DateOnly Desde, DateOnly? Hasta, bool Actual, Guid? PersonaId = null);
// PersonaId opcional: un titular historico puede no existir en el Directorio y aun asi
// debe poder registrarse por nombre.
public record CrearUnidadTitularidadRequest(string Nombre, string? Rol, DateOnly Desde, DateOnly? Hasta, Guid? PersonaId = null);

// Campos dinamicos (EAV) por persona vinculada a la unidad.
public record UnidadPersonaCampoDto(Guid Id, string Label, string? Valor);
public record CrearUnidadPersonaCampoRequest(string Label, string? Valor);

/// <summary>
/// Cuota consolidada: coeficiente y cuota total de una unidad principal sumando
/// sus unidades asociadas con IncluyeEnFacturacion=true (RN-09).
/// </summary>
public record CuotaConsolidadaDto(
    Guid UnidadId, string Numero,
    decimal CoefPrincipal, decimal CoefAsociadasFactura, decimal CoefTotal,
    int CantidadAsociadas, int CantidadAsociadasFactura);

/// <summary>Resultado del rebalanceo de coeficientes (Ley 675 art. 26: suma = 100%).</summary>
public record RebalanceoCoeficientesDto(
    int UnidadesActualizadas, decimal SumaAnterior, decimal SumaNueva,
    decimal CoefPorApartamento, int Apartamentos, int NoPagan);

// ----- Gobierno: Miembros del Consejo (seccion 4) -----
public record MiembroConsejoDto(
    Guid Id, Guid PersonaId, string PersonaNombre,
    CargoConsejo Cargo, DateOnly FechaInicio, DateOnly? FechaFin, bool Activo);

public record AgregarMiembroConsejoRequest(
    Guid PersonaId, CargoConsejo Cargo, DateOnly FechaInicio, DateOnly? FechaFin);

// ----- Comites (seccion 4) -----
public record ComiteDto(Guid Id, string Nombre, string? Descripcion, DateOnly FechaConformacion, bool Activo, int CantidadMiembros);
public record CrearComiteRequest(string Nombre, string? Descripcion, DateOnly FechaConformacion);
public record ComiteMiembroDto(Guid Id, Guid ComiteId, Guid PersonaId, string PersonaNombre, string? CargoEnComite, bool Activo);
public record AgregarComiteMiembroRequest(Guid ComiteId, Guid PersonaId, string? CargoEnComite);

// ----- Revisor Fiscal (seccion 4) -----
public record RevisorFiscalDto(Guid Id, Guid PersonaId, string PersonaNombre, string? NumeroTarjetaProfesional, DateOnly FechaPosesion, DateOnly? FechaFin, bool Activo);
public record DesignarRevisorFiscalRequest(Guid PersonaId, string? NumeroTarjetaProfesional, DateOnly FechaPosesion);

// ----- Equipo de trabajo (seccion 3) -----
public record MiembroEquipoDto(
    Guid Id, Guid PersonaId, string PersonaNombre,
    RolEquipo Rol, string? RolPersonalizado, TipoVinculacion Tipo,
    DateOnly FechaVinculacion, DateOnly? FechaFin, bool Activo, bool EsUsuarioSistema,
    string? Telefono, string? Email);

public record AgregarMiembroEquipoRequest(
    Guid PersonaId, RolEquipo Rol, string? RolPersonalizado, TipoVinculacion Tipo,
    DateOnly FechaVinculacion, string? Telefono, string? Email, string? Observaciones);

// Para crear o buscar Persona on-the-fly al vincular un miembro de equipo
public record VincularPersonaPorDocumentoRequest(string Documento, string Nombres, string Apellidos, string? Email, string? Telefono,
    TipoDocumento? TipoDocumento = null);

// ----- Gobierno consolidado por persona (para tags en el modulo Usuarios 2.5) -----
public record GobiernoConsejoTag(Guid MiembroId, CargoConsejo Cargo);
public record GobiernoComiteTag(Guid MiembroId, Guid ComiteId, string ComiteNombre, string? Cargo);
public record GobiernoRevisorTag(Guid RevisorId, string? NumeroTarjetaProfesional);
public record GobiernoEquipoTag(Guid MiembroId, RolEquipo Rol, string? RolPersonalizado);
public record GobiernoPersonaDto(
    GobiernoConsejoTag? Consejo,
    IReadOnlyList<GobiernoComiteTag> Comites,
    GobiernoRevisorTag? Revisor,
    GobiernoEquipoTag? Equipo);

// ----- Servicios: Contratos (seccion 5) -----
public record ContratoServicioDto(
    Guid Id, TipoServicio Tipo, string Proveedor, string? NitProveedor, string? Contacto,
    DateOnly FechaInicio, DateOnly? FechaFin, decimal? ValorMensual, string? Observaciones,
    EstadoContrato Estado, int DiasAnticipacionAlerta,
    int? DiasParaVencer, bool AlertaVencimiento,
    bool RenovacionAutomatica = false, Guid? ServicioId = null, Guid? ExpedienteId = null,
    Guid? ProyectoTareaId = null, int CantidadAdjuntos = 0,
    IReadOnlyList<ContratoCampoValorDto>? CamposValores = null, Guid? EtapaId = null,
    // ----- Campos del pedido de Contratos (Ola 1) -----
    string? NumeroContrato = null, string? TipoContrato = null, string? Categoria = null,
    decimal? ValorTotal = null, int? FormaPagoCuotas = null, bool PagoMensual = false,
    TipoActivoMantenimiento? AsociadoTipo = null, Guid? AsociadoId = null, string? AsociadoNombre = null,
    Guid? ProveedorPersonaId = null, Guid? ProveedorEmpresaId = null, Guid? ContactoPersonaId = null,
    SemaforoContrato SemaforoVencimiento = SemaforoContrato.Ninguno,
    // Contacto del contratista (snapshot). El "Contacto" unico se retira del modal; estos 3 lo reemplazan en la UI.
    string? TelefonoContratista = null, string? CorreoContratista = null, string? DireccionContratista = null,
    // Forma de pago (metodo, lista) + Tipo de servicio como texto (lista del catalogo).
    string? FormaPago = null, string? TipoServicioTexto = null,
    // Representante legal del contratista y ciudad del contrato (los trae el Agente Documental).
    string? RepresentanteLegal = null, string? Ciudad = null,
    // Servicio publico (2.17) al que pertenece el contrato (reemplaza en la UI al catalogo viejo de servicios).
    Guid? CuentaServicioPublicoId = null);

// ----- Etapas de flujo (Kanban) de contratos -----
public record ContratoEtapaDto(Guid Id, string Nombre, int Orden, string? Color, bool Activo = true);
public record CrearContratoEtapaRequest(string Nombre, string? Color);
public record ActualizarContratoEtapaRequest(string Nombre, string? Color, bool Activo = true);
public record ReordenarContratoEtapasRequest(List<Guid> Orden);
public record CambiarEtapaContratoRequest(Guid? EtapaId);

// ----- Expedientes vinculados a un contrato (Ola 2: pestana Documentos) -----
public record ContratoExpedienteDto(Guid ExpedienteId, string Codigo, string Nombre);

// ----- Campos personalizados (EAV) de contratos -----
public record ContratoCampoDto(
    Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion, bool Activo);
public record ContratoCampoValorDto(Guid CampoId, string? Valor);
public record CrearContratoCampoRequest(string Label, TipoCampoTablero Tipo, string? Opciones, string? Descripcion);
// PUT MERGE (adopcion del Selector de Campos): el componente compartido ConfigCamposEntidad edita con la
// forma estandar ActualizarCampoDefinicionRequest(Label, Tipo, Opciones, Orden) y NO envia Descripcion ni
// Activo. Por eso ambos son nullable = "no enviado": el servicio los conserva (no borra la descripcion ni
// oculta el campo). Label tambien nullable por robustez (si no viene, se conserva). El gestor propio manda
// la forma completa (con Activo/Descripcion explicitos) y sigue funcionando igual.
public record ActualizarContratoCampoRequest(string? Label, TipoCampoTablero Tipo, string? Opciones, string? Descripcion, int Orden, bool? Activo);
public record GuardarContratoCampoValorRequest(string? Valor);
// Selector de Campos (Fase 1): forma estandar de los valores (espejo de UnidadCampoValorFlatDto / EquipoCampoDinDto).
public record ContratoCampoValorFlatDto(Guid ContratoId, Guid DefinicionId, string? Valor);
public record ContratoCampoDinDto(Guid DefinicionId, string Label, int Orden, string? Valor, TipoCampoTablero Tipo, string? Opciones);

// Directriz: el proveedor de un contrato es un tercero del Directorio (Persona o Empresa).
// Los campos de texto quedan como snapshot para los contratos ya cargados a mano.
public record CrearContratoServicioRequest(
    TipoServicio Tipo, string Proveedor, string? NitProveedor, string? Contacto,
    DateOnly FechaInicio, DateOnly? FechaFin, decimal? ValorMensual, string? Observaciones,
    int DiasAnticipacionAlerta = 30,
    bool RenovacionAutomatica = false, Guid? ServicioId = null, Guid? ExpedienteId = null,
    Guid? ProyectoTareaId = null,
    Guid? ProveedorPersonaId = null, Guid? ProveedorEmpresaId = null, Guid? ContactoPersonaId = null,
    // ----- Campos del pedido de Contratos (Ola 1) -----
    string? NumeroContrato = null, string? TipoContrato = null, string? Categoria = null,
    decimal? ValorTotal = null, int? FormaPagoCuotas = null, bool PagoMensual = false,
    TipoActivoMantenimiento? AsociadoTipo = null, Guid? AsociadoId = null,
    string? TelefonoContratista = null, string? CorreoContratista = null, string? DireccionContratista = null,
    string? FormaPago = null, string? TipoServicioTexto = null,
    string? RepresentanteLegal = null, string? Ciudad = null,
    Guid? CuentaServicioPublicoId = null,
    // Etapa del flujo (columna de Tarjetas). Null = la primera etapa activa de la copropiedad.
    Guid? EtapaId = null,
    // false = no avisar antes del vencimiento (se guarda DiasAnticipacionAlerta = 0). Null = avisar.
    bool? AvisarVencimiento = null);

/// <summary>
/// Actualiza un contrato. Estado + dias siempre se aplican. Los demas campos son opcionales:
/// si vienen con valor se actualizan (MERGE, conserva los no provistos) - asi el editor de la
/// pagina edita todo y la tool MCP (que solo manda estado+dias) sigue funcionando igual.
/// Los vinculos (servicio/expediente/proyecto/renovacion) solo se aplican si
/// ActualizarVinculos=true, asi la tool MCP no los borra al actualizar estado+dias.
/// </summary>
public record ActualizarContratoRequest(
    EstadoContrato Estado, int DiasAnticipacionAlerta,
    TipoServicio? Tipo = null, string? Proveedor = null, string? NitProveedor = null,
    string? Contacto = null, DateOnly? FechaInicio = null, DateOnly? FechaFin = null,
    decimal? ValorMensual = null, string? Observaciones = null,
    bool ActualizarVinculos = false, bool RenovacionAutomatica = false,
    Guid? ServicioId = null, Guid? ExpedienteId = null, Guid? ProyectoTareaId = null,
    // ----- Campos del pedido de Contratos (Ola 1). MERGE: se aplican si vienen con valor. -----
    string? NumeroContrato = null, string? TipoContrato = null, string? Categoria = null,
    decimal? ValorTotal = null, int? FormaPagoCuotas = null, bool? PagoMensual = null,
    TipoActivoMantenimiento? AsociadoTipo = null, Guid? AsociadoId = null, bool LimpiarAsociado = false,
    Guid? ProveedorPersonaId = null, Guid? ProveedorEmpresaId = null, Guid? ContactoPersonaId = null,
    string? TelefonoContratista = null, string? CorreoContratista = null, string? DireccionContratista = null,
    string? FormaPago = null, string? TipoServicioTexto = null,
    string? RepresentanteLegal = null, string? Ciudad = null,
    // Vinculo: se aplica con ActualizarVinculos=true (como ServicioId).
    Guid? CuentaServicioPublicoId = null,
    // false = no avisar antes del vencimiento (DiasAnticipacionAlerta = 0); true = avisar con los dias
    // enviados. Null = no se toca (DiasAnticipacionAlerta <= 0 conserva lo guardado).
    bool? AvisarVencimiento = null,
    // Cambio de contratista desde la tabla: aplica SOLO ProveedorPersonaId/ProveedorEmpresaId (y toma
    // nombre, NIT y contacto del Directorio) sin tocar los demas vinculos.
    bool ActualizarTercero = false,
    // PUT es MERGE: para VACIAR un opcional hay que nombrarlo aqui. Claves: fin, valor, valortotal, cuotas.
    IReadOnlyList<string>? Limpiar = null);

// ----- Zonas Comunes (seccion 6) -----
public record ZonaComunDto(
    Guid Id, string Nombre, CategoriaZonaComun Categoria, string? Descripcion,
    bool EsReservable, decimal? TarifaReserva, int? CapacidadPersonas,
    string? HorariosUso, string? ReglasUso,
    EstadoZonaComunMantenimiento Estado);

public record CrearZonaComunRequest(
    string Nombre, CategoriaZonaComun Categoria, string? Descripcion,
    bool EsReservable, decimal? TarifaReserva, int? CapacidadPersonas,
    string? HorariosUso, string? ReglasUso);

/// <summary>Cambia el estado operativo de una zona (RN-13/RN-14).</summary>
public record CambiarEstadoZonaRequest(EstadoZonaComunMantenimiento Estado);

/// <summary>Datos base de la zona (pestana "Editar datos" de la ficha). La disponibilidad
/// (reservable, aforo, horarios) NO va aqui: esa se guarda con GuardarZonaFichaRequest.</summary>
public record ActualizarZonaComunRequest(
    string Nombre, CategoriaZonaComun Categoria, string? Descripcion,
    decimal? TarifaReserva, string? ReglasUso, EstadoZonaComunMantenimiento Estado,
    bool? EsReservable = null, int? CapacidadPersonas = null);

// ----- Tipos de unidad personalizados (spec 2.3 - distribucion) -----
public record TipoUnidadCustomDto(Guid Id, string Nombre, bool PagaAdministracionPorDefecto, string? Descripcion, bool Activo);

public record CrearTipoUnidadCustomRequest(string Nombre, bool PagaAdministracionPorDefecto, string? Descripcion);

// ----- Generador inteligente de unidades (spec 2.3 - distribucion) -----
public enum PatronNumeracion
{
    /// <summary>Numeracion compuesta: piso + numero (ej. 101, 102, 1001, 1002).</summary>
    PisoNumero = 1,
    /// <summary>Numeracion corrida: 1, 2, 3... N.</summary>
    Corrido = 2
}

public record GenerarUnidadesRequest(
    IReadOnlyList<GeneradorTorreDto> Torres,
    PatronNumeracion Patron,
    TipoUnidad TipoUnidadDefault,
    decimal CoeficientePorUnidad);

// Nombre ya no crea una Torre: es un PREFIJO de codigo que se antepone al Numero de cada
// unidad generada (ej. prefijo "A" + piso/numero -> "A-101"). Vacio = sin prefijo.
public record GeneradorTorreDto(
    string Nombre,
    int CantidadPisos,
    int UnidadesPorPiso);

public record GenerarUnidadesResponse(
    int UnidadesCreadas,
    IReadOnlyList<Guid> UnidadIds);

// ----- Tipos de coeficiente PH (spec 2.3 - RN-02) -----
public record TipoCoeficienteDto(Guid Id, string Nombre, string? Descripcion, bool EsPrincipal, bool Activo, decimal SumaActual);

public record CrearTipoCoeficienteRequest(string Nombre, string? Descripcion);

public record UnidadCoeficienteDto(Guid TipoCoeficienteId, string TipoNombre, decimal Valor);

public record SetCoeficienteUnidadRequest(Guid TipoCoeficienteId, decimal Valor);

// ----- Importar unidades CSV (spec 2.3 - validador previo + transaccional) -----
public record ImportarUnidadesRequest(string CsvContent);

public record ImportarUnidadesResponse(
    bool Aceptado,
    int FilasLeidas,
    int UnidadesCreadas,
    decimal SumaCoeficientes,
    IReadOnlyList<ImportacionFilaError> Errores);

public record ImportacionFilaError(int Fila, string Campo, string Mensaje);

// ----- Equipos / Activos (seccion 5) -----
public record EquipoActivoDto(
    Guid Id, string Nombre, CategoriaEquipo Categoria,
    TipoElemento Tipo, int Cantidad, bool EsReservable,
    string? Marca, string? Modelo,
    string? NumeroSerie, string? CodigoBarra, DateOnly? FechaInstalacion, DateOnly? GarantiaHasta,
    string? Ubicacion, string? Observaciones,
    int? VidaUtilAnios, DateOnly? FechaAdquisicion, decimal? ValorAdquisicion,
    string? Proveedor, string? NumeroFactura,
    EstadoEquipoActivo Estado, string? CondicionesUso = null);

/// <summary>Creacion basica (lo minimo): nombre + cantidad + tipo + reservable + categoria.</summary>
public record CrearEquipoActivoRequest(
    string Nombre, CategoriaEquipo Categoria,
    TipoElemento Tipo, int Cantidad, bool EsReservable);

/// <summary>Actualiza la ficha tecnica completa de un equipo/activo existente.</summary>
public record ActualizarEquipoActivoRequest(
    string Nombre, CategoriaEquipo Categoria,
    TipoElemento Tipo, int Cantidad, bool EsReservable,
    string? Modelo, string? NumeroSerie,
    DateOnly? FechaInstalacion, DateOnly? GarantiaHasta,
    string? Ubicacion, string? Observaciones,
    int? VidaUtilAnios, DateOnly? FechaAdquisicion, decimal? ValorAdquisicion,
    string? Proveedor, string? NumeroFactura,
    string? CodigoBarra = null, string? CondicionesUso = null,
    // MERGE: null = no tocar (clientes que no la envian conservan la marca); "" = limpiar.
    string? Marca = null);

// ----- Ventanas de disponibilidad (reservas: zonas comunes y equipos reservables) -----
public record VentanaDisponibilidadDto(
    Guid Id, TipoEntidadDisponibilidad TipoEntidad, Guid EntidadId,
    DiaSemana DiaSemana, TimeOnly HoraInicio, TimeOnly HoraFin, bool Activa);

public record GuardarVentanasRequest(
    TipoEntidadDisponibilidad TipoEntidad, Guid EntidadId,
    IReadOnlyList<NuevaVentanaItem> Ventanas);

public record NuevaVentanaItem(DiaSemana DiaSemana, TimeOnly HoraInicio, TimeOnly HoraFin, bool Activa);

/// <summary>Cambia el estado operativo de un equipo (seccion 7).</summary>
public record CambiarEstadoEquipoRequest(EstadoEquipoActivo Estado);

// ----- Ficha tecnica completa del equipo/activo (modal grande estilo prototipo) -----

/// <summary>Valor en libros y depreciacion lineal calculada del activo.</summary>
public record DepreciacionDto(
    decimal CostoAdquisicion, decimal MejorasCapitalizadas, decimal Base,
    int VidaUtilAnios, int AniosUso, decimal DepreciacionAnual,
    decimal DepreciacionAcumulada, decimal ValorEnLibros, int PctDepreciado);

public record EquipoFotoDto(Guid Id, string Url);
public record EquipoMejoraDto(Guid Id, string Descripcion, decimal Valor, DateOnly Fecha, string? DocumentoUrl);
public record EquipoFacturaDto(
    Guid Id, string? Proveedor, Guid? ProveedorPersonaId, Guid? ProveedorEmpresaId, string? NumeroFactura,
    string? Concepto, decimal? Valor, DateOnly? Fecha,
    string? Observacion, Guid? DocumentoId, string? DocumentoNombre, string? DocumentoUrl);
public record AgregarEquipoFacturaRequest(
    string? Proveedor, Guid? ProveedorPersonaId, Guid? ProveedorEmpresaId, string? NumeroFactura,
    string? Concepto, decimal? Valor, DateOnly? Fecha, string? Observacion);
public record EquipoCampoDto(Guid Id, string Label, string? Valor);
public record EquipoRefDto(Guid Id, string Nombre, string? Meta);
public record MantenimientoRefDto(Guid Id, string Tipo, string Titulo, string? Responsable, DateOnly? Fecha, string Estado, Guid? TareaId);
public record TareaRefDto(Guid Id, string Titulo, string Tablero, string Estado);

/// <summary>Agregado que alimenta el modal de ficha tecnica del activo.</summary>
// ----- Documento / anexo de un equipo/activo (archivo en blob + nombre). Espejo de ZonaDocumentoDto. -----
public record EquipoDocumentoDto(Guid Id, string Nombre, string Url);

public record EquipoFichaDto(
    EquipoActivoDto Equipo,
    DepreciacionDto Depreciacion,
    IReadOnlyList<EquipoFotoDto> Fotos,
    IReadOnlyList<EquipoMejoraDto> Mejoras,
    IReadOnlyList<EquipoFacturaDto> Facturas,
    IReadOnlyList<EquipoCampoDto> CamposPersonalizados,
    IReadOnlyList<EquipoRefDto> ContratosVinculados,
    IReadOnlyList<EquipoRefDto> ContratosDisponibles,
    IReadOnlyList<EquipoRefDto> ActivosVinculados,
    IReadOnlyList<EquipoRefDto> ActivosDisponibles,
    IReadOnlyList<MantenimientoRefDto> Mantenimientos,
    IReadOnlyList<TareaRefDto> Tareas,
    IReadOnlyList<EquipoDocumentoDto> Documentos,
    string? CondicionesArchivoUrl = null,
    string? CondicionesArchivoNombre = null);

public record AgregarMejoraRequest(string Descripcion, decimal Valor, DateOnly Fecha);
public record ToggleVinculoRequest(Guid Id, bool Vincular);
public record AgregarCampoRequest(string Label, string? Valor);

// ----- Resumen / Completitud -----
public record ResumenMiCopropiedadDto(
    IdentidadDto Identidad,
    int CantidadUnidades,
    decimal CoeficientesTotalPct,
    int CantidadZonasComunes,
    int CantidadEquipos,
    int CantidadContratos,
    int CantidadMiembrosConsejo,
    int CompletitudPct,
    IReadOnlyDictionary<string, bool> SeccionesCompletas);

/// <summary>Guia de primeros pasos (Ola C, 2026-12-12): cuantas unidades, residentes vinculados a una unidad
/// y personas del equipo (usuarios que no son residentes, sin contar a quien consulta) tiene la copropiedad.</summary>
public record PrimerosPasosDto(int Unidades, int Residentes, int Equipo);

// ----- Finanzas (seccion 8) -----

/// <summary>Item del catalogo de monedas (ISO 4217).</summary>
public record MonedaDto(string Codigo, string Nombre, string Simbolo);

/// <summary>Parametros financieros de la copropiedad (consumidos por 2.6/2.7).</summary>
public record FinanzasParametrosDto(
    string Moneda,
    int DiaCorte,
    bool TasaMoraEsLegal,
    decimal? TasaMoraValor,
    int PeriodoGraciaDias,
    bool Configuradas,
    decimal TasaMoraMaximaLegal,   // maximo legal vigente para validar la tasa fija
    string? LinkPago = null);      // URL de pago en linea de la copropiedad

/// <summary>Guarda solo el link de pago en linea (recaudo) de la copropiedad.</summary>
public record ActualizarLinkPagoRequest(string? LinkPago);

/// <summary>Resumen financiero en tiempo real (se nutre de 2.6 Presupuesto y 2.7 Cartera).</summary>
public record ResumenFinancieroDto(
    decimal CuotaAdministracionVigente,
    decimal RecaudoMesPct,
    decimal PresupuestoAnualAprobado,
    decimal CarteraEnMora,
    bool HayPresupuestoVigente);

/// <summary>Vista completa de la seccion Finanzas: parametros + resumen.</summary>
public record FinanzasDto(
    FinanzasParametrosDto Parametros,
    ResumenFinancieroDto Resumen);

// ----- Bitacora de cambios (RN-06) -----
public record BitacoraEntradaDto(Guid Id, string Categoria, string Descripcion, string? Autor, DateTimeOffset Fecha);

public record ActualizarFinanzasRequest(
    string Moneda,
    int DiaCorte,
    bool TasaMoraEsLegal,
    decimal? TasaMoraValor,
    int PeriodoGraciaDias);

// ===== Configuracion avanzada de Finanzas (modulo 2.3 seccion 2 "Mas informacion") =====

public record CuentaBancariaDto(
    Guid Id,
    string NumeroCuenta,
    Propia.Domain.Enums.TipoCuentaBancaria TipoCuenta,
    string Banco,
    bool VerEnFactura,
    bool Cancelada,
    DateTimeOffset? FechaCancelacion);

public record CrearCuentaBancariaRequest(
    string NumeroCuenta,
    Propia.Domain.Enums.TipoCuentaBancaria TipoCuenta,
    string Banco,
    bool VerEnFactura);

public record ActualizarCuentaBancariaRequest(
    string NumeroCuenta,
    Propia.Domain.Enums.TipoCuentaBancaria TipoCuenta,
    string Banco,
    bool VerEnFactura,
    bool Cancelada);

public record ConfiguracionFinanzasDto(
    Propia.Domain.Enums.MultiploRedondeo MultiploRedondeo,
    Propia.Domain.Enums.MultiploRedondeo MultiploRedondeoCuotaExtra,
    Propia.Domain.Enums.MultiploRedondeo MultiploRedondeoProntoPago,
    string? ConsecutivoFactura,
    string? ConsecutivoRC,
    string? ConsecutivoNotaCredito,
    string? ConsecutivoPazYSalvo,
    string? ConsecutivoActaConsejo,
    string? ConsecutivoActaAsamblea,
    string? ConvenioRecaudo,
    string? Chartld,
    string? ComunicacionFactura,
    string? WenjoyCodigoRecaudo,
    Propia.Domain.Enums.TiposPagoPermitidos TiposPagoPermitidos,
    string? FormasDePago,
    decimal MinimoSaldoProntoPago,
    decimal MinimoSaldoCartera,
    string? CuentaContable,
    string? ZonaFacturacion,
    int? EstratoFacturacion);

public record ActualizarConfiguracionFinanzasRequest(
    Propia.Domain.Enums.MultiploRedondeo MultiploRedondeo,
    Propia.Domain.Enums.MultiploRedondeo MultiploRedondeoCuotaExtra,
    Propia.Domain.Enums.MultiploRedondeo MultiploRedondeoProntoPago,
    string? ConsecutivoFactura,
    string? ConsecutivoRC,
    string? ConsecutivoNotaCredito,
    string? ConsecutivoPazYSalvo,
    string? ConsecutivoActaConsejo,
    string? ConsecutivoActaAsamblea,
    string? ConvenioRecaudo,
    string? Chartld,
    string? ComunicacionFactura,
    string? WenjoyCodigoRecaudo,
    Propia.Domain.Enums.TiposPagoPermitidos TiposPagoPermitidos,
    string? FormasDePago,
    decimal MinimoSaldoProntoPago,
    decimal MinimoSaldoCartera,
    string? CuentaContable,
    string? ZonaFacturacion,
    int? EstratoFacturacion);

// ===========================================================================
// Ficha completa de zona comun (2.3 seccion 4, prototipo zonaDet)
// ===========================================================================

public record ZonaFacturaDto(
    Guid Id, string? Proveedor, Guid? ProveedorPersonaId, Guid? ProveedorEmpresaId, string? NumeroFactura,
    string? Concepto, decimal? Valor, DateOnly? Fecha,
    string? Observacion, Guid? DocumentoId, string? DocumentoNombre, string? DocumentoUrl);
public record ZonaDocumentoDto(Guid Id, string Nombre, string Url);
public record ZonaCampoDto(Guid Id, string Label, string? Valor);
public record ZonaContratoRefDto(Guid Id, string Nombre);

// El muro de novedades dejo de ser exclusivo de zonas: sus DTOs y su servicio viven en
// Propia.Application.Novedades y se consumen desde la ficha de zona y la de equipos.

/// <summary>Agregado que alimenta el modal de ficha completa de la zona comun.</summary>
public record ZonaFichaDto(
    ZonaComunDto Zona,
    string? ImagenUrl,
    string MantenimientoTipo,
    string? MantenimientoContrato,
    string MantenimientoFrecuencia,
    int? MantenimientoDiaMes,
    IReadOnlyList<ZonaFacturaDto> Facturas,
    IReadOnlyList<ZonaDocumentoDto> Documentos,
    IReadOnlyList<ZonaCampoDto> Campos,
    IReadOnlyList<VentanaDisponibilidadDto> Horarios,
    IReadOnlyList<ZonaContratoRefDto> ContratosDisponibles,
    string? CondicionesArchivoUrl = null,
    string? CondicionesArchivoNombre = null);

/// <summary>Archivo (PDF o imagen) de las condiciones de uso de una zona o activo reservable.</summary>
public record CondicionesArchivoDto(string Url, string Nombre);

/// <summary>Guarda la config de la ficha (imagen + mantenimiento + reservable + aforo).</summary>
public record GuardarZonaFichaRequest(
    string? ImagenUrl,
    string MantenimientoTipo,
    string? MantenimientoContrato,
    string MantenimientoFrecuencia,
    int? MantenimientoDiaMes,
    bool EsReservable,
    int? CapacidadPersonas,
    string? ReglasUso = null);

public record AgregarZonaFacturaRequest(
    string? Proveedor, Guid? ProveedorPersonaId, Guid? ProveedorEmpresaId, string? NumeroFactura,
    string? Concepto, decimal? Valor, DateOnly? Fecha, string? Observacion);
public record AgregarZonaCampoRequest(string Label, string? Valor);

// ===== Explorador de "Vistas del sistema" (modulo 2.3) =====
// La vista guarda SOLO su definicion (JSON opaco para el backend); los datos se recalculan en vivo.
public record VistaSistemaDto(Guid Id, string Nombre, int Orden, string Definicion);
public record GuardarVistaRequest(string Nombre, int Orden, string Definicion);
public record ReordenarVistasRequest(List<Guid> Ids);
