using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Okidoki.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ChatIdRename : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChatMessages_GuildChannels_GuildChannelId",
                table: "ChatMessages");

            migrationBuilder.AlterColumn<long>(
                name: "GuildChannelId",
                table: "ChatMessages",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<long>(
                name: "ChannelId",
                table: "ChatMessages",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddForeignKey(
                name: "FK_ChatMessages_GuildChannels_GuildChannelId",
                table: "ChatMessages",
                column: "GuildChannelId",
                principalTable: "GuildChannels",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChatMessages_GuildChannels_GuildChannelId",
                table: "ChatMessages");

            migrationBuilder.DropColumn(
                name: "ChannelId",
                table: "ChatMessages");

            migrationBuilder.AlterColumn<long>(
                name: "GuildChannelId",
                table: "ChatMessages",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ChatMessages_GuildChannels_GuildChannelId",
                table: "ChatMessages",
                column: "GuildChannelId",
                principalTable: "GuildChannels",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
