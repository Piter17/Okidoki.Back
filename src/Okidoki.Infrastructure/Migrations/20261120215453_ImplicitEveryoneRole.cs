using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Okidoki.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ImplicitEveryoneRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1
                    FROM [Guilds] AS g
                    LEFT JOIN [GuildRoles] AS r ON r.[GuildId] = g.[Id]
                        AND r.[Name] COLLATE Latin1_General_100_BIN2 = N'everyone'
                        AND DATALENGTH(r.[Name]) = DATALENGTH(N'everyone')
                    GROUP BY g.[Id]
                    HAVING COUNT(r.[Id]) <> 1
                )
                    THROW 51000, 'Every guild must have exactly one role named everyone before this migration.', 1;
                """);

            migrationBuilder.AddColumn<bool>(
                name: "IsEveryone",
                table: "GuildRoles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""
                UPDATE [GuildRoles]
                SET [IsEveryone] = 1
                WHERE [Name] COLLATE Latin1_General_100_BIN2 = N'everyone'
                    AND DATALENGTH([Name]) = DATALENGTH(N'everyone');

                DELETE membershipRole
                FROM [GuildMembershipRole] AS membershipRole
                INNER JOIN [GuildRoles] AS role ON role.[Id] = membershipRole.[RoleId]
                    AND role.[GuildId] = membershipRole.[GuildId]
                WHERE role.[IsEveryone] = 1;

                INSERT INTO [GuildAuthorizationOutbox] ([GuildId], [CreatedAtUtc])
                SELECT [Id], SYSUTCDATETIME() FROM [Guilds];
                """);

            migrationBuilder.CreateIndex(
                name: "IX_GuildRoles_GuildId_IsEveryone",
                table: "GuildRoles",
                columns: new[] { "GuildId", "IsEveryone" },
                unique: true,
                filter: "[IsEveryone] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO [GuildMembershipRole] ([GuildId], [UserId], [RoleId])
                SELECT membership.[GuildId], membership.[UserId], role.[Id]
                FROM [GuildMembership] AS membership
                INNER JOIN [GuildRoles] AS role
                    ON role.[GuildId] = membership.[GuildId] AND role.[IsEveryone] = 1
                WHERE NOT EXISTS (
                    SELECT 1 FROM [GuildMembershipRole] AS existing
                    WHERE existing.[GuildId] = membership.[GuildId]
                        AND existing.[UserId] = membership.[UserId]
                        AND existing.[RoleId] = role.[Id]
                );

                INSERT INTO [GuildAuthorizationOutbox] ([GuildId], [CreatedAtUtc])
                SELECT [Id], SYSUTCDATETIME() FROM [Guilds];
                """);

            migrationBuilder.DropIndex(
                name: "IX_GuildRoles_GuildId_IsEveryone",
                table: "GuildRoles");

            migrationBuilder.DropColumn(
                name: "IsEveryone",
                table: "GuildRoles");

        }
    }
}
