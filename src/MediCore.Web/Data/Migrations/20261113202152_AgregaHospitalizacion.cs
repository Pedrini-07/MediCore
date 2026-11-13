using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AgregaHospitalizacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Habitaciones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Codigo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Tipo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Activa = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Habitaciones", x => x.Id);
                    table.CheckConstraint("CK_Habitaciones_Codigo_NoVacio", "LEN([Codigo]) > 0");
                    table.CheckConstraint("CK_Habitaciones_Tipo", "[Tipo] IN ('General', 'Individual', 'CuidadosIntensivos')");
                });

            migrationBuilder.CreateTable(
                name: "Camas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    HabitacionId = table.Column<int>(type: "int", nullable: false),
                    Codigo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Activa = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Camas", x => x.Id);
                    table.CheckConstraint("CK_Camas_Codigo_NoVacio", "LEN([Codigo]) > 0");
                    table.ForeignKey(
                        name: "FK_Camas_Habitaciones_HabitacionId",
                        column: x => x.HabitacionId,
                        principalTable: "Habitaciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Hospitalizaciones",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PacienteId = table.Column<int>(type: "int", nullable: false),
                    CamaId = table.Column<int>(type: "int", nullable: false),
                    FechaIngreso = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    FechaEgreso = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Hospitalizaciones", x => x.Id);
                    table.CheckConstraint("CK_Hospitalizaciones_Egreso_Despues_Ingreso", "[FechaEgreso] IS NULL OR [FechaEgreso] >= [FechaIngreso]");
                    table.ForeignKey(
                        name: "FK_Hospitalizaciones_Camas_CamaId",
                        column: x => x.CamaId,
                        principalTable: "Camas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Hospitalizaciones_Pacientes_PacienteId",
                        column: x => x.PacienteId,
                        principalTable: "Pacientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Camas_HabitacionId_Codigo",
                table: "Camas",
                columns: new[] { "HabitacionId", "Codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Habitaciones_Codigo",
                table: "Habitaciones",
                column: "Codigo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Hospitalizaciones_CamaId_Activa",
                table: "Hospitalizaciones",
                column: "CamaId",
                unique: true,
                filter: "[FechaEgreso] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Hospitalizaciones_PacienteId_Activa",
                table: "Hospitalizaciones",
                column: "PacienteId",
                unique: true,
                filter: "[FechaEgreso] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Hospitalizaciones");

            migrationBuilder.DropTable(
                name: "Camas");

            migrationBuilder.DropTable(
                name: "Habitaciones");
        }
    }
}
