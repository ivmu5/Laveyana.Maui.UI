using System.Buffers;
using System.Buffers.Binary;
using System.Net.Http;

namespace Laveyana.Maui.UI.Images;

/// <summary>Loads bounded PNG images and PNG frames from ICO files for use in MAUI views.</summary>
/// <remarks>The cache borrows the HTTP client. Use an HTTP handler with the redirect policy
/// appropriate for the origin. Cache entries represent immutable URLs for the cache lifetime.</remarks>
public sealed class UiRemoteImageCache
{
    private readonly HttpClient _client;
    private readonly int _maximumEntries;
    private readonly int _maximumBytes;
    private readonly int _maximumSide;
    private readonly TimeSpan _timeout;
    private readonly SemaphoreSlim _loading = new(1, 1);
    private readonly Dictionary<Uri, byte[]> _images = new();
    private readonly Queue<Uri> _order = new();

    /// <summary>Creates a cache with bounds on retained entries, encoded data and decoded dimensions.</summary>
    public UiRemoteImageCache(HttpClient client, int maximumEntries = 16, int maximumBytes = 256 * 1024,
        int maximumSide = 512, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumEntries, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumEntries, 64);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumBytes, 33);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumBytes, 1024 * 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumSide, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumSide, 2048);
        var budget = timeout ?? TimeSpan.FromSeconds(5);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(budget, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(budget, TimeSpan.FromMinutes(1));
        (_client, _maximumEntries, _maximumBytes, _maximumSide, _timeout) =
            (client, maximumEntries, maximumBytes, maximumSide, budget);
    }

    /// <summary>Returns an independent stream image source, or null for an unavailable or unsupported image.</summary>
    /// <remarks>Each caller can cancel its wait or download. Only successful loads are cached.
    /// Use the view's dispatcher to assign the returned source.</remarks>
    public async Task<ImageSource?> TryLoadAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("An HTTPS image URL without credentials or fragments is required.", nameof(uri));

        await _loading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_images.TryGetValue(uri, out var bytes))
            {
                bytes = await DownloadAsync(uri, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (bytes is null) return null;
                if (_images.Count >= _maximumEntries) _images.Remove(_order.Dequeue());
                _images.Add(uri, bytes);
                _order.Enqueue(uri);
            }
            return ImageSource.FromStream(() => new MemoryStream(bytes, writable: false));
        }
        finally { _loading.Release(); }
    }

    private async Task<byte[]?> DownloadAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(_timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("image/*");
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > _maximumBytes) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(budget.Token).ConfigureAwait(false);
            using var output = new MemoryStream();
            var buffer = ArrayPool<byte>.Shared.Rent(Math.Min(8192, _maximumBytes));
            try
            {
                int count;
                while ((count = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), budget.Token).ConfigureAwait(false)) != 0)
                {
                    if (output.Length + count > _maximumBytes) return null;
                    output.Write(buffer, 0, count);
                }
                return ExtractPng(output.GetBuffer().AsSpan(0, (int)output.Length), _maximumSide);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (HttpRequestException) { return null; }
        catch (IOException) { return null; }
    }

    private static byte[]? ExtractPng(ReadOnlySpan<byte> data, int maximumSide)
    {
        if (PngArea(data, maximumSide) > 0) return data.ToArray();
        if (data.Length < 6 || !data[..4].SequenceEqual("\0\0\u0001\0"u8)) return null;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        int directorySize = 6 + count * 16;
        if (count is 0 or > 64 || directorySize > data.Length) return null;

        ReadOnlySpan<byte> best = default;
        int bestArea = 0;
        for (int i = 0; i < count; i++)
        {
            var entry = data.Slice(6 + i * 16, 16);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (offset < directorySize || offset > data.Length || size > data.Length - offset) continue;
            var frame = data.Slice((int)offset, (int)size);
            int area = PngArea(frame, maximumSide);
            if (area <= bestArea) continue;
            best = frame;
            bestArea = area;
        }
        return bestArea == 0 ? null : best.ToArray();
    }

    private static int PngArea(ReadOnlySpan<byte> data, int limit)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (data.Length < 33 || !data[..8].SequenceEqual(signature) ||
            !data[8..16].SequenceEqual("\0\0\0\rIHDR"u8)) return 0;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(data[16..]);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
        if (width == 0 || width > limit || height == 0 || height > limit) return 0;

        bool hasData = false;
        var chunks = data[8..];
        while (chunks.Length >= 12)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(chunks);
            if (size > chunks.Length - 12) return 0;
            var type = chunks[4..8];
            if (type.SequenceEqual("acTL"u8)) return 0;
            if (type.SequenceEqual("IEND"u8))
                return size == 0 && chunks.Length == 12 && hasData ? (int)(width * height) : 0;
            if (size != 0 && type.SequenceEqual("IDAT"u8)) hasData = true;
            chunks = chunks[(12 + (int)size)..];
        }
        return 0;
    }
}
