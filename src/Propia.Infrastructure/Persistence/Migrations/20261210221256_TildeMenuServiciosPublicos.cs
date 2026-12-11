using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Solo DATOS (sin cambios de esquema): el nombre "Servicios Publicos" del menu se escribio sin tilde en el editor
    /// de menu del Super Admin (menu_overrides, tabla global sin RLS). Cambia solo esa palabra y solo si sigue sin
    /// tilde; si el Super Admin le puso otro nombre no se toca. Idempotente.
    /// </summary>
    public partial class TildeMenuServiciosPublicos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE menu_overrides
SET label = replace(replace(label, 'Publicos', U&'P\00fablicos'), 'publicos', U&'p\00fablicos'), updated_at = now()
WHERE node_key = 'fin-servicios' AND label ILIKE '%publicos%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE menu_overrides
SET label = replace(replace(label, U&'P\00fablicos', 'Publicos'), U&'p\00fablicos', 'publicos'), updated_at = now()
WHERE node_key = 'fin-servicios';");
        }
    }
}
