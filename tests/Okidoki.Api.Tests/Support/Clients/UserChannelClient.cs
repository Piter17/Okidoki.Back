using System.Net;
using Okidoki.Client.Model;

namespace Okidoki.Api.Tests.Support.Clients;

public sealed class UserChannelClient(ApiClientSession api)
{
    public async Task<HttpStatusCode> GetMessagesStatus(
        long channelId,
        CancellationToken cancellationToken = default
    ) =>
        (
            await api.Channels.GetMessagesAsync(
                channelId,
                cancellationToken: cancellationToken
            )
        ).StatusCode;

    public async Task<IReadOnlyList<ChatMessageDto>> GetMessages(
        long channelId,
        CancellationToken cancellationToken = default
    )
    {
        var result = await api.Channels.GetMessagesAsync(
            channelId,
            cancellationToken: cancellationToken
        );
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var messages = result.Ok();
        messages.Should().NotBeNull();
        return messages;
    }

    public async Task<(HttpStatusCode Status, ChatMessageDto? Message)> SendMessage(
        long channelId,
        string content,
        CancellationToken cancellationToken = default
    )
    {
        var result = await api.Channels.SendMessageAsync(
            channelId,
            new SendMessageRequest(content),
            cancellationToken
        );
        return (result.StatusCode, result.StatusCode == HttpStatusCode.OK ? result.Ok() : null);
    }

    public async Task<HttpStatusCode> EditMessage(
        long channelId,
        long messageId,
        CancellationToken cancellationToken = default
    ) =>
        (
            await api.Channels.EditMessageAsync(
                channelId,
                new EditMessageRequest(messageId, "edited"),
                cancellationToken
            )
        ).StatusCode;

    public async Task<HttpStatusCode> DeleteMessage(
        long channelId,
        long messageId,
        CancellationToken cancellationToken = default
    ) =>
        (
            await api.Channels.DeleteMessageAsync(
                channelId,
                new DeleteMessageRequest(messageId),
                cancellationToken
            )
        ).StatusCode;
}
