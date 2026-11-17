namespace Okidoki.Domain.Authorization;

[Flags]
public enum Permissions : long
{
    None = 0,
    ReadContent = 1L << 0,
    SendMessages = 1L << 1,
    SendAttachments = 1L << 2,
    CreateChannels = 1L << 3,
    RemoveChannels = 1L << 4,
    KickUser = 1L << 5,
    BanUser = 1L << 6,
    PingEveryone = 1L << 7,
}