using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Paty Studio, Ola 3: documentos que redacta la asistente y sus versiones (dos tablas nuevas con RLS) y el enlace desde el mensaje que los creo. Aditiva.
    /// </summary>
    public partial class AddPatyDocumentos : Migration
    {
        private static readonly string[] Tablas = { "paty_documentos", "paty_documento_versiones" };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "documento_id",
                table: "paty_mensajes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "documento_version",
                table: "paty_mensajes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "paty_documentos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    titulo = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    accion_version = table.Column<int>(type: "integer", nullable: true),
                    accion_texto = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    accion_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paty_documentos", x => x.id);
                    table.ForeignKey(
                        name: "FK_paty_documentos_paty_conversaciones_conversacion_id",
                        column: x => x.conversacion_id,
                        principalTable: "paty_conversaciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "paty_documento_versiones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                    n = table.Column<int>(type: "integer", nullable: false),
                    html = table.Column<string>(type: "text", nullable: false),
                    nota = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    autor_es_usuario = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paty_documento_versiones", x => x.id);
                    table.ForeignKey(
                        name: "FK_paty_documento_versiones_paty_documentos_documento_id",
                        column: x => x.documento_id,
                        principalTable: "paty_documentos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_paty_documento_versiones_documento_id_n",
                table: "paty_documento_versiones",
                columns: new[] { "documento_id", "n" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_paty_documentos_conversacion_id",
                table: "paty_documentos",
                column: "conversacion_id");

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
                name: "paty_documento_versiones");

            migrationBuilder.DropTable(
                name: "paty_documentos");

            migrationBuilder.DropColumn(
                name: "documento_id",
                table: "paty_mensajes");

            migrationBuilder.DropColumn(
                name: "documento_version",
                table: "paty_mensajes");
        }
    }
}
