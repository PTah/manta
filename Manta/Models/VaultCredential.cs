namespace Manta.Models;

/// <summary>Учётка в общем хранилище (логин в JSON, пароль — DPAPI).</summary>
public sealed class VaultCredential
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public bool HasPassword { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string DisplayTitle =>
        string.IsNullOrWhiteSpace(Title) ? Username : $"{Title} ({Username})";

    public VaultCredential Clone() => new()
    {
        Id = Id,
        Title = Title,
        Username = Username,
        HasPassword = HasPassword,
        UpdatedAt = UpdatedAt
    };
}
