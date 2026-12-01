using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AgregaFarmacia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Medicamentos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nombre = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    StockMinimo = table.Column<int>(type: "int", nullable: false),
                    Activo = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Medicamentos", x => x.Id);
                    table.CheckConstraint("CK_Medicamentos_Nombre_NoVacio", "LEN([Nombre]) > 0");
                    table.CheckConstraint("CK_Medicamentos_StockMinimo", "[StockMinimo] >= 0 AND [StockMinimo] <= 1000000");
                });

            migrationBuilder.CreateTable(
                name: "Lotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MedicamentoId = table.Column<int>(type: "int", nullable: false),
                    NumeroLote = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    FechaCaducidad = table.Column<DateOnly>(type: "date", nullable: false),
                    CantidadInicial = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lotes", x => x.Id);
                    table.CheckConstraint("CK_Lotes_CantidadInicial", "[CantidadInicial] > 0 AND [CantidadInicial] <= 1000000");
                    table.CheckConstraint("CK_Lotes_NumeroLote_NoVacio", "LEN([NumeroLote]) > 0");
                    table.ForeignKey(
                        name: "FK_Lotes_Medicamentos_MedicamentoId",
                        column: x => x.MedicamentoId,
                        principalTable: "Medicamentos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MovimientosInventario",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoteId = table.Column<int>(type: "int", nullable: false),
                    Tipo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Cantidad = table.Column<int>(type: "int", nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UsuarioId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Observacion = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovimientosInventario", x => x.Id);
                    table.CheckConstraint("CK_Movimientos_Ajuste_Con_Motivo", "[Tipo] <> 'Ajuste' OR ([Observacion] IS NOT NULL AND LEN([Observacion]) > 0)");
                    table.CheckConstraint("CK_Movimientos_Cantidad_Maxima", "[Cantidad] >= -1000000 AND [Cantidad] <= 1000000");
                    table.CheckConstraint("CK_Movimientos_Cantidad_Signo", "([Tipo] = 'Entrada' AND [Cantidad] > 0) OR ([Tipo] = 'Salida' AND [Cantidad] < 0) OR ([Tipo] = 'Ajuste' AND [Cantidad] <> 0)");
                    table.CheckConstraint("CK_Movimientos_Tipo", "[Tipo] IN ('Entrada', 'Salida', 'Ajuste')");
                    table.ForeignKey(
                        name: "FK_MovimientosInventario_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MovimientosInventario_Lotes_LoteId",
                        column: x => x.LoteId,
                        principalTable: "Lotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Lotes_Medicamento_Numero",
                table: "Lotes",
                columns: new[] { "MedicamentoId", "NumeroLote" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Medicamentos_Nombre",
                table: "Medicamentos",
                column: "Nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosInventario_LoteId_Fecha",
                table: "MovimientosInventario",
                columns: new[] { "LoteId", "Fecha" })
                .Annotation("SqlServer:Include", new[] { "Cantidad" });

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosInventario_UsuarioId",
                table: "MovimientosInventario",
                column: "UsuarioId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MovimientosInventario");

            migrationBuilder.DropTable(
                name: "Lotes");

            migrationBuilder.DropTable(
                name: "Medicamentos");
        }
    }
}
