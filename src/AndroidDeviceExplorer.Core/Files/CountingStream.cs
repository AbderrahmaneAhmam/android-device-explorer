using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AndroidDeviceExplorer.Core.Files;

/// <summary>Passes data through and reports the running total, at most ten times a second.</summary>
internal sealed class CountingStream : Stream
{
    private readonly Stream _inner;
    private readonly Action<long> _report;
    private readonly Stopwatch _sinceReport = Stopwatch.StartNew();
    private long _count;

    /// <param name="inner">Not disposed with this stream.</param>
    /// <param name="report">Receives the number of bytes so far.</param>
    public CountingStream(Stream inner, Action<long> report)
    {
        _inner = inner;
        _report = report;
        report(0);
    }

    public override bool CanRead => _inner.CanRead;

    public override bool CanSeek => false;

    public override bool CanWrite => _inner.CanWrite;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() => _inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => Add(_inner.Read(buffer, offset, count));

    public override async Task<int> ReadAsync(
        byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Add(await _inner.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false));

    public override void Write(byte[] buffer, int offset, int count)
    {
        _inner.Write(buffer, offset, count);
        Add(count);
    }

    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        await _inner.WriteAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
        Add(count);
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    private int Add(int count)
    {
        _count += count;
        if (_sinceReport.ElapsedMilliseconds >= 100)
        {
            _sinceReport.Restart();
            _report(_count);
        }

        return count;
    }
}
