using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>Ola 5 de Expedientes: enlaces publicos de un expediente (tabla nueva con RLS FORCE).</summary>
    public partial class AddExpedienteEnlaces : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "expediente_enlaces",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    folder_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vence_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    anulado_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    accesos = table.Column<int>(type: "integer", nullable: false),
                    ultimo_acceso_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archivos_recibidos = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_expediente_enlaces", x => x.id);
                    table.ForeignKey(
                        name: "FK_expediente_enlaces_folders_folder_id",
                        column: x => x.folder_id,
                        principalTable: "folders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_expediente_enlaces_folder_id",
                table: "expediente_enlaces",
                column: "folder_id");

            migrationBuilder.CreateIndex(
                name: "IX_expediente_enlaces_tenant_id_folder_id",
                table: "expediente_enlaces",
                columns: new[] { "tenant_id", "folder_id" });

            migrationBuilder.CreateIndex(
                name: "IX_expediente_enlaces_token",
                table: "expediente_enlaces",
                column: "token",
                unique: true);

            // RLS (regla multi-tenant): tabla nueva con tenant_id -> ENABLE + FORCE + policy + GRANT a propia_app.
            migrationBuilder.Sql("ALTER TABLE expediente_enlaces ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE expediente_enlaces FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY tenant_isolation ON expediente_enlaces
    USING (tenant_id = current_tenant_id())
    WITH CHECK (tenant_id = current_tenant_id());");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON expediente_enlaces TO propia_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "expediente_enlaces");
        }
    }
}
