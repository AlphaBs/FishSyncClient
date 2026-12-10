namespace FishSyncClient.Internals;

internal class StreamProgressHelper
{
    public const int DefaultBufferLength = 65536;

    public static async Task<bool> TryCopyStreamWithProgressPerBuffer(
        Stream source, 
        Stream destination,
        long bufferSize,
        IProgress<long> progress,
        Func<Exception, bool> retryReadFailure,
        CancellationToken cancellationToken)
    {
        var copyBuffer = new byte[bufferSize];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int bytesRead;
            try
            {
                bytesRead = await source.ReadAsync(
                    copyBuffer,
                    0,
                    copyBuffer.Length,
                    cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (retryReadFailure(exception))
            {
                return false;
            }

            if (bytesRead == 0)
                return true;

            await destination.WriteAsync(
                copyBuffer, 
                0, 
                bytesRead, 
                cancellationToken)
                .ConfigureAwait(false);
            
            progress.Report(bytesRead);
        }
    }

    public static async Task CopyStreamWithPeriodicProgress(
        Stream source,
        Stream target,
        int interval,
        IProgress<long> progress,
        CancellationToken cancellationToken)
    {
        long initPosition = source.Position;
        var copyTask = source.CopyToAsync(target, cancellationToken);
        try
        {
            await MonitorStreamPosition(copyTask, source, initPosition, interval, progress);
        }
        catch
        {
            // A progress callback can throw while CopyToAsync is still writing.
            try { await copyTask; }
            catch { }
            throw;
        }
    }

    public static async Task MonitorStreamPosition(
        Task task, 
        Stream stream, 
        long initPosition,
        int interval, 
        IProgress<long> delta)
    {
        long previousPosition = initPosition;
        while (!task.IsCompleted)
        {
            var position = stream.Position;
            delta?.Report(position - previousPosition);
            previousPosition = position;
            await Task.WhenAny(task, Task.Delay(interval));
        }
        await task;

        var lastDelta = stream.Position - previousPosition;
        if (lastDelta != 0)
            delta?.Report(lastDelta);
    }

    public static long GetBufferSize(long size)
    {
        var buffer = Math.Min(size, DefaultBufferLength);
        return Math.Max(buffer, 128);
    }
}
