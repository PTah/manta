namespace Manta.Models;

/// <summary>Учётка в хранилище. В vault.json только Id; title/username/password — DPAPI.</summary>
public sealed class VaultCredential
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public bool HasPassword { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Username))
                return $"{Title} ({Username})";
            if (!string.IsNullOrWhiteSpace(Title))
                return Title;
            if (!string.IsNullOrWhiteSpace(Username))
                return Username;
            return Id.ToString("N")[..8];
        }
    }

    public VaultCredential Clone() => new()
    {
        Id = Id,
        Title = Title,
        Username = Username,
        HasPassword = HasPassword,
        UpdatedAt = UpdatedAt
    };
}
