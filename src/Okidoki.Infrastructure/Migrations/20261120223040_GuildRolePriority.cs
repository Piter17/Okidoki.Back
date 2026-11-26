using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Okidoki.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GuildRolePriority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Priority",
                table: "GuildRoles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                WITH [RankedRoles] AS (
                    SELECT [Id], ROW_NUMBER() OVER (PARTITION BY [GuildId] ORDER BY [Id]) AS [Rank]
                    FROM [GuildRoles]
                    WHERE [IsEveryone] = 0
                )
                UPDATE role
                SET [Priority] = CONVERT(int, ranked.[Rank])
                FROM [GuildRoles] AS role
                INNER JOIN [RankedRoles] AS ranked ON ranked.[Id] = role.[Id];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Priority",
                table: "GuildRoles");
        }
    }
}
