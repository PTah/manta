namespace Manta.Infrastructure.Files;

public sealed class RemoteFsEntry
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public bool IsDirectory { get; init; }
    public long Length { get; init; }
}
