using Manta.Models;
using Manta.Services;

namespace Manta.Infrastructure.Files;

public static class RemoteFileSystemFactory
{
    public static IRemoteFileSystem Create(ConnectionProfile profile, CredentialStore secrets, VaultStore vault)
    {
        var password = new CredentialResolver(secrets, vault).ResolvePassword(profile).Password ?? string.Empty;
        return profile.Kind switch
        {
            ConnectionKind.Ftp => new FtpRemoteFileSystem(
                profile.Host,
                profile.Port,
                profile.Username,
                password,
                profile.FtpUseSsl),
            ConnectionKind.Smb => new SmbRemoteFileSystem(
                profile.Host,
                profile.ShareOrBucket ?? string.Empty,
                profile.Username,
                password,
                profile.SmbDomain),
            ConnectionKind.S3 => new S3RemoteFileSystem(
                profile.ShareOrBucket ?? string.Empty,
                profile.Username,
                password,
                profile.S3Region,
                string.IsNullOrWhiteSpace(profile.S3ServiceUrl) ? null : profile.S3ServiceUrl),
            _ => throw new InvalidOperationException($"Не файловый протокол: {profile.Kind}")
        };
    }

    public static bool IsFileManagerKind(ConnectionKind kind) =>
        kind is ConnectionKind.Ftp or ConnectionKind.Smb or ConnectionKind.S3;
}
