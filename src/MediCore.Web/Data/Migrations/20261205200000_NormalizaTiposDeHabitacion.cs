using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediCore.Web.Data.Migrations
{
    /// <summary>
    /// T-49: los tipos de habitación pasan de ser un texto repetido en cada fila de Habitaciones (con una lista fija en el código) a ser
    /// una TABLA propia, TiposHabitacion, a la que Habitaciones apunta con una llave foránea (normalización).
    /// Escrita a mano en lugar de generada porque EF, por sí solo, borraría la columna vieja sin copiar los datos: aquí se crean los tres
    /// tipos de siempre y cada habitación existente conserva el suyo.
    /// </summary>
    public partial class NormalizaTiposDeHabitacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. La tabla nueva, con su nombre único.
            migrationBuilder.CreateTable(
                name: "TiposHabitacion",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nombre = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Activo = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TiposHabitacion", x => x.Id);
                    table.CheckConstraint("CK_TiposHabitacion_Nombre_NoVacio", "LEN([Nombre]) > 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TiposHabitacion_Nombre",
                table: "TiposHabitacion",
                column: "Nombre",
                unique: true);

            // 2. Los tres tipos que ya existían como texto fijo (decisión T-36).
            migrationBuilder.Sql(
                "INSERT INTO [TiposHabitacion] ([Nombre], [Activo]) VALUES (N'General', 1), (N'Individual', 1), (N'Cuidados intensivos', 1);");

            // 3. La columna nueva en Habitaciones. Por ahora admite nulos, para poder llenarla antes de volverla obligatoria.
            migrationBuilder.AddColumn<int>(
                name: "TipoHabitacionId",
                table: "Habitaciones",
                type: "int",
                nullable: true);

            // 4. Cada habitación conserva su tipo: se busca el tipo nuevo que corresponde al texto viejo
            //    ("CuidadosIntensivos" se escribía todo junto; el nombre nuevo lleva espacio).
            migrationBuilder.Sql(
                @"UPDATE h
                  SET h.[TipoHabitacionId] = t.[Id]
                  FROM [Habitaciones] AS h
                  INNER JOIN [TiposHabitacion] AS t
                      ON t.[Nombre] = CASE h.[Tipo] WHEN N'CuidadosIntensivos' THEN N'Cuidados intensivos' ELSE h.[Tipo] END;");

            // Red de seguridad: la restricción CK_Habitaciones_Tipo ya impedía otros valores, así que no debería quedar ninguna sin tipo.
            // Si alguna quedara, se le pone "General" para que el paso siguiente (volver la columna obligatoria) no falle.
            migrationBuilder.Sql(
                @"UPDATE [Habitaciones]
                  SET [TipoHabitacionId] = (SELECT [Id] FROM [TiposHabitacion] WHERE [Nombre] = N'General')
                  WHERE [TipoHabitacionId] IS NULL;");

            // 5. Con todos los datos copiados, la columna pasa a ser obligatoria.
            migrationBuilder.AlterColumn<int>(
                name: "TipoHabitacionId",
                table: "Habitaciones",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            // 6. Ya no hace falta el texto viejo ni su restricción.
            migrationBuilder.DropCheckConstraint(
                name: "CK_Habitaciones_Tipo",
                table: "Habitaciones");

            migrationBuilder.DropColumn(
                name: "Tipo",
                table: "Habitaciones");

            // 7. El índice y la relación (llave foránea) con la tabla nueva.
            migrationBuilder.CreateIndex(
                name: "IX_Habitaciones_TipoHabitacionId",
                table: "Habitaciones",
                column: "TipoHabitacionId");

            migrationBuilder.AddForeignKey(
                name: "FK_Habitaciones_TiposHabitacion_TipoHabitacionId",
                table: "Habitaciones",
                column: "TipoHabitacionId",
                principalTable: "TiposHabitacion",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Habitaciones_TiposHabitacion_TipoHabitacionId",
                table: "Habitaciones");

            migrationBuilder.DropIndex(
                name: "IX_Habitaciones_TipoHabitacionId",
                table: "Habitaciones");

            migrationBuilder.AddColumn<string>(
                name: "Tipo",
                table: "Habitaciones",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            // La versión anterior solo conocía tres tipos: cualquier tipo creado después se convierte en "General" al volver atrás.
            migrationBuilder.Sql(
                @"UPDATE h
                  SET h.[Tipo] = CASE t.[Nombre]
                                     WHEN N'Individual' THEN N'Individual'
                                     WHEN N'Cuidados intensivos' THEN N'CuidadosIntensivos'
                                     ELSE N'General'
                                 END
                  FROM [Habitaciones] AS h
                  INNER JOIN [TiposHabitacion] AS t ON t.[Id] = h.[TipoHabitacionId];");

            migrationBuilder.AlterColumn<string>(
                name: "Tipo",
                table: "Habitaciones",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(30)",
                oldMaxLength: 30,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Habitaciones_Tipo",
                table: "Habitaciones",
                sql: "[Tipo] IN ('General', 'Individual', 'CuidadosIntensivos')");

            migrationBuilder.DropColumn(
                name: "TipoHabitacionId",
                table: "Habitaciones");

            migrationBuilder.DropTable(
                name: "TiposHabitacion");
        }
    }
}
