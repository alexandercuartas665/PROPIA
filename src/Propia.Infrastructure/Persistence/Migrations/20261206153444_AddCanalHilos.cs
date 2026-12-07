using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCanalHilos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ultimo_resumen_at",
                table: "canales",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "canal_lecturas_hilo",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    canal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    miembro_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hilo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ultima_lectura_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_canal_lecturas_hilo", x => x.id);
                    table.ForeignKey(
                        name: "FK_canal_lecturas_hilo_canal_miembros_miembro_id",
                        column: x => x.miembro_id,
                        principalTable: "canal_miembros",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_canal_lecturas_hilo_miembro_id_hilo",
                table: "canal_lecturas_hilo",
                columns: new[] { "miembro_id", "hilo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_canal_lecturas_hilo_tenant_id_canal_id",
                table: "canal_lecturas_hilo",
                columns: new[] { "tenant_id", "canal_id" });

            // RLS (TenantEntity): FORCE para que tambien el owner respete la policy; propia_app solo ve su copropiedad.
            migrationBuilder.Sql("ALTER TABLE canal_lecturas_hilo ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE canal_lecturas_hilo FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql(@"
CREATE POLICY tenant_isolation ON canal_lecturas_hilo
    USING (tenant_id = current_tenant_id())
    WITH CHECK (tenant_id = current_tenant_id());");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON canal_lecturas_hilo TO propia_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "canal_lecturas_hilo");

            migrationBuilder.DropColumn(
                name: "ultimo_resumen_at",
                table: "canales");
        }
    }
}
