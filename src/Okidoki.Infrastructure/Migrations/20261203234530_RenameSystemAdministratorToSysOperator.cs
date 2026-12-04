using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Okidoki.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RenameSystemAdministratorToSysOperator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [AspNetRoles]
                    WHERE [NormalizedName] = N'ADMINISTRATOR'
                )
                AND EXISTS (
                    SELECT 1 FROM [AspNetRoles]
                    WHERE [NormalizedName] = N'SYSOPERATOR'
                )
                    THROW 51001, 'Cannot rename Administrator while SysOperator already exists.', 1;

                UPDATE [AspNetRoles]
                SET
                    [Name] = N'SysOperator',
                    [NormalizedName] = N'SYSOPERATOR'
                WHERE [NormalizedName] = N'ADMINISTRATOR';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [AspNetRoles]
                    WHERE [NormalizedName] = N'SYSOPERATOR'
                )
                AND EXISTS (
                    SELECT 1 FROM [AspNetRoles]
                    WHERE [NormalizedName] = N'ADMINISTRATOR'
                )
                    THROW 51002, 'Cannot rename SysOperator while Administrator already exists.', 1;

                UPDATE [AspNetRoles]
                SET
                    [Name] = N'Administrator',
                    [NormalizedName] = N'ADMINISTRATOR'
                WHERE [NormalizedName] = N'SYSOPERATOR';
                """);
        }
    }
}
