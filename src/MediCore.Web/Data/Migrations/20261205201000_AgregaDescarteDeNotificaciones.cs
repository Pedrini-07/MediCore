using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Web.Data.Migrations
{
    /// <summary>
    /// T-49: las notificaciones se pueden descartar (baja lógica). Las que ya existen quedan como no descartadas.
    /// </summary>
    public partial class AgregaDescarteDeNotificaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Descartada",
                table: "Notificaciones",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Descartada",
                table: "Notificaciones");
        }
    }
}
