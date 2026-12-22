using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Paty Studio, Ola 4: widgets de datos (una tabla nueva con RLS; guarda la consulta, nunca los datos) y el enlace desde el mensaje que los creo. Aditiva.
    /// </summary>
    public partial class AddPatyWidgets : Migration
    {
        private static readonly string[] Tablas = { "paty_widgets" };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "widget_id",
                table: "paty_mensajes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "widget_version",
                table: "paty_mensajes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "paty_widgets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversacion_id = table.Column<Guid>(type: "uuid", nullable: true),
                    titulo = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    tool = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    parametros_json = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    vista = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    versiones_json = table.Column<string>(type: "text", nullable: false),
                    fijado = table.Column<bool>(type: "boolean", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paty_widgets", x => x.id);
                    table.ForeignKey(
                        name: "FK_paty_widgets_paty_conversaciones_conversacion_id",
                        column: x => x.conversacion_id,
                        principalTable: "paty_conversaciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_paty_widgets_conversacion_id",
                table: "paty_widgets",
                column: "conversacion_id");

            migrationBuilder.CreateIndex(
                name: "IX_paty_widgets_tenant_id_usuario_id_fijado",
                table: "paty_widgets",
                columns: new[] { "tenant_id", "usuario_id", "fijado" });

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
                name: "paty_widgets");

            migrationBuilder.DropColumn(
                name: "widget_id",
                table: "paty_mensajes");

            migrationBuilder.DropColumn(
                name: "widget_version",
                table: "paty_mensajes");
        }
    }
}
