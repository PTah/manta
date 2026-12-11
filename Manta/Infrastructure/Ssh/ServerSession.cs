using System.IO;
using Renci.SshNet;
using Renci.SshNet.Sftp;

namespace Manta.Infrastructure.Ssh;

/// <summary>
/// Одна логическая сессия: интерактивный SSH (ShellStream) + параллельный SFTP.
/// </summary>
public sealed class ServerSession : IDisposable
{
    private readonly SshClient _ssh;
    private readonly SftpClient _sftp;
    private ShellStream? _shell;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public event Action<byte[]>? TerminalDataReceived;
    public event Action<string>? TerminalError;
    public event Action? SessionEnded;

    public Func<string, byte[], bool>? HostKeyTrustHandler { get; set; }

    public bool IsSshConnected => _ssh.IsConnected;
    public bool IsSftpConnected => _sftp.IsConnected;

    public ServerSession(string host, int port, string username, string password, TimeSpan? keepAlive = null)
        : this(CreatePasswordInfo(host, port, username, password),
            CreatePasswordInfo(host, port, username, password),
            keepAlive)
    {
    }

    public ServerSession(string host, int port, string username, byte[] privateKeyBytes, string? passphrase = null, TimeSpan? keepAlive = null)
        : this(CreateKeyInfo(host, port, username, privateKeyBytes, passphrase),
            CreateKeyInfo(host, port, username, privateKeyBytes, passphrase),
            keepAlive)
    {
    }

    public static ServerSession FromPrivateKeyFile(
        string host, int port, string username, string privateKeyPath, string? passphrase = null, TimeSpan? keepAlive = null)
    {
        var bytes = File.ReadAllBytes(privateKeyPath);
        return new ServerSession(host, port, username, bytes, passphrase, keepAlive);
    }

    private ServerSession(ConnectionInfo sshInfo, ConnectionInfo sftpInfo, TimeSpan? keepAlive)
    {
        _ssh = new SshClient(sshInfo);
        _sftp = new SftpClient(sftpInfo);
        ApplyKeepAlive(_ssh, keepAlive);
        ApplyKeepAlive(_sftp, keepAlive);
        AttachHostKeyHandling(_ssh);
        AttachHostKeyHandling(_sftp);
        _ssh.ErrorOccurred += (_, e) =>
        {
            TerminalError?.Invoke(e.Exception?.Message ?? "SSH error");
            SessionEnded?.Invoke();
        };
        _sftp.ErrorOccurred += (_, e) =>
        {
            TerminalError?.Invoke(e.Exception?.Message ?? "SFTP error");
        };
    }

    private void AttachHostKeyHandling(BaseClient client)
    {
        client.HostKeyReceived += (_, e) =>
        {
            if (HostKeyTrustHandler is null)
            {
                e.CanTrust = true;
                return;
            }

            e.CanTrust = HostKeyTrustHandler(client.ConnectionInfo.Host, e.HostKey);
        };
    }

    public async Task ConnectAsync(int cols = 80, int rows = 24, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_ssh.IsConnected)
                _ssh.Connect();
            cancellationToken.ThrowIfCancellationRequested();
            if (!_sftp.IsConnected)
                _sftp.Connect();
        }, cancellationToken).ConfigureAwait(false);

        _shell = _ssh.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 800, 600, 4096);
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ReadShellLoopAsync(_cts.Token), _cts.Token);
    }

    public void SendToTerminal(string input)
    {
        if (_shell is null || !_shell.CanWrite)
            return;

        _shell.Write(input);
        _shell.Flush();
    }

    public void SendToTerminal(ReadOnlySpan<byte> data)
    {
        if (_shell is null || !_shell.CanWrite || data.IsEmpty)
            return;

        _shell.Write(data);
        _shell.Flush();
    }

    public void ResizeTerminal(int cols, int rows, int widthPx, int heightPx)
    {
        if (_shell is null || cols < 1 || rows < 1)
            return;

        try
        {
            _shell.ChangeWindowSize((uint)cols, (uint)rows, (uint)widthPx, (uint)heightPx);
        }
        catch (Exception ex)
        {
            TerminalError?.Invoke(ex.Message);
        }
    }

    public Task<IReadOnlyList<ISftpFile>> GetDirectoryItemsAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (IReadOnlyList<ISftpFile>)_sftp.ListDirectory(remotePath)
                .Where(f => f.Name is not ("." or ".."))
                .OrderByDescending(f => f.IsDirectory)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);
    }

    public Task DownloadFileAsync(
        string remoteFilePath,
        string localFilePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            long total = 0;
            try
            {
                var attrs = _sftp.GetAttributes(remoteFilePath);
                total = attrs.Size;
            }
            catch { /* progress без total */ }

            using var fs = File.Create(localFilePath);
            _sftp.DownloadFile(remoteFilePath, fs, downloaded =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (total > 0)
                    progress?.Report(Math.Clamp(100.0 * downloaded / total, 0, 100));
            });
            progress?.Report(100);
        }, cancellationToken);
    }

    public Task UploadFileAsync(
        string localFilePath,
        string remoteFilePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var partPath = remoteFilePath + ".part";
            var fi = new FileInfo(localFilePath);
            var total = fi.Length;

            try
            {
                using (var fs = File.OpenRead(localFilePath))
                {
                    _sftp.UploadFile(fs, partPath, canOverride: true, uploaded =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (total > 0)
                            progress?.Report(Math.Clamp(100.0 * uploaded / total, 0, 100));
                    });
                }

                if (_sftp.Exists(remoteFilePath))
                    _sftp.DeleteFile(remoteFilePath);
                _sftp.RenameFile(partPath, remoteFilePath);
                progress?.Report(100);
            }
            catch
            {
                try
                {
                    if (_sftp.Exists(partPath))
                        _sftp.DeleteFile(partPath);
                }
                catch { /* ignore cleanup */ }
                throw;
            }
        }, cancellationToken);
    }

    public Task CreateDirectoryAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            _sftp.CreateDirectory(remotePath);
        }, cancellationToken);
    }

    public Task RenameAsync(string oldPath, string newPath, CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            _sftp.RenameFile(oldPath, newPath);
        }, cancellationToken);
    }

    public Task DeleteAsync(string remotePath, bool isDirectory, CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (isDirectory)
                DeleteDirectoryRecursive(remotePath);
            else
                _sftp.DeleteFile(remotePath);
        }, cancellationToken);
    }

    private void DeleteDirectoryRecursive(string path)
    {
        foreach (var entry in _sftp.ListDirectory(path))
        {
            if (entry.Name is "." or "..")
                continue;
            if (entry.IsDirectory)
                DeleteDirectoryRecursive(entry.FullName);
            else
                _sftp.DeleteFile(entry.FullName);
        }

        _sftp.DeleteDirectory(path);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try { _cts?.Cancel(); } catch { /* ignore */ }
        _cts?.Dispose();
        _shell?.Dispose();

        SafeDisconnect(_ssh);
        SafeDisconnect(_sftp);
    }

    private async Task ReadShellLoopAsync(CancellationToken token)
    {
        var buffer = new byte[4096];

        while (!token.IsCancellationRequested && _shell is not null && _ssh.IsConnected)
        {
            try
            {
                if (_shell.DataAvailable)
                {
                    var read = await _shell.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false);
                    if (read > 0)
                    {
                        var chunk = new byte[read];
                        Buffer.BlockCopy(buffer, 0, chunk, 0, read);
                        TerminalDataReceived?.Invoke(chunk);
                    }
                }
                else
                {
                    await Task.Delay(15, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                TerminalError?.Invoke(ex.Message);
                break;
            }
        }

        if (!_disposed)
            SessionEnded?.Invoke();
    }

    private void EnsureSftp()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_sftp.IsConnected)
            throw new InvalidOperationException("SFTP не подключён.");
    }

    private static void ApplyKeepAlive(BaseClient client, TimeSpan? keepAlive)
    {
        var interval = keepAlive ?? TimeSpan.FromSeconds(20);
        client.KeepAliveInterval = interval <= TimeSpan.Zero ? TimeSpan.Zero : interval;
    }

    private static ConnectionInfo CreatePasswordInfo(string host, int port, string username, string password) =>
        new(host, port, username, new PasswordAuthenticationMethod(username, password));

    private static ConnectionInfo CreateKeyInfo(string host, int port, string username, byte[] privateKeyBytes, string? passphrase)
    {
        using var ms = new MemoryStream(privateKeyBytes, writable: false);
        var key = string.IsNullOrEmpty(passphrase)
            ? new PrivateKeyFile(ms)
            : new PrivateKeyFile(ms, passphrase);

        return new ConnectionInfo(host, port, username, new PrivateKeyAuthenticationMethod(username, key));
    }

    private static void SafeDisconnect(BaseClient client)
    {
        try
        {
            if (client.IsConnected)
                client.Disconnect();
        }
        catch { /* ignore */ }

        client.Dispose();
    }
}
