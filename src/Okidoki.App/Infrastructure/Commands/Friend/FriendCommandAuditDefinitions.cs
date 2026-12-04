using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Audit;
using static Okidoki.App.Infrastructure.Audit.AuditDeclarations;

namespace Okidoki.App.Infrastructure.Commands.Friend;

public sealed class FriendCommandAuditDefinitions
    : IAuditDefinition<SendFriendRequestByIdCommand>,
        IAuditDefinition<SendFriendRequestByUsernameCommand>,
        IAuditDefinition<RevokeFriendRequestCommand>,
        IAuditDefinition<AcceptFriendRequestCommand>,
        IAuditDefinition<DeclineFriendRequestCommand>
{
    AuditDeclaration IAuditDefinition<SendFriendRequestByIdCommand>.Audit =>
        Audited<SendFriendRequestByIdCommand>(
            "friend.request.send",
            AuditCategories.Social,
            AuditTargets.User,
            x => x.TargetId
        );

    AuditDeclaration IAuditDefinition<SendFriendRequestByUsernameCommand>.Audit =>
        Audited("friend.request.send-by-username", AuditCategories.Social, AuditTargets.User);

    AuditDeclaration IAuditDefinition<RevokeFriendRequestCommand>.Audit =>
        Audited<RevokeFriendRequestCommand>(
            "friend.request.revoke",
            AuditCategories.Social,
            AuditTargets.User,
            x => x.TargetId
        );

    AuditDeclaration IAuditDefinition<AcceptFriendRequestCommand>.Audit =>
        Audited<AcceptFriendRequestCommand>(
            "friend.request.accept",
            AuditCategories.Social,
            AuditTargets.User,
            x => x.SenderId
        );

    AuditDeclaration IAuditDefinition<DeclineFriendRequestCommand>.Audit =>
        Audited<DeclineFriendRequestCommand>(
            "friend.request.decline",
            AuditCategories.Social,
            AuditTargets.User,
            x => x.SenderId
        );
}
