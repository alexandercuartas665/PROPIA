using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExpedientesPorOrigen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "es_expediente_raiz",
                table: "folders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "origen_id",
                table: "folders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen_tipo",
                table: "folders",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "rol_vista",
                table: "folders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sistema",
                table: "folders",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subido_por_nombre",
                table: "folder_documento_versiones",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "folder_plantilla_subcarpetas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sistema = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    rol_vista = table.Column<int>(type: "integer", nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_folder_plantilla_subcarpetas", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_folders_tenant_id_origen_tipo_origen_id",
                table: "folders",
                columns: new[] { "tenant_id", "origen_tipo", "origen_id" },
                unique: true,
                filter: "origen_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_folder_plantilla_subcarpetas_tenant_id_sistema_orden",
                table: "folder_plantilla_subcarpetas",
                columns: new[] { "tenant_id", "sistema", "orden" });

            // RLS (regla multi-tenant): tabla nueva con tenant_id -> ENABLE + FORCE + policy + GRANT a propia_app.
            migrationBuilder.Sql("ALTER TABLE folder_plantilla_subcarpetas ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE folder_plantilla_subcarpetas FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY tenant_isolation ON folder_plantilla_subcarpetas
    USING (tenant_id = current_tenant_id())
    WITH CHECK (tenant_id = current_tenant_id());");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON folder_plantilla_subcarpetas TO propia_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "folder_plantilla_subcarpetas");

            migrationBuilder.DropIndex(
                name: "IX_folders_tenant_id_origen_tipo_origen_id",
                table: "folders");

            migrationBuilder.DropColumn(
                name: "es_expediente_raiz",
                table: "folders");

            migrationBuilder.DropColumn(
                name: "origen_id",
                table: "folders");

            migrationBuilder.DropColumn(
                name: "origen_tipo",
                table: "folders");

            migrationBuilder.DropColumn(
                name: "rol_vista",
                table: "folders");

            migrationBuilder.DropColumn(
                name: "sistema",
                table: "folders");

            migrationBuilder.DropColumn(
                name: "subido_por_nombre",
                table: "folder_documento_versiones");
        }
    }
}
