using LiteBus.Messaging.Abstractions;

namespace Okidoki.App.Infrastructure.Audit;

public sealed class UserContextAuditActorResolver(IUserContext userContext) : IAuditActorResolver
{
    public AuditActor? Resolve(MessageCompletionContext context) =>
        userContext.UserId == 0 ? null : AuditActor.User(userContext.UserId.ToString());
}
