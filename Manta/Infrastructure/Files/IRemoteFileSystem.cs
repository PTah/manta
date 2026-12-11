namespace Manta.Infrastructure.Files;

public interface IRemoteFileSystem : IDisposable
{
    string ProtocolLabel { get; }
    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RemoteFsEntry>> ListAsync(string path, CancellationToken cancellationToken = default);
    Task DownloadAsync(string remotePath, string localPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    Task UploadAsync(string localPath, string remotePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    Task CreateDirectoryAsync(string remotePath, CancellationToken cancellationToken = default);
    Task RenameAsync(string oldPath, string newPath, CancellationToken cancellationToken = default);
    Task DeleteAsync(string remotePath, bool isDirectory, CancellationToken cancellationToken = default);
}
