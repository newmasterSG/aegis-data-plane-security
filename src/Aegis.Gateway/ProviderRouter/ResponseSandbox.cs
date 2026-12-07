using System.IO.Pipelines;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Aegis.Gateway.ProviderRouter;

/// <summary>
/// The client response YARP sees while it forwards. YARP copies the provider's status line onto the response (and,
/// on failures, its own 502/504); here that lands in a throwaway object instead of the caller's response. So nothing
/// of the provider's answer can reach the caller, and the real response stays free for the SSE keep-alive.
/// </summary>
internal sealed class ResponseSandbox : IHttpResponseFeature, IHttpResponseBodyFeature
{
    private readonly WriteDetectingStream _body = new();
    private PipeWriter? _writer;
    private bool _started;

    public int StatusCode { get; set; } = StatusCodes.Status200OK;

    public string? ReasonPhrase { get; set; }

    public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();

    [Obsolete("Use IHttpResponseBodyFeature.Stream.")]
    public Stream Body
    {
        get => _body;
        set => throw new NotSupportedException("The sandbox body cannot be replaced.");
    }

    /// <summary>True if the proxy started the response or wrote to it. The transforms are meant to prevent both.</summary>
    public bool HasStarted => _started || _body.Written;

    public Stream Stream => _body;

    public PipeWriter Writer => _writer ??= PipeWriter.Create(_body);

    public void OnStarting(Func<object, Task> callback, object state)
    {
    }

    public void OnCompleted(Func<object, Task> callback, object state)
    {
    }

    public void DisableBuffering()
    {
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        _started = true;
        return Task.CompletedTask;
    }

    public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default)
    {
        _started = true;
        return Task.CompletedTask;
    }

    public Task CompleteAsync()
    {
        _started = true;
        return Task.CompletedTask;
    }

    /// <summary>Discards what is written, but remembers that something was.</summary>
    private sealed class WriteDetectingStream : Stream
    {
        public bool Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Written |= count > 0;

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Written |= buffer.Length > 0;
            return ValueTask.CompletedTask;
        }
    }
}
