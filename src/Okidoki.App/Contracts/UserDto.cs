namespace Okidoki.App.Contracts;

public sealed class IdentityDto
{
    public required SnowflakeId UserId { get; set; }
    public string? Email { get; set; }
    public required bool IsEmailConfirmed { get; set; }
    public required List<ApplicationRole> Roles { get; set; }
}
