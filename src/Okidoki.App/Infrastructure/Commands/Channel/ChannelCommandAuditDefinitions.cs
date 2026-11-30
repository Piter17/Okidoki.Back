using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Audit;
using static Okidoki.App.Infrastructure.Audit.AuditDeclarations;

namespace Okidoki.App.Infrastructure.Commands.Channel;

public sealed class ChannelCommandAuditDefinitions
    : IAuditDefinition<PostMessageCommand>,
        IAuditDefinition<EditMessageCommand>,
        IAuditDefinition<DeleteMessageCommand>
{
    AuditDeclaration IAuditDefinition<PostMessageCommand>.Audit =>
        AuditDeclaration.Exempt("High-volume chat traffic; posted messages are retained in ChatMessages.");

    AuditDeclaration IAuditDefinition<EditMessageCommand>.Audit =>
        Message<EditMessageCommand>("chat.message.edit");

    AuditDeclaration IAuditDefinition<DeleteMessageCommand>.Audit =>
        Message<DeleteMessageCommand>("chat.message.delete");
}
