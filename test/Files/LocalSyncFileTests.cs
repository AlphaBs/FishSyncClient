using FishSyncClient;
using FishSyncClient.Files;
using FishSyncClient.Progress;

namespace FishSyncClientTest.Files;

public class LocalSyncFileTests
{
    [Fact]
    public async Task copy_to_reports_final_progress_delta()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var contents = Enumerable.Range(0, 1024).Select(i => (byte)i).ToArray();
            await File.WriteAllBytesAsync(Path.Combine(root, "source.bin"), contents);

            var file = new LocalSyncFile(RootedPath.Create(root, "source.bin", new PathOptions()));
            var progress = new CollectingProgress<ByteProgress>();

            using var destination = new MemoryStream();
            await file.CopyTo(destination, progress, CancellationToken.None);

            Assert.Equal(contents.Length, progress.Values.Sum(p => p.ProgressedBytes));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task incomplete_copy_preserves_destination(bool existing, bool cancel)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = RootedPath.Create(root.FullName, "file.bin", new PathOptions());
            if (existing)
                await File.WriteAllTextAsync(path.GetFullPath(), "original");

            using var cancellation = new CancellationTokenSource();
            var pair = new SyncFilePair(new InterruptedSource(path, cancellation, cancel), new LocalSyncFile(path));
            var transfer = pair.SyncContent(cancellationToken: cancellation.Token);
            if (cancel)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transfer);
            else
                await Assert.ThrowsAsync<IOException>(() => transfer);

            if (existing)
            {
                Assert.Equal("original", await File.ReadAllTextAsync(path.GetFullPath()));
                Assert.Single(root.GetFileSystemInfos());
            }
            else
            {
                Assert.Empty(root.GetFileSystemInfos());
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class InterruptedSource(RootedPath path, CancellationTokenSource cancellation, bool cancel)
        : LocalSyncFile(path)
    {
        public override async Task CopyTo(Stream destination, IProgress<ByteProgress>? progress, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 1, 2 }, cancellationToken);
            if (cancel)
            {
                cancellation.Cancel();
                return;
            }

            throw new IOException("복사 중단");
        }
    }

    private sealed class CollectingProgress<T> : IProgress<T>
    {
        public List<T> Values { get; } = new();

        public void Report(T value) => Values.Add(value);
    }
}
