using Turbozip.Infrastructure.FileSystem;

namespace Turbozip.Infrastructure.Volumes;

/// <summary>
/// Writes forward only, into temporaries of exactly the volume size each (the last may be shorter).
/// One file is open at a time.
/// </summary>
internal sealed class VolumeWriteStream : Stream
{
    private readonly string _basePath;
    private readonly long _volumeSize;
    private readonly bool _flushToDisk;
    private FileStream _current;
    private long _length;
    private long _room;

    public VolumeWriteStream(string basePath, long volumeSize, bool flushToDisk)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(volumeSize);
        (_basePath, _volumeSize, _flushToDisk) = (basePath, volumeSize, flushToDisk);
        _current = Open();
    }

    public List<string> Temporaries { get; } = [];

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => _current.CanWrite;
    public override long Length => _length;
    public override long Position { get => _length; set => throw new NotSupportedException(); }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            if (_room == 0)
                Roll();

            var count = (int)Math.Min(buffer.Length, _room);
            _current.Write(buffer[..count]);
            Advance(count);
            buffer = buffer[count..];
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (!buffer.IsEmpty)
        {
            if (_room == 0)
                Roll();

            var count = (int)Math.Min(buffer.Length, _room);
            await _current.WriteAsync(buffer[..count], cancellationToken).ConfigureAwait(false);
            Advance(count);
            buffer = buffer[count..];
        }
    }

    public override void Flush() => _current.Flush();

    /// <summary>Finishes the volume being written, on disk if asked to.</summary>
    public void Complete()
    {
        if (_flushToDisk)
            _current.Flush(flushToDisk: true);
        _current.Dispose();
    }

    /// <summary>Only releases the file: what is being discarded is not flushed. The temporaries are the owner's.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _current.Dispose();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    private void Advance(int count)
    {
        _length += count;
        _room -= count;
    }

    // Only when there is data for the next volume, so there is never an empty one after the first.
    private void Roll()
    {
        Complete();
        _current = Open();
    }

    private FileStream Open()
    {
        var path = TemporaryName.For(VolumeOutputFile.Part(_basePath, Temporaries.Count + 1));
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, useAsync: true);
        Temporaries.Add(path);
        _room = _volumeSize;
        return stream;
    }
}
