namespace Okidoki.App.Contracts;

/// <summary>Message and new content to edit in a channel.</summary>
public sealed record EditMessageRequest(SnowflakeId MessageId, string Content);
