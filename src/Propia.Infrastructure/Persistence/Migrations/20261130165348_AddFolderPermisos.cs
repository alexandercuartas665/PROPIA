using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFolderPermisos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "folder_permisos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    folder_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rol_id = table.Column<Guid>(type: "uuid", nullable: true),
                    persona_id = table.Column<Guid>(type: "uuid", nullable: true),
                    nivel = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_folder_permisos", x => x.id);
                    table.CheckConstraint("ck_folder_permisos_rol_o_persona", "(rol_id IS NULL) <> (persona_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_folder_permisos_folders_folder_id",
                        column: x => x.folder_id,
                        principalTable: "folders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_folder_permisos_personas_persona_id",
                        column: x => x.persona_id,
                        principalTable: "personas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_folder_permisos_roles_copropiedad_rol_id",
                        column: x => x.rol_id,
                        principalTable: "roles_copropiedad",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_folder_permisos_folder_id",
                table: "folder_permisos",
                column: "folder_id");

            migrationBuilder.CreateIndex(
                name: "IX_folder_permisos_persona_id",
                table: "folder_permisos",
                column: "persona_id");

            migrationBuilder.CreateIndex(
                name: "IX_folder_permisos_rol_id",
                table: "folder_permisos",
                column: "rol_id");

            migrationBuilder.CreateIndex(
                name: "IX_folder_permisos_tenant_id_folder_id_persona_id",
                table: "folder_permisos",
                columns: new[] { "tenant_id", "folder_id", "persona_id" },
                unique: true,
                filter: "persona_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_folder_permisos_tenant_id_folder_id_rol_id",
                table: "folder_permisos",
                columns: new[] { "tenant_id", "folder_id", "rol_id" },
                unique: true,
                filter: "rol_id IS NOT NULL");

            // RLS (regla multi-tenant): tabla nueva con tenant_id -> ENABLE + FORCE + policy + GRANT a propia_app.
            migrationBuilder.Sql("ALTER TABLE folder_permisos ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE folder_permisos FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY tenant_isolation ON folder_permisos
    USING (tenant_id = current_tenant_id())
    WITH CHECK (tenant_id = current_tenant_id());");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON folder_permisos TO propia_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "folder_permisos");
        }
    }
}
