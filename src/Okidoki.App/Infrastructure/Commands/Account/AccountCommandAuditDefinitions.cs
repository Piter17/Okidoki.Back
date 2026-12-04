using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Audit;

namespace Okidoki.App.Infrastructure.Commands.Account;

public sealed class AccountCommandAuditDefinitions
    : IAuditDefinition<UpdateUsernameCommand>
{
    public AuditDeclaration Audit =>
        AuditDeclarations.Audited("user.username.update", AuditCategories.Account);
}
