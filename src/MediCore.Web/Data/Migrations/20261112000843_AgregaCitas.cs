using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AgregaCitas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Citas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PacienteId = table.Column<int>(type: "int", nullable: false),
                    MedicoId = table.Column<int>(type: "int", nullable: false),
                    Inicio = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    Fin = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    Estado = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreadaPorId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Citas", x => x.Id);
                    table.CheckConstraint("CK_Citas_Estado", "[Estado] IN ('Programada', 'Cancelada', 'Atendida')");
                    table.CheckConstraint("CK_Citas_Fin_Mayor", "[Fin] > [Inicio]");
                    table.ForeignKey(
                        name: "FK_Citas_AspNetUsers_CreadaPorId",
                        column: x => x.CreadaPorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Citas_Medicos_MedicoId",
                        column: x => x.MedicoId,
                        principalTable: "Medicos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Citas_Pacientes_PacienteId",
                        column: x => x.PacienteId,
                        principalTable: "Pacientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Citas_CreadaPorId",
                table: "Citas",
                column: "CreadaPorId");

            migrationBuilder.CreateIndex(
                name: "IX_Citas_PacienteId_Inicio",
                table: "Citas",
                columns: new[] { "PacienteId", "Inicio" });

            migrationBuilder.CreateIndex(
                name: "UX_Citas_MedicoId_Inicio_Programada",
                table: "Citas",
                columns: new[] { "MedicoId", "Inicio" },
                unique: true,
                filter: "[Estado] = 'Programada'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Citas");
        }
    }
}
