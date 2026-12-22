using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Integraciones con otros sistemas (Paty Studio, Ola 5): conexion, bitacora, dominios autorizados y pagos por confirmar.
    /// </summary>
    public partial class AddIntegraciones : Migration
    {
        private static readonly string[] Tablas = { "integraciones", "integracion_ejecuciones", "integracion_dominios", "pagos_por_confirmar" };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "integracion_id",
                table: "paty_mensajes",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "integracion_dominios",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    dominio = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    autorizado_por_usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integracion_dominios", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "integraciones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    caso = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    sistema = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    metodo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    auth_tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    auth_cabecera = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    secreto_cifrado = table.Column<string>(type: "text", nullable: true),
                    mapeo_json = table.Column<string>(type: "text", nullable: false),
                    ruta_datos = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    frecuencia_minutos = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    creada_por_usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversacion_id = table.Column<Guid>(type: "uuid", nullable: true),
                    probada_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    prueba_json = table.Column<string>(type: "text", nullable: true),
                    solicitada_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    solicitada_por_usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                    aprobada_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    aprobada_por_usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                    activada_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultima_ejecucion_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    proxima_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    fallos_seguidos = table.Column<int>(type: "integer", nullable: false),
                    motivo_estado = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integraciones", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "integracion_ejecuciones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    integracion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    es_prueba = table.Column<bool>(type: "boolean", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    registros = table.Column<int>(type: "integer", nullable: false),
                    correctos = table.Column<int>(type: "integer", nullable: false),
                    detalle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    duracion_ms = table.Column<int>(type: "integer", nullable: false),
                    entidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                    intentos = table.Column<int>(type: "integer", nullable: false),
                    proximo_intento_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integracion_ejecuciones", x => x.id);
                    table.ForeignKey(
                        name: "FK_integracion_ejecuciones_integraciones_integracion_id",
                        column: x => x.integracion_id,
                        principalTable: "integraciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pagos_por_confirmar",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    integracion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clave_externa = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    valor = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    unidad_privada_id = table.Column<Guid>(type: "uuid", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    resuelto_por_usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resuelto_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pagos_por_confirmar", x => x.id);
                    table.ForeignKey(
                        name: "FK_pagos_por_confirmar_integraciones_integracion_id",
                        column: x => x.integracion_id,
                        principalTable: "integraciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pagos_por_confirmar_unidades_privadas_unidad_privada_id",
                        column: x => x.unidad_privada_id,
                        principalTable: "unidades_privadas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_integracion_dominios_tenant_id_dominio",
                table: "integracion_dominios",
                columns: new[] { "tenant_id", "dominio" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integracion_ejecuciones_integracion_id_created_at",
                table: "integracion_ejecuciones",
                columns: new[] { "integracion_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_integracion_ejecuciones_integracion_id_entidad_id",
                table: "integracion_ejecuciones",
                columns: new[] { "integracion_id", "entidad_id" },
                unique: true,
                filter: "entidad_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_integraciones_tenant_id_estado",
                table: "integraciones",
                columns: new[] { "tenant_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_pagos_por_confirmar_integracion_id_clave_externa",
                table: "pagos_por_confirmar",
                columns: new[] { "integracion_id", "clave_externa" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pagos_por_confirmar_tenant_id_estado",
                table: "pagos_por_confirmar",
                columns: new[] { "tenant_id", "estado" });

            migrationBuilder.CreateIndex(
                name: "IX_pagos_por_confirmar_unidad_privada_id",
                table: "pagos_por_confirmar",
                column: "unidad_privada_id");

            foreach (var tabla in Tablas)
            {
                migrationBuilder.Sql($"ALTER TABLE {tabla} ENABLE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($"ALTER TABLE {tabla} FORCE ROW LEVEL SECURITY;");
                migrationBuilder.Sql($@"
CREATE POLICY tenant_isolation ON {tabla}
    USING (tenant_id = current_tenant_id())
    WITH CHECK (tenant_id = current_tenant_id());");
                migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON {tabla} TO propia_app;");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "integracion_dominios");

            migrationBuilder.DropTable(
                name: "integracion_ejecuciones");

            migrationBuilder.DropTable(
                name: "pagos_por_confirmar");

            migrationBuilder.DropTable(
                name: "integraciones");

            migrationBuilder.DropColumn(
                name: "integracion_id",
                table: "paty_mensajes");
        }
    }
}
