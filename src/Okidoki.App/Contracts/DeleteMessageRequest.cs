namespace Okidoki.App.Contracts;

/// <summary>Message to delete from a channel.</summary>
public sealed record DeleteMessageRequest(SnowflakeId MessageId);
