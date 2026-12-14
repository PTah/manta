using System.IO;
using Renci.SshNet;
using Renci.SshNet.Sftp;
using Manta.Models;

namespace Manta.Infrastructure.Ssh;

/// <summary>
/// Одна логическая сессия: SSH ShellStream + SFTP.
/// Два TCP-клиента (публичный SSH.NET не отдаёт SFTP на том же ISession).
/// Через jump — один forward на цель, оба клиента идут на localhost.
/// </summary>
public sealed class ServerSession : IDisposable
{
    private readonly SshEndpoint _target;
    private readonly SshEndpoint? _jump;
    private readonly TimeSpan _keepAlive;

    private SshClient? _ssh;
    private SftpClient? _sftp;
    private SshClient? _jumpClient;
    private ForwardedPortLocal? _jumpFwd;
    private readonly List<ForwardedPortLocal> _userForwards = [];
    private ShellStream? _shell;
    private CancellationTokenSource? _cts;
    private bool _disposed;
    private int _sessionEndedRaised;

    public event Action<byte[]>? TerminalDataReceived;
    public event Action<string>? TerminalError;
    public event Action? SessionEnded;

    public Func<string, byte[], bool>? HostKeyTrustHandler { get; set; }

    public bool IsSshConnected => _ssh?.IsConnected == true;
    public bool IsSftpConnected => _sftp?.IsConnected == true;

    public ServerSession(SshEndpoint target, TimeSpan? keepAlive = null, SshEndpoint? jump = null)
    {
        _target = target;
        _jump = jump;
        _keepAlive = keepAlive ?? TimeSpan.FromSeconds(20);
    }

    public async Task ConnectAsync(int cols = 80, int rows = 24, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            TearDownClients();
            Interlocked.Exchange(ref _sessionEndedRaised, 0);

            string host = _target.Host;
            int port = _target.Port;
            var applyProxyOnTarget = true;

            if (_jump is not null)
            {
                var jumpInfo = BuildConnectionInfo(_jump, applyProxy: true);
                _jumpClient = new SshClient(jumpInfo);
                ApplyKeepAlive(_jumpClient, _keepAlive);
                AttachHostKeyHandling(_jumpClient);
                _jumpClient.Connect();
                cancellationToken.ThrowIfCancellationRequested();

                _jumpFwd = new ForwardedPortLocal("127.0.0.1", 0, _target.Host, (uint)_target.Port);
                _jumpClient.AddForwardedPort(_jumpFwd);
                _jumpFwd.Start();
                host = "127.0.0.1";
                port = (int)_jumpFwd.BoundPort;
                applyProxyOnTarget = false;
            }

            var targetEp = new SshEndpoint
            {
                Host = host,
                Port = port,
                Username = _target.Username,
                Password = _target.Password,
                PrivateKeyBytes = _target.PrivateKeyBytes,
                Passphrase = _target.Passphrase,
                ProxyKind = applyProxyOnTarget ? _target.ProxyKind : SshProxyKind.None,
                ProxyHost = _target.ProxyHost,
                ProxyPort = _target.ProxyPort,
                ProxyUsername = _target.ProxyUsername,
                ProxyPassword = _target.ProxyPassword
            };

            var info = BuildConnectionInfo(targetEp, applyProxy: applyProxyOnTarget);
            _ssh = new SshClient(info);
            _sftp = new SftpClient(BuildConnectionInfo(targetEp, applyProxy: applyProxyOnTarget));
            ApplyKeepAlive(_ssh, _keepAlive);
            ApplyKeepAlive(_sftp, _keepAlive);
            AttachHostKeyHandling(_ssh);
            AttachHostKeyHandling(_sftp);
            _ssh.ErrorOccurred += (_, e) =>
            {
                TerminalError?.Invoke(e.Exception?.Message ?? "SSH error");
                RaiseSessionEnded();
            };
            _sftp.ErrorOccurred += (_, e) =>
            {
                TerminalError?.Invoke(e.Exception?.Message ?? "SFTP error");
            };

            cancellationToken.ThrowIfCancellationRequested();
            _ssh.Connect();
            cancellationToken.ThrowIfCancellationRequested();
            _sftp.Connect();

            _shell = _ssh.CreateShellStream("xterm-256color", (uint)cols, (uint)rows, 800, 600, 4096);
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => ReadShellLoopAsync(_cts.Token), _cts.Token);
            _ = Task.Run(() => WatchConnectionAsync(_cts.Token), _cts.Token);
        }, cancellationToken).ConfigureAwait(false);
    }

    private void RaiseSessionEnded()
    {
        if (Interlocked.Exchange(ref _sessionEndedRaised, 1) != 0)
            return;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { SessionEnded?.Invoke(); } catch { /* ignore */ }
    }

    public void SendToTerminal(string input)
    {
        if (_shell is null || !_shell.CanWrite)
            return;

        _shell.Write(input);
        _shell.Flush();
    }

    /// <summary>Локальный port-forward: 127.0.0.1:localPort → remoteHost:remotePort. localPort=0 — любой свободный.</summary>
    public string StartLocalForward(uint localPort, string remoteHost, uint remotePort)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ssh?.IsConnected != true)
            throw new InvalidOperationException("SSH не подключён.");
        if (string.IsNullOrWhiteSpace(remoteHost))
            throw new ArgumentException("Укажите remote host.", nameof(remoteHost));

        var fwd = localPort == 0
            ? new ForwardedPortLocal("127.0.0.1", remoteHost, remotePort)
            : new ForwardedPortLocal("127.0.0.1", localPort, remoteHost, remotePort);
        _ssh.AddForwardedPort(fwd);
        fwd.Start();
        _userForwards.Add(fwd);
        return $"127.0.0.1:{fwd.BoundPort} → {remoteHost}:{remotePort}";
    }

    public IReadOnlyList<string> ListLocalForwards() =>
        _userForwards
            .Where(f => f.IsStarted)
            .Select(f => $"127.0.0.1:{f.BoundPort} → {f.Host}:{f.Port}")
            .ToList();

    public void StopAllLocalForwards()
    {
        foreach (var fwd in _userForwards.ToList())
            StopForward(fwd);
        _userForwards.Clear();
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
            return (IReadOnlyList<ISftpFile>)_sftp!.ListDirectory(remotePath)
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
                var attrs = _sftp!.GetAttributes(remoteFilePath);
                total = attrs.Size;
            }
            catch { /* progress без total */ }

            using var fs = File.Create(localFilePath);
            _sftp!.DownloadFile(remoteFilePath, fs, downloaded =>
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
                    _sftp!.UploadFile(fs, partPath, canOverride: true, uploaded =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (total > 0)
                            progress?.Report(Math.Clamp(100.0 * uploaded / total, 0, 100));
                    });
                }

                if (_sftp!.Exists(remoteFilePath))
                    _sftp.DeleteFile(remoteFilePath);
                _sftp.RenameFile(partPath, remoteFilePath);
                progress?.Report(100);
            }
            catch
            {
                try
                {
                    if (_sftp!.Exists(partPath))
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
            _sftp!.CreateDirectory(remotePath);
        }, cancellationToken);
    }

    public Task RenameAsync(string oldPath, string newPath, CancellationToken cancellationToken = default)
    {
        EnsureSftp();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            _sftp!.RenameFile(oldPath, newPath);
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
                _sftp!.DeleteFile(remotePath);
        }, cancellationToken);
    }

    private void DeleteDirectoryRecursive(string path)
    {
        foreach (var entry in _sftp!.ListDirectory(path))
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
        TearDownClients();
    }

    private void TearDownClients()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _shell?.Dispose(); } catch { /* ignore */ }
        _shell = null;

        foreach (var fwd in _userForwards.ToList())
            StopForward(fwd);
        _userForwards.Clear();

        SafeDisconnect(_sftp);
        SafeDisconnect(_ssh);
        _sftp = null;
        _ssh = null;

        try
        {
            if (_jumpFwd is { IsStarted: true })
                _jumpFwd.Stop();
        }
        catch { /* ignore */ }

        try
        {
            if (_jumpClient is not null && _jumpFwd is not null)
                _jumpClient.RemoveForwardedPort(_jumpFwd);
        }
        catch { /* ignore */ }

        try { _jumpFwd?.Dispose(); } catch { /* ignore */ }
        _jumpFwd = null;
        SafeDisconnect(_jumpClient);
        _jumpClient = null;
    }

    private async Task ReadShellLoopAsync(CancellationToken token)
    {
        var buffer = new byte[4096];

        while (!token.IsCancellationRequested && _shell is not null && _ssh?.IsConnected == true)
        {
            try
            {
                if (_shell.DataAvailable)
                {
                    var read = await _shell.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        // EOF / закрытие канала после reboot / logout.
                        TerminalError?.Invoke("SSH shell closed (EOF)");
                        break;
                    }

                    var chunk = new byte[read];
                    Buffer.BlockCopy(buffer, 0, chunk, 0, read);
                    TerminalDataReceived?.Invoke(chunk);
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
            RaiseSessionEnded();
    }

    /// <summary>
    /// Быстрый детект обрыва (reboot): IsConnected иногда обновляется с задержкой keepalive,
    /// опрос раз в секунду не даёт вкладке висеть «зелёной» минутами.
    /// </summary>
    private async Task WatchConnectionAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && !_disposed)
            {
                await Task.Delay(1000, token).ConfigureAwait(false);
                if (_disposed || token.IsCancellationRequested)
                    break;
                if (_ssh is null || !_ssh.IsConnected)
                {
                    TerminalError?.Invoke("SSH connection lost");
                    RaiseSessionEnded();
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            /* normal */
        }
    }

    private void EnsureSftp()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_sftp?.IsConnected != true)
            throw new InvalidOperationException("SFTP не подключён.");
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

    private static void ApplyKeepAlive(BaseClient client, TimeSpan keepAlive) =>
        client.KeepAliveInterval = keepAlive <= TimeSpan.Zero ? TimeSpan.Zero : keepAlive;

    private static ConnectionInfo BuildConnectionInfo(SshEndpoint ep, bool applyProxy)
    {
        AuthenticationMethod[] methods;
        if (ep.PrivateKeyBytes is { Length: > 0 })
        {
            using var ms = new MemoryStream(ep.PrivateKeyBytes, writable: false);
            var key = string.IsNullOrEmpty(ep.Passphrase)
                ? new PrivateKeyFile(ms)
                : new PrivateKeyFile(ms, ep.Passphrase);
            methods = [new PrivateKeyAuthenticationMethod(ep.Username, key)];
        }
        else
        {
            methods = [new PasswordAuthenticationMethod(ep.Username, ep.Password ?? string.Empty)];
        }

        if (!applyProxy || ep.ProxyKind == SshProxyKind.None || string.IsNullOrWhiteSpace(ep.ProxyHost))
            return new ConnectionInfo(ep.Host, ep.Port, ep.Username, methods);

        var proxyType = ep.ProxyKind == SshProxyKind.Http ? ProxyTypes.Http : ProxyTypes.Socks5;
        return new ConnectionInfo(
            ep.Host,
            ep.Port,
            ep.Username,
            proxyType,
            ep.ProxyHost,
            ep.ProxyPort <= 0 ? 1080 : ep.ProxyPort,
            ep.ProxyUsername ?? string.Empty,
            ep.ProxyPassword ?? string.Empty,
            methods);
    }

    private void StopForward(ForwardedPortLocal fwd)
    {
        try
        {
            if (fwd.IsStarted)
                fwd.Stop();
        }
        catch { /* ignore */ }

        try { _ssh?.RemoveForwardedPort(fwd); } catch { /* ignore */ }
        try { fwd.Dispose(); } catch { /* ignore */ }
    }

    private static void SafeDisconnect(BaseClient? client)
    {
        if (client is null)
            return;
        try
        {
            if (client.IsConnected)
                client.Disconnect();
        }
        catch { /* ignore */ }

        try { client.Dispose(); } catch { /* ignore */ }
    }
}
