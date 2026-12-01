using FishSyncClient.FileComparers;
using FishSyncClient.Files;
using FishSyncClient.Progress;
using FishSyncClient.Syncer;

namespace FishSyncClient.Internals;

internal static class LocalFileTransfer
{
    public static async Task CopyAndReplace(
        SyncFilePair pair,
        IFileComparer? verifier,
        IProgress<ByteProgress> progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var destination = pair.Target.Path.GetFullPath();
        LocalPathGuard.EnsureNoLinks(destination);
        PathHelper.CreateParentDirectory(destination);
        LocalPathGuard.EnsureNoLinks(destination);

        // 마지막 교체가 같은 파일 시스템에서 일어나도록 대상과 같은 폴더에 쓴다.
        var directory = System.IO.Path.GetDirectoryName(destination)!;
        var temporaryName = $".fishsync-{Guid.NewGuid():N}.tmp";
        var temporaryPath = System.IO.Path.Combine(directory, temporaryName);
        var temporaryFile = new LocalSyncFile(RootedPath.Create(directory, temporaryName, new PathOptions()))
        {
            Metadata = pair.Target.Metadata
        };
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        UnixFileMode? destinationMode = null;
        if (!OperatingSystem.IsWindows() && File.Exists(destination))
        {
            // 내용 교체 시 일반 접근 권한만 유지하고 이전 파일의 특수 실행 권한은 승계하지 않는다.
            destinationMode = File.GetUnixFileMode(destination) &
                ~(UnixFileMode.SetUser | UnixFileMode.SetGroup | UnixFileMode.StickyBit);
            options.UnixCreateMode = destinationMode;
        }

        var created = false;
        try
        {
            using (var stream = new FileStream(temporaryPath, options))
            {
                created = true;
                await pair.Source.CopyTo(stream, progress, cancellationToken);
            }

            if (verifier != null && !await verifier.AreEqual(new SyncFilePair(pair.Source, temporaryFile), cancellationToken))
                throw new FileIntegrityException(pair.Target.Path.ToString());

            cancellationToken.ThrowIfCancellationRequested();
            LocalPathGuard.EnsureNoLinks(temporaryPath);
            LocalPathGuard.EnsureNoLinks(destination);
            if (!OperatingSystem.IsWindows() && destinationMode.HasValue)
                File.SetUnixFileMode(temporaryPath, destinationMode.Value);

            if (File.Exists(destination))
                File.Replace(temporaryPath, destination, null);
            else
                File.Move(temporaryPath, destination);
        }
        finally
        {
            if (created)
            {
                // 복사 중 상위 폴더가 링크로 바뀌면 그 아래의 파일을 삭제하지 않는다.
                LocalPathGuard.EnsureNoLinks(temporaryPath);
                File.Delete(temporaryPath);
            }
        }
    }
}
