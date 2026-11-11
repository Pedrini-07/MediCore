using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AgregaPacientes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Pacientes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nombre = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Apellidos = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FechaNacimiento = table.Column<DateOnly>(type: "date", nullable: false),
                    Telefono = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Correo = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Activo = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pacientes", x => x.Id);
                    table.CheckConstraint("CK_Pacientes_Apellidos_NoVacio", "LEN([Apellidos]) > 0");
                    table.CheckConstraint("CK_Pacientes_FechaNacimiento_Minima", "[FechaNacimiento] >= '1900-01-01'");
                    table.CheckConstraint("CK_Pacientes_Nombre_NoVacio", "LEN([Nombre]) > 0");
                    table.CheckConstraint("CK_Pacientes_Telefono_NoVacio", "LEN([Telefono]) > 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Pacientes_Apellidos_Nombre",
                table: "Pacientes",
                columns: new[] { "Apellidos", "Nombre" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Pacientes");
        }
    }
}
