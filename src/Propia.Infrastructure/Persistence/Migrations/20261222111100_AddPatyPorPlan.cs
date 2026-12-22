using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Propia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <summary>Paty por plan y por copropiedad, con tope mensual de tokens. Los planes que ya existen quedan con Paty incluida.</summary>
    public partial class AddPatyPorPlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "acceso_paty",
                table: "tenants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "incluye_paty",
                table: "planes",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<long>(
                name: "limite_tokens_paty_mensual",
                table: "planes",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "acceso_paty",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "incluye_paty",
                table: "planes");

            migrationBuilder.DropColumn(
                name: "limite_tokens_paty_mensual",
                table: "planes");
        }
    }
}
