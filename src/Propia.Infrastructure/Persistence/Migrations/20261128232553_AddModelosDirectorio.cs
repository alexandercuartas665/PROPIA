using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddModelosDirectorio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "modelo_carpeta_id",
                table: "folders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "modelos_directorio",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    es_por_defecto = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_modelos_directorio", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "modelo_directorio_carpetas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    modelo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    sistema = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    es_plantilla_registro = table.Column<bool>(type: "boolean", nullable: false),
                    rol_vista = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_modelo_directorio_carpetas", x => x.id);
                    table.ForeignKey(
                        name: "FK_modelo_directorio_carpetas_modelos_directorio_modelo_id",
                        column: x => x.modelo_id,
                        principalTable: "modelos_directorio",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "modelo_directorio_campos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    carpeta_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    tipo = table.Column<int>(type: "integer", nullable: false),
                    opciones = table.Column<string>(type: "text", nullable: true),
                    descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    obligatorio = table.Column<bool>(type: "boolean", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    decimales = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_modelo_directorio_campos", x => x.id);
                    table.ForeignKey(
                        name: "FK_modelo_directorio_campos_modelo_directorio_carpetas_carpeta~",
                        column: x => x.carpeta_id,
                        principalTable: "modelo_directorio_carpetas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "modelo_directorio_documentos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    carpeta_id = table.Column<Guid>(type: "uuid", nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    obligatorio = table.Column<bool>(type: "boolean", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_modelo_directorio_documentos", x => x.id);
                    table.ForeignKey(
                        name: "FK_modelo_directorio_documentos_modelo_directorio_carpetas_car~",
                        column: x => x.carpeta_id,
                        principalTable: "modelo_directorio_carpetas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_modelo_directorio_campos_carpeta_id_orden",
                table: "modelo_directorio_campos",
                columns: new[] { "carpeta_id", "orden" });

            migrationBuilder.CreateIndex(
                name: "IX_modelo_directorio_carpetas_modelo_id_parent_id_orden",
                table: "modelo_directorio_carpetas",
                columns: new[] { "modelo_id", "parent_id", "orden" });

            migrationBuilder.CreateIndex(
                name: "IX_modelo_directorio_documentos_carpeta_id_orden",
                table: "modelo_directorio_documentos",
                columns: new[] { "carpeta_id", "orden" });

            migrationBuilder.CreateIndex(
                name: "IX_modelos_directorio_nombre",
                table: "modelos_directorio",
                column: "nombre",
                unique: true);

            // Tablas GLOBALES (sin tenant_id, sin RLS, como catalogo_opciones): el runtime (propia_app) las lee al sembrar
            // la estructura de una copropiedad y la consola A&D las edita.
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON modelos_directorio TO propia_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON modelo_directorio_carpetas TO propia_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON modelo_directorio_campos TO propia_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON modelo_directorio_documentos TO propia_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "modelo_directorio_campos");

            migrationBuilder.DropTable(
                name: "modelo_directorio_documentos");

            migrationBuilder.DropTable(
                name: "modelo_directorio_carpetas");

            migrationBuilder.DropTable(
                name: "modelos_directorio");

            migrationBuilder.DropColumn(
                name: "modelo_carpeta_id",
                table: "folders");
        }
    }
}
