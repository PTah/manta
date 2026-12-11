using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Manta.Infrastructure.Files;

public sealed class S3RemoteFileSystem : IRemoteFileSystem
{
    private readonly string _bucket;
    private readonly string _accessKey;
    private readonly string _secretKey;
    private readonly string? _region;
    private readonly string? _serviceUrl;
    private AmazonS3Client? _client;

    public string ProtocolLabel => "S3";
    public bool IsConnected => _client is not null;

    public S3RemoteFileSystem(string bucket, string accessKey, string secretKey, string? region = null, string? serviceUrl = null)
    {
        _bucket = bucket.Trim();
        _accessKey = accessKey;
        _secretKey = secretKey;
        _region = string.IsNullOrWhiteSpace(region) ? null : region.Trim();
        _serviceUrl = string.IsNullOrWhiteSpace(serviceUrl) ? null : serviceUrl.Trim().TrimEnd('/');
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_bucket))
            throw new InvalidOperationException("Укажите S3 bucket.");
        if (string.IsNullOrWhiteSpace(_accessKey) || string.IsNullOrWhiteSpace(_secretKey))
            throw new InvalidOperationException("Укажите Access Key и Secret Key.");

        Disconnect();
        var cfg = new AmazonS3Config();
        if (!string.IsNullOrEmpty(_serviceUrl))
        {
            cfg.ServiceURL = _serviceUrl;
            cfg.ForcePathStyle = true;
            cfg.AuthenticationRegion = _region ?? "us-east-1";
        }
        else
        {
            cfg.RegionEndpoint = RegionEndpoint.GetBySystemName(_region ?? "us-east-1");
        }

        var creds = new BasicAWSCredentials(_accessKey, _secretKey);
        _client = new AmazonS3Client(creds, cfg);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<RemoteFsEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
    {
        Ensure();
        var prefix = ToPrefix(path);
        var req = new ListObjectsV2Request
        {
            BucketName = _bucket,
            Prefix = prefix,
            Delimiter = "/"
        };
        var list = new List<RemoteFsEntry>();
        ListObjectsV2Response resp;
        do
        {
            resp = await _client!.ListObjectsV2Async(req, cancellationToken).ConfigureAwait(false);
            foreach (var cp in resp.CommonPrefixes)
            {
                var name = cp.TrimEnd('/');
                if (!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.Ordinal))
                    name = name[prefix.Length..];
                name = name.Trim('/');
                if (string.IsNullOrEmpty(name))
                    continue;
                list.Add(new RemoteFsEntry
                {
                    Name = name,
                    FullPath = "/" + cp.TrimEnd('/'),
                    IsDirectory = true,
                    Length = 0
                });
            }

            foreach (var obj in resp.S3Objects)
            {
                if (obj.Key == prefix || obj.Key.EndsWith('/'))
                    continue;
                var name = obj.Key;
                if (!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.Ordinal))
                    name = name[prefix.Length..];
                if (name.Contains('/'))
                    continue;
                list.Add(new RemoteFsEntry
                {
                    Name = name,
                    FullPath = "/" + obj.Key.TrimStart('/'),
                    IsDirectory = false,
                    Length = obj.Size ?? 0
                });
            }

            req.ContinuationToken = resp.NextContinuationToken;
        } while (resp.IsTruncated == true);

        return list
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task DownloadAsync(string remotePath, string localPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        var key = ToKey(remotePath);
        var resp = await _client!.GetObjectAsync(_bucket, key, cancellationToken).ConfigureAwait(false);
        await using (resp.ResponseStream)
        await using (var fs = File.Create(localPath))
        {
            await resp.ResponseStream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
        }
        progress?.Report(100);
    }

    public async Task UploadAsync(string localPath, string remotePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        var key = ToKey(remotePath);
        var req = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            FilePath = localPath
        };
        await _client!.PutObjectAsync(req, cancellationToken).ConfigureAwait(false);
        progress?.Report(100);
    }

    public async Task CreateDirectoryAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        Ensure();
        var key = ToKey(remotePath).TrimEnd('/') + "/";
        var req = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            ContentBody = string.Empty
        };
        await _client!.PutObjectAsync(req, cancellationToken).ConfigureAwait(false);
    }

    public async Task RenameAsync(string oldPath, string newPath, CancellationToken cancellationToken = default)
    {
        Ensure();
        var src = ToKey(oldPath);
        var dst = ToKey(newPath);
        await _client!.CopyObjectAsync(_bucket, src, _bucket, dst, cancellationToken).ConfigureAwait(false);
        await _client.DeleteObjectAsync(_bucket, src, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string remotePath, bool isDirectory, CancellationToken cancellationToken = default)
    {
        Ensure();
        if (!isDirectory)
        {
            await _client!.DeleteObjectAsync(_bucket, ToKey(remotePath), cancellationToken).ConfigureAwait(false);
            return;
        }

        var prefix = ToPrefix(remotePath);
        string? token = null;
        do
        {
            var list = await _client!.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = _bucket,
                Prefix = prefix,
                ContinuationToken = token
            }, cancellationToken).ConfigureAwait(false);

            if (list.S3Objects.Count > 0)
            {
                await _client.DeleteObjectsAsync(new DeleteObjectsRequest
                {
                    BucketName = _bucket,
                    Objects = list.S3Objects.Select(o => new KeyVersion { Key = o.Key }).ToList()
                }, cancellationToken).ConfigureAwait(false);
            }

            token = list.IsTruncated == true ? list.NextContinuationToken : null;
        } while (token is not null);
    }

    private static string ToKey(string path) =>
        (path ?? "").Replace('\\', '/').Trim().TrimStart('/');

    private static string ToPrefix(string path)
    {
        var key = ToKey(path);
        if (string.IsNullOrEmpty(key))
            return "";
        return key.EndsWith('/') ? key : key + "/";
    }

    private void Ensure()
    {
        if (_client is null)
            throw new InvalidOperationException("S3 не подключён.");
    }

    private void Disconnect()
    {
        try { _client?.Dispose(); } catch { /* ignore */ }
        _client = null;
    }

    public void Dispose() => Disconnect();
}
