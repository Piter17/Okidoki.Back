using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Infrastructure.Queries.Channel;

namespace Okidoki.Api.Controllers;


public class ChannelController(
    IQueryMediator queryMediator,
    ICommandMediator commandMediator) 
    : BaseController
{
    [HttpGet("{channelId:SnowflakeId}")]
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetMessages(
        [FromRoute]SnowflakeId channelId,
        [FromQuery]SnowflakeId? cursor,
        [FromQuery]QueryDirection direction,
        CancellationToken cancellationToken = default)
    {
        var query = new GetMessagesQuery(
          channelId,
          cursor,
          direction
        );

        var entities = await queryMediator.QueryAsync(query, cancellationToken);
        return Ok(entities);
    }

    [HttpPost("{channelId:SnowflakeId}")]
    public async Task<ActionResult<ChatMessageDto>> SendMessage(
        [FromRoute]SnowflakeId channelId,
        [FromBody] SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await commandMediator.SendAsync(new PostMessageCommand(channelId, request.Content), cancellationToken);
        return Ok(entity);
    }

    [HttpPatch("{channelId:SnowflakeId}")]
    public async Task<ActionResult<ChatMessageDto>> EditMessage(
        [FromRoute]SnowflakeId channelId,
        [FromBody] EditMessageRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await commandMediator.SendAsync(
            new EditMessageCommand(channelId, request.MessageId, request.Content), cancellationToken);
        return Ok(entity);
    }

    [HttpDelete("{channelId:SnowflakeId}")]
    public async Task<IActionResult> DeleteMessage(
        [FromRoute]SnowflakeId channelId,
        [FromBody] DeleteMessageRequest request,
        CancellationToken cancellationToken)
    {
        await commandMediator.SendAsync(new DeleteMessageCommand(channelId, request.MessageId), cancellationToken);
        return NoContent();
    }
}
