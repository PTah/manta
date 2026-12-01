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

    /// <summary>Сырые байты терминала (для WebView2/xterm.js). Не декодировать в TextBox.</summary>
    public event Action<byte[]>? TerminalDataReceived;

    public event Action<string>? TerminalError;

    /// <summary>SSH-сессия оборвалась (удалённо или по ошибке), пока view ещё жив.</summary>
    public event Action? SessionEnded;

    /// <summary>Проверка host key: вернуть true, чтобы доверять ключу.</summary>
    public Func<string, byte[], bool>? HostKeyTrustHandler { get; set; }

    public bool IsSshConnected => _ssh.IsConnected;
    public bool IsSftpConnected => _sftp.IsConnected;

    public ServerSession(string host, int port, string username, string password)
        : this(CreatePasswordInfo(host, port, username, password),
            CreatePasswordInfo(host, port, username, password))
    {
    }

    public ServerSession(string host, int port, string username, byte[] privateKeyBytes, string? passphrase = null)
        : this(CreateKeyInfo(host, port, username, privateKeyBytes, passphrase),
            CreateKeyInfo(host, port, username, privateKeyBytes, passphrase))
    {
    }

    public static ServerSession FromPrivateKeyFile(string host, int port, string username, string privateKeyPath, string? passphrase = null)
    {
        var bytes = File.ReadAllBytes(privateKeyPath);
        return new ServerSession(host, port, username, bytes, passphrase);
    }

    private ServerSession(ConnectionInfo sshInfo, ConnectionInfo sftpInfo)
    {
        _ssh = new SshClient(sshInfo);
        _sftp = new SftpClient(sftpInfo);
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

    public Task DownloadFileAsync(string remoteFilePath, string localFilePath, CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var fs = File.Create(localFilePath);
            _sftp.DownloadFile(remoteFilePath, fs);
        }, cancellationToken);
    }

    public Task UploadFileAsync(string localFilePath, string remoteFilePath, CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var fs = File.OpenRead(localFilePath);
            _sftp.UploadFile(fs, remoteFilePath, canOverride: true);
        }, cancellationToken);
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
