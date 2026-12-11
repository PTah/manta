using System.Net;
using System.Runtime.InteropServices;

namespace Manta.Infrastructure.Files;

/// <summary>SMB через UNC (\\host\share\…) + WNetAddConnection2.</summary>
public sealed class SmbRemoteFileSystem : IRemoteFileSystem
{
    private readonly string _host;
    private readonly string _share;
    private readonly string _user;
    private readonly string _password;
    private readonly string _domain;
    private bool _mapped;
    private string? _uncRoot;

    public string ProtocolLabel => "SMB";
    public bool IsConnected => _mapped && !string.IsNullOrEmpty(_uncRoot);

    public SmbRemoteFileSystem(string host, string share, string user, string password, string? domain = null)
    {
        _host = host.Trim().Trim('\\');
        _share = share.Trim().Trim('\\');
        _user = user;
        _password = password ?? string.Empty;
        _domain = domain ?? string.Empty;
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_host) || string.IsNullOrWhiteSpace(_share))
            throw new InvalidOperationException("Укажите хост и share (имя папки SMB).");

        Disconnect();
        _uncRoot = $@"\\{_host}\{_share}";
        var user = string.IsNullOrWhiteSpace(_domain) ? _user : $"{_domain}\\{_user}";
        var nr = new NETRESOURCE
        {
            dwType = RESOURCETYPE_DISK,
            lpRemoteName = _uncRoot
        };
        var rc = WNetAddConnection2(ref nr, _password, string.IsNullOrWhiteSpace(user) ? null : user, 0);
        // 1219 = already connected with different credentials — try continue if path exists
        if (rc != 0 && rc != 1219 && !Directory.Exists(_uncRoot))
            throw new IOException($"SMB connect failed (WNet={rc}): {_uncRoot}");
        _mapped = true;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RemoteFsEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
    {
        Ensure();
        var full = ToUnc(path);
        var list = new List<RemoteFsEntry>();
        foreach (var dir in Directory.EnumerateDirectories(full))
        {
            list.Add(new RemoteFsEntry
            {
                Name = Path.GetFileName(dir),
                FullPath = FromUnc(dir),
                IsDirectory = true,
                Length = 0
            });
        }

        foreach (var file in Directory.EnumerateFiles(full))
        {
            long len = 0;
            try { len = new FileInfo(file).Length; } catch { /* ignore */ }
            list.Add(new RemoteFsEntry
            {
                Name = Path.GetFileName(file),
                FullPath = FromUnc(file),
                IsDirectory = false,
                Length = len
            });
        }

        return Task.FromResult<IReadOnlyList<RemoteFsEntry>>(list
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    public async Task DownloadAsync(string remotePath, string localPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        await Task.Run(() =>
        {
            File.Copy(ToUnc(remotePath), localPath, overwrite: true);
            progress?.Report(100);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task UploadAsync(string localPath, string remotePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        await Task.Run(() =>
        {
            var dest = ToUnc(remotePath);
            var part = dest + ".part";
            File.Copy(localPath, part, overwrite: true);
            if (File.Exists(dest))
                File.Delete(dest);
            File.Move(part, dest);
            progress?.Report(100);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task CreateDirectoryAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        Ensure();
        Directory.CreateDirectory(ToUnc(remotePath));
        return Task.CompletedTask;
    }

    public Task RenameAsync(string oldPath, string newPath, CancellationToken cancellationToken = default)
    {
        Ensure();
        var src = ToUnc(oldPath);
        var dst = ToUnc(newPath);
        if (Directory.Exists(src))
            Directory.Move(src, dst);
        else
            File.Move(src, dst, overwrite: true);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string remotePath, bool isDirectory, CancellationToken cancellationToken = default)
    {
        Ensure();
        var path = ToUnc(remotePath);
        if (isDirectory)
            Directory.Delete(path, recursive: true);
        else
            File.Delete(path);
        return Task.CompletedTask;
    }

    private string ToUnc(string path)
    {
        path = (path ?? "/").Replace('/', '\\').Trim();
        while (path.StartsWith('\\'))
            path = path[1..];
        return string.IsNullOrEmpty(path) ? _uncRoot! : Path.Combine(_uncRoot!, path);
    }

    private string FromUnc(string unc)
    {
        var root = _uncRoot!;
        if (unc.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            var rel = unc[root.Length..].TrimStart('\\').Replace('\\', '/');
            return string.IsNullOrEmpty(rel) ? "/" : "/" + rel;
        }
        return unc.Replace('\\', '/');
    }

    private void Ensure()
    {
        if (!IsConnected)
            throw new InvalidOperationException("SMB не подключён.");
    }

    private void Disconnect()
    {
        if (_mapped && _uncRoot is not null)
        {
            try { WNetCancelConnection2(_uncRoot, 0, true); } catch { /* ignore */ }
        }
        _mapped = false;
        _uncRoot = null;
    }

    public void Dispose() => Disconnect();

    private const int RESOURCETYPE_DISK = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NETRESOURCE
    {
        public int dwScope;
        public int dwType;
        public int dwDisplayType;
        public int dwUsage;
        public string? lpLocalName;
        public string? lpRemoteName;
        public string? lpComment;
        public string? lpProvider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2(ref NETRESOURCE netResource, string? password, string? username, int flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2(string name, int flags, bool force);
}
