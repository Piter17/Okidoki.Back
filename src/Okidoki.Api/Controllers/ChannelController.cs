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
    private const string channelId = "{channelId:long}";


    [HttpGet(channelId)]
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetMessages(
        long channelId,
        long? cursor,
        QueryDirection direction,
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

    [HttpPost(channelId)]
    public async Task<ActionResult<ChatMessageDto>> SendMessage(PostMessageCommand command, CancellationToken cancellationToken)
    {
        var entity = await commandMediator.SendAsync(command, cancellationToken);
        return Ok(entity);
    }

    [HttpPatch(channelId)]
    public async Task<ActionResult<ChatMessageDto>> EditMessage(EditMessageCommand command, CancellationToken cancellationToken)
    {
        var entity = await commandMediator.SendAsync(command, cancellationToken);
        return Ok(entity);
    }

    [HttpDelete(channelId)]
    public async Task<IActionResult> DeleteMessage(DeleteMessageCommand command, CancellationToken cancellationToken)
    {
        await commandMediator.SendAsync(command, cancellationToken);
        return NoContent();
    }
}
