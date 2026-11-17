// using IdGen;
// using LiteBus.Messaging.Abstractions;
// using Okidoki.App.Infrastructure.Queries.Channel;
// using Okidoki.App.Interfaces.Repositories;
// using System.Diagnostics;

// namespace Okidoki.App.PostHandlers;

// public class GuildLogHandler<TQuery, TQueryResult>(
//     IGuildRepository guildRepository,
//     IUserContext userContext,
//     GuildEventType eventType)
//     : IMessagePostHandler<TQuery, TQueryResult>
// {
//     public Task PostHandleAsync(TQuery message, TQueryResult? messageResult, CancellationToken cancellationToken = default)
//     {
        
//         var log = new GuildEventLog()
//         {
//             Id = guildRepository.CreateId(),
//             EventType = eventType,
//             CreatedAt = DateTime.UtcNow,
//             CreatedById = userContext.UserId,
//         };

//         guildRepository.add
//     }

//     protected virtual List<String> GetLogParameters(TQuery query)
//     {
//         return [];
//     }
// }


// // new GuildEventLog
// //             {
// //                 Id = idGenerator.CreateId(),
// //                 GuildId = guildId,
// //                 EventType = GuildEventType.ChannelAdded,
// //                 EntityId = channel.Id,
// //                 CreatedAt = DateTime.UtcNow,
// //                 CreatedById = userId,
// //             },

// public sealed class WrapInEnvelop(IGuildRepository guildRepository, IIdGenerator<long> idGenerator, IUserContext userContext)
//     : GuildLogHandler<GetMessagesQuery, ChatMessageDto>(guildRepository, idGenerator, userContext, GuildEventType.ChannelAdded)
//     {
//     protected override List<string> GetLogParameters(GetMessagesQuery query)
//     {
//         return query.
//     }

//     }

//     public abstract record BaseGuildEvent(
//         long Id,
//         long GuildId,
//         DateTime CreatedAt,
//         long CreatedBy);

//     public record KickUserEvent(long Id,
//         long GuildId,
//         DateTime CreatedAt,
//         long CreatedBy,
//         string? Reason) : BaseGuildEvent(Id, GuildId, CreatedAt, CreatedBy);
