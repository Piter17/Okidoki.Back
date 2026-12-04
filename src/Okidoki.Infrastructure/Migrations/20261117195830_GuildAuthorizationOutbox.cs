using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Okidoki.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GuildAuthorizationOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE SEQUENCE [GuildAuthorizationSnapshotVersion] AS bigint START WITH 1 INCREMENT BY 1");
            migrationBuilder.CreateTable(
                name: "GuildAuthorizationOutbox",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GuildId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuildAuthorizationOutbox", x => x.Id);
                });

            migrationBuilder.Sql("""
                INSERT INTO [GuildAuthorizationOutbox] ([GuildId], [CreatedAtUtc])
                SELECT [Id], SYSUTCDATETIME() FROM [Guilds]
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuildAuthorizationOutbox");
            migrationBuilder.Sql("DROP SEQUENCE [GuildAuthorizationSnapshotVersion]");
        }
    }
}
