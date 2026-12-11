using FluentFTP;

namespace Manta.Infrastructure.Files;

public sealed class FtpRemoteFileSystem : IRemoteFileSystem
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _user;
    private readonly string _password;
    private readonly bool _useSsl;
    private AsyncFtpClient? _client;

    public string ProtocolLabel => _useSsl ? "FTPS" : "FTP";
    public bool IsConnected => _client?.IsConnected == true;

    public FtpRemoteFileSystem(string host, int port, string user, string password, bool useSsl = false)
    {
        _host = host;
        _port = port <= 0 ? 21 : port;
        _user = user;
        _password = password ?? string.Empty;
        _useSsl = useSsl;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        Disconnect();
        var client = new AsyncFtpClient(_host, _user, _password, _port);
        if (_useSsl)
            client.Config.EncryptionMode = FtpEncryptionMode.Explicit;
        client.Config.ValidateAnyCertificate = true;
        await client.Connect(cancellationToken).ConfigureAwait(false);
        _client = client;
    }

    public async Task<IReadOnlyList<RemoteFsEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
    {
        Ensure();
        var items = await _client!.GetListing(Normalize(path), cancellationToken).ConfigureAwait(false);
        return items
            .Where(i => i.Name is not "." and not "..")
            .Select(i => new RemoteFsEntry
            {
                Name = i.Name,
                FullPath = Normalize(i.FullName),
                IsDirectory = i.Type == FtpObjectType.Directory,
                Length = i.Type == FtpObjectType.File ? i.Size : 0
            })
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task DownloadAsync(string remotePath, string localPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        var status = await _client!.DownloadFile(localPath, Normalize(remotePath), FtpLocalExists.Overwrite, FtpVerify.None, token: cancellationToken)
            .ConfigureAwait(false);
        if (status != FtpStatus.Success)
            throw new IOException($"FTP download failed: {status}");
        progress?.Report(100);
    }

    public async Task UploadAsync(string localPath, string remotePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        var remote = Normalize(remotePath);
        var part = remote + ".part";
        var status = await _client!.UploadFile(localPath, part, FtpRemoteExists.Overwrite, createRemoteDir: false, FtpVerify.None, token: cancellationToken)
            .ConfigureAwait(false);
        if (status != FtpStatus.Success)
            throw new IOException($"FTP upload failed: {status}");
        if (await _client.FileExists(remote, cancellationToken).ConfigureAwait(false))
            await _client.DeleteFile(remote, cancellationToken).ConfigureAwait(false);
        await _client.Rename(part, remote, cancellationToken).ConfigureAwait(false);
        progress?.Report(100);
    }

    public async Task CreateDirectoryAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        Ensure();
        await _client!.CreateDirectory(Normalize(remotePath), cancellationToken).ConfigureAwait(false);
    }

    public async Task RenameAsync(string oldPath, string newPath, CancellationToken cancellationToken = default)
    {
        Ensure();
        await _client!.Rename(Normalize(oldPath), Normalize(newPath), cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string remotePath, bool isDirectory, CancellationToken cancellationToken = default)
    {
        Ensure();
        var path = Normalize(remotePath);
        if (isDirectory)
            await _client!.DeleteDirectory(path, cancellationToken).ConfigureAwait(false);
        else
            await _client.DeleteFile(path, cancellationToken).ConfigureAwait(false);
    }

    private void Ensure()
    {
        if (_client is null || !_client.IsConnected)
            throw new InvalidOperationException("FTP не подключён.");
    }

    private static string Normalize(string path)
    {
        path = (path ?? "/").Replace('\\', '/').Trim();
        if (string.IsNullOrEmpty(path))
            return "/";
        if (!path.StartsWith('/'))
            path = "/" + path;
        return path;
    }

    private void Disconnect()
    {
        try { _client?.Disconnect(); } catch { /* ignore */ }
        try { _client?.Dispose(); } catch { /* ignore */ }
        _client = null;
    }

    public void Dispose() => Disconnect();
}
