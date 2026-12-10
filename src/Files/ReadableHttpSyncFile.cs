using FishSyncClient.Internals;
using FishSyncClient.Progress;
using System.Net.Sockets;

namespace FishSyncClient.Files;

public class ReadableHttpSyncFile : SyncFile
{
    private const int MaxBodyReadRetries = 3;
    private readonly HttpClient _httpClient;

    public ReadableHttpSyncFile(RootedPath path, HttpClient httpClient) : base(path)
    {
        _httpClient = httpClient;
    }

    public DateTimeOffset Uploaded { get; set; }
    public Uri? Location { get; set; }

    public override bool IsReadable => true;
    public override bool IsWritable => false;

    public override async ValueTask<Stream> OpenReadStream(CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.GetAsync(
            Location, 
            HttpCompletionOption.ResponseHeadersRead, 
            cancellationToken);

        try
        {
            response.EnsureSuccessStatusCode();

            var contentLength = response.Content.Headers.ContentLength;

            var stream = await response.Content.ReadAsStreamAsync();
            if (stream.CanTimeout)
                stream.ReadTimeout = 10000;
            
            return new ResponseStream(stream, response, contentLength);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public override ValueTask<Stream> OpenWriteStream(CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException();
    }

    public override async Task CopyTo(Stream destination, IProgress<ByteProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long? appendPosition = null;
        if (destination.CanSeek && destination.Position == destination.Length)
            appendPosition = destination.Position;

        var registeredSize = Metadata?.Size ?? 0;
        for (var retry = 0; ; retry++)
        {
            long written = 0;
            long sizeAdjustment;
            using (var sourceStream = await OpenReadStream(cancellationToken))
            {
                var transferSize = registeredSize;
                if (sourceStream is ResponseStream responseStream)
                    transferSize = responseStream.ContentLength ?? registeredSize;

                sizeAdjustment = transferSize - registeredSize;
                progress?.Report(new ByteProgress(sizeAdjustment, 0));

                var copied = await StreamProgressHelper.TryCopyStreamWithProgressPerBuffer(
                    sourceStream,
                    destination,
                    StreamProgressHelper.GetBufferSize(transferSize),
                    new SyncProgress<long>(bytes =>
                    {
                        written += bytes;
                        progress?.Report(new ByteProgress(0, bytes));
                    }),
                    exception => retry < MaxBodyReadRetries
                        && (written == 0 || appendPosition.HasValue)
                        && !cancellationToken.IsCancellationRequested
                        && exception is IOException or SocketException or HttpRequestException,
                    cancellationToken);
                if (copied)
                    return;
            }

            // 스트림 끝에 추가한 데이터만 원래 내용을 건드리지 않고 되돌릴 수 있다.
            if (written > 0 && appendPosition is { } position)
            {
                destination.SetLength(position);
                destination.Position = position;
            }

            progress?.Report(new ByteProgress(-sizeAdjustment, -written));
            await Task.Delay(TimeSpan.FromMilliseconds(250 * (retry + 1)), cancellationToken);
        }
    }

    private sealed class ResponseStream : Stream
    {
        private readonly Stream _inner;
        private readonly HttpResponseMessage _response;

        public ResponseStream(Stream inner, HttpResponseMessage response, long? contentLength) =>
            (_inner, _response, ContentLength) = (inner, response, contentLength);

        public long? ContentLength { get; }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            _inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) =>
            _inner.Read(buffer, offset, count);

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            _inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) =>
            _inner.Seek(offset, origin);

        public override void SetLength(long value) =>
            _inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) =>
            _inner.Write(buffer, offset, count);

        public override Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            _inner.WriteAsync(buffer, offset, count, cancellationToken);

        public override Task CopyToAsync(
            Stream destination,
            int bufferSize,
            CancellationToken cancellationToken) =>
            _inner.CopyToAsync(destination, bufferSize, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _response.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
