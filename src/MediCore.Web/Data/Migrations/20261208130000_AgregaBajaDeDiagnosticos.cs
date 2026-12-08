using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Web.Data.Migrations
{
    /// <summary>
    /// T-51: los diagnósticos se pueden retirar (baja lógica). Los que ya existen quedan activos.
    /// Al deshacerla se pierde la marca de "retirado": los diagnósticos retirados volverían a verse como cualquier otro.
    /// </summary>
    public partial class AgregaBajaDeDiagnosticos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Activo",
                table: "Diagnosticos",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Activo",
                table: "Diagnosticos");
        }
    }
}
