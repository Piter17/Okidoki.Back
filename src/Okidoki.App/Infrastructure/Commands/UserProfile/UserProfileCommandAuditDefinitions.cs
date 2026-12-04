using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Audit;

namespace Okidoki.App.Infrastructure.Commands.UserProfile;

public sealed class UserProfileCommandAuditDefinitions : IAuditDefinition<UpdateAvatarCommand>
{
    public AuditDeclaration Audit =>
        AuditDeclarations.Audited("user.avatar.update", AuditCategories.Account);
}
