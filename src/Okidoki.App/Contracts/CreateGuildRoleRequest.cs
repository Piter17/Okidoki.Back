namespace Okidoki.App.Contracts;

public sealed class CreateGuildRoleRequest
{
    public string Name { get; set; } = string.Empty;
    public Permissions Permissions { get; set; }
}
