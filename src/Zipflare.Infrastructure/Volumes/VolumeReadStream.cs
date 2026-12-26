namespace Zipflare.Infrastructure.Volumes;

/// <summary>
/// The volumes starting at <c>x.001</c> read as one seekable file, up to the first number that is missing.
/// One volume is open at a time.
/// </summary>
public sealed class VolumeReadStream : Stream
{
    private readonly List<string> _paths;
    private readonly long[] _starts;
    private readonly long _length;
    private FileStream? _current;
    private int _index;
    private long _position;

    public VolumeReadStream(string firstPart)
    {
        if (!firstPart.EndsWith(".001", StringComparison.Ordinal))
            throw new ArgumentException("The first volume ends in .001.", nameof(firstPart));

        var basePath = firstPart[..^4];
        _paths = [firstPart];
        while (File.Exists(VolumeOutputFile.Part(basePath, _paths.Count + 1)))
            _paths.Add(VolumeOutputFile.Part(basePath, _paths.Count + 1));
        NextPart = VolumeOutputFile.Part(basePath, _paths.Count + 1);

        _starts = new long[_paths.Count];
        for (var i = 0; i < _paths.Count; i++)
        {
            _starts[i] = _length;
            _length += new FileInfo(_paths[i]).Length;
        }
    }

    private VolumeReadStream(VolumeReadStream other) =>
        (_paths, _starts, _length, NextPart) = (other._paths, other._starts, other._length, other.NextPart);

    /// <summary>The first volume that is not there.</summary>
    internal string NextPart { get; }

    /// <summary>Another stream over the same volumes, without looking for them again.</summary>
    internal VolumeReadStream Reopen() => new(this);

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _position = value;
        }
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = offset + origin switch
    {
        SeekOrigin.Begin => 0,
        SeekOrigin.Current => _position,
        _ => _length,
    };

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <summary>Stops at the end of a volume: callers read again for the rest.</summary>
    public override int Read(Span<byte> buffer)
    {
        if (_position >= _length || buffer.IsEmpty)
            return 0;

        var index = Array.BinarySearch(_starts, _position);
        if (index < 0)
            index = ~index - 1;
        while (index + 1 < _starts.Length && _starts[index + 1] <= _position)
            index++; // past empty volumes

        if (_current is null || index != _index)
        {
            _current?.Dispose();
            _current = null;
            _current = new FileStream(_paths[index], FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            _index = index;
        }

        var end = index + 1 < _starts.Length ? _starts[index + 1] : _length;
        _current.Position = _position - _starts[index];
        var read = _current.Read(buffer[..(int)Math.Min(buffer.Length, end - _position)]);
        _position += read;
        return read;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _current?.Dispose();
    }
}
