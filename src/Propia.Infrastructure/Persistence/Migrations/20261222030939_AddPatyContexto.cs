using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Paty Studio, Ola 2: memoria del usuario y documentos adjuntos (dos tablas nuevas con RLS) y, en la conversacion, su
    /// modo (preguntar / actuar) y las tools que el usuario apago. Aditiva.
    /// </summary>
    public partial class AddPatyContexto : Migration
    {
        private static readonly string[] Tablas = { "paty_memoria", "paty_adjuntos" };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "modo",
                table: "paty_conversaciones",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tools_apagadas_json",
                table: "paty_conversaciones",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "paty_adjuntos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    nombre = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    folder_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                    texto = table.Column<string>(type: "text", nullable: true),
                    caracteres = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paty_adjuntos", x => x.id);
                    table.ForeignKey(
                        name: "FK_paty_adjuntos_paty_conversaciones_conversacion_id",
                        column: x => x.conversacion_id,
                        principalTable: "paty_conversaciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "paty_memoria",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    texto = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paty_memoria", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_paty_adjuntos_conversacion_id",
                table: "paty_adjuntos",
                column: "conversacion_id");

            migrationBuilder.CreateIndex(
                name: "IX_paty_memoria_tenant_id_usuario_id",
                table: "paty_memoria",
                columns: new[] { "tenant_id", "usuario_id" });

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
                name: "paty_adjuntos");

            migrationBuilder.DropTable(
                name: "paty_memoria");

            migrationBuilder.DropColumn(
                name: "modo",
                table: "paty_conversaciones");

            migrationBuilder.DropColumn(
                name: "tools_apagadas_json",
                table: "paty_conversaciones");
        }
    }
}
