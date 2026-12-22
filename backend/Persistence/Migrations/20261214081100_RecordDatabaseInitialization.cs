using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dashop.Api.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261214081100_RecordDatabaseInitialization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "database_initialization",
            columns: table => new
            {
                id = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false, collation: "utf8mb4_0900_ai_ci")
                    .Annotation("MySql:CharSet", "utf8mb4"),
                completed_at = table.Column<DateTime>(type: "datetime(6)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_database_initialization", x => x.id);
            })
            .Annotation("MySql:CharSet", "utf8mb4")
            .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "database_initialization");
    }
}
