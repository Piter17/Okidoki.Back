using LiteBus.Messaging.Abstractions;
using Okidoki.App.Infrastructure.Audit;
using static Okidoki.App.Infrastructure.Audit.AuditDeclarations;

namespace Okidoki.Api.Services;

// Requests carry credentials and e-mail addresses, so nothing is read off them.
public sealed class AuthCommandAuditDefinitions
    : IAuditDefinition<RegisterUserCommand>,
        IAuditDefinition<RegisterAnonymousCommand>,
        IAuditDefinition<AddCredentialsCommand>
{
    AuditDeclaration IAuditDefinition<RegisterUserCommand>.Audit =>
        Audited("auth.register", AuditCategories.Security);

    AuditDeclaration IAuditDefinition<RegisterAnonymousCommand>.Audit =>
        Audited("auth.register-anonymous", AuditCategories.Security);

    AuditDeclaration IAuditDefinition<AddCredentialsCommand>.Audit =>
        Audited("auth.credentials.add", AuditCategories.Security);
}
