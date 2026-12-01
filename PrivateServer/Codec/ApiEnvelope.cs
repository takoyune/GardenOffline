using System.Buffers;
using System.IO.Compression;
using K4os.Compression.LZ4;
using MessagePack;
using MessagePack.Resolvers;

namespace PrivateServer.Codec;

/// <summary>
/// 5-object sequential MessagePack response stream: Errors, Result, Present, Deleted, Notifications.
/// </summary>
public sealed record ApiResponse<T>(
    object?[] Errors,
    T? Result,
    object? Present = null,
    object? Deleted = null,
    object?[]? Notifications = null)
{
    public static ApiResponse<T> Ok(
        T result,
        object? present = null,
        object? deleted = null,
        object?[]? notifications = null) =>
        new(
            Array.Empty<object?>(),
            result,
            present ?? Array.Empty<object?>(),
            deleted ?? Array.Empty<object?>(),
            notifications ?? Array.Empty<object?>());
}

/// <summary>
/// Decoded master_data.bin package containing master rows and version string.
/// </summary>
public sealed record MasterDataPackage(
    IReadOnlyList<object?> Objects,
    string Version);

/// <summary>
/// Clean-room MessagePack + Lz4BlockArray codec matching mlgg_codec.py and live server framing.
/// </summary>
public static class ApiEnvelope
{
    public const int DefaultCompressionMinLength = int.MaxValue;
    public const int DefaultLz4BlockSize = 64 * 1024;
    private const sbyte Lz4BlockArrayExtType = 98;

    public static readonly MessagePackSerializerOptions UncompressedOptions =
        MessagePackSerializerOptions.Standard
            .WithResolver(ContractlessStandardResolver.Instance);

    public static readonly MessagePackSerializerOptions CompressedOptions =
        UncompressedOptions
            .WithCompression(MessagePackCompression.Lz4BlockArray);

    /// <summary>
    /// Encode an <see cref="ApiResponse{T}"/> as a 5-object sequential MessagePack stream,
    /// applying Lz4BlockArray (ExtType 98) framing when the raw stream length >= <paramref name="compressMinLength"/>.
    /// </summary>
    public static byte[] Encode<T>(
        ApiResponse<T> envelope,
        int compressMinLength = DefaultCompressionMinLength)
    {
        using var ms = new MemoryStream();
        MessagePackSerializer.Serialize(ms, envelope.Errors ?? Array.Empty<object?>(), UncompressedOptions);
        MessagePackSerializer.Serialize(ms, envelope.Result, UncompressedOptions);
        MessagePackSerializer.Serialize(ms, envelope.Present ?? Array.Empty<object?>(), UncompressedOptions);
        MessagePackSerializer.Serialize(ms, envelope.Deleted ?? Array.Empty<object?>(), UncompressedOptions);
        MessagePackSerializer.Serialize(ms, envelope.Notifications ?? Array.Empty<object?>(), UncompressedOptions);

        byte[] raw = ms.ToArray();
        if (raw.Length < compressMinLength)
        {
            return raw;
        }

        return CompressLz4BlockArray(raw, DefaultLz4BlockSize);
    }

    private static byte[] CompressLz4BlockArray(ReadOnlySpan<byte> raw, int blockSize)
    {
        var lengthsStream = new MemoryStream();
        var chunks = new List<byte[]>();

        for (int offset = 0; offset < raw.Length; offset += blockSize)
        {
            int len = Math.Min(blockSize, raw.Length - offset);
            ReadOnlySpan<byte> slice = raw.Slice(offset, len);
            MessagePackSerializer.Serialize(lengthsStream, len, UncompressedOptions);

            int maxCompressed = LZ4Codec.MaximumOutputSize(len);
            byte[] buf = new byte[maxCompressed];
            int compressedLen = LZ4Codec.Encode(slice, buf.AsSpan());
            chunks.Add(buf.AsSpan(0, compressedLen).ToArray());
        }

        var output = new ArrayBufferWriter<byte>();
        var writer = new MessagePackWriter(output);
        writer.WriteArrayHeader(1 + chunks.Count);
        writer.WriteExtensionFormat(new ExtensionResult(Lz4BlockArrayExtType, lengthsStream.ToArray()));
        foreach (byte[] chunk in chunks)
        {
            writer.Write(chunk);
        }
        writer.Flush();
        return output.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Decode a 5-object sequential MessagePack <see cref="ApiResponse{T}"/> (or legacy 5-element array),
    /// unwrapping Lz4BlockArray if present.
    /// </summary>
    public static ApiResponse<T> Decode<T>(ReadOnlyMemory<byte> payload)
    {
        if (payload.IsEmpty)
        {
            throw new InvalidDataException("MessagePack payload is empty.");
        }

        ReadOnlyMemory<byte> streamBytes = UnwrapLz4BlockArrayIfPresent(payload);
        var reader = new MessagePackReader(streamBytes);

        // Check if legacy single 5-element array vs 5 sequential root objects
        if (reader.NextMessagePackType == MessagePackType.Array)
        {
            var probe = reader;
            int len = probe.ReadArrayHeader();
            // If there are no more bytes after this single array, it's a 5-element array envelope
            probe.Skip(); // wait: ReadArrayHeader already consumed header; re-check from start
            var fullReader = new MessagePackReader(streamBytes);
            fullReader.Skip();
            if (fullReader.End && len == 5)
            {
                var arr = MessagePackSerializer.Deserialize<object?[]>(streamBytes, UncompressedOptions);
                object?[] errs = arr[0] as object?[] ?? Array.Empty<object?>();
                T? res = arr[1] is null ? default : MessagePackSerializer.Deserialize<T>(
                    MessagePackSerializer.Serialize(arr[1], UncompressedOptions), UncompressedOptions);
                return new ApiResponse<T>(errs, res, arr[2], arr[3], arr[4] as object?[]);
            }
        }

        var seqReader = new MessagePackReader(streamBytes);
        object?[] errors = DeserializeNext<object?[]>(ref seqReader) ?? Array.Empty<object?>();
        T? result = DeserializeNext<T>(ref seqReader);
        object? present = seqReader.End ? null : DeserializeNext<object?>(ref seqReader);
        object? deleted = seqReader.End ? null : DeserializeNext<object?>(ref seqReader);
        object?[]? notifications = seqReader.End ? null : DeserializeNext<object?[]>(ref seqReader);

        return new ApiResponse<T>(errors, result, present, deleted, notifications);
    }

    private static TOut? DeserializeNext<TOut>(ref MessagePackReader reader)
    {
        if (reader.End)
        {
            return default;
        }
        return MessagePackSerializer.Deserialize<TOut>(ref reader, UncompressedOptions);
    }

    private static ReadOnlyMemory<byte> UnwrapLz4BlockArrayIfPresent(ReadOnlyMemory<byte> payload)
    {
        var reader = new MessagePackReader(payload);
        if (reader.NextMessagePackType != MessagePackType.Array)
        {
            return payload;
        }

        int count = reader.ReadArrayHeader();
        if (count < 2 || reader.NextMessagePackType != MessagePackType.Extension)
        {
            return payload;
        }

        ExtensionHeader ext = reader.ReadExtensionFormatHeader();
        if (ext.TypeCode != Lz4BlockArrayExtType)
        {
            return payload;
        }

        ReadOnlySequence<byte> lenBytes = reader.ReadRaw(ext.Length);
        var lengths = new List<int>();
        var lenReader = new MessagePackReader(lenBytes);
        while (!lenReader.End)
        {
            lengths.Add(lenReader.ReadInt32());
        }

        int chunkCount = count - 1;
        if (lengths.Count != chunkCount)
        {
            throw new InvalidDataException($"Lz4BlockArray length count mismatch: {lengths.Count} vs {chunkCount}");
        }

        using var outMs = new MemoryStream();
        for (int i = 0; i < chunkCount; i++)
        {
            ReadOnlySequence<byte>? compressedSeq = reader.ReadBytes();
            byte[] compressed = compressedSeq?.ToArray() ?? Array.Empty<byte>();
            byte[] decompressed = new byte[lengths[i]];
            LZ4Codec.Decode(compressed, decompressed);
            outMs.Write(decompressed, 0, decompressed.Length);
        }

        return outMs.ToArray();
    }

    /// <summary>
    /// Decode a master_data.bin payload (gzip-compressed or raw MessagePack [objects, version]).
    /// </summary>
    public static MasterDataPackage DecodeMasterData(ReadOnlyMemory<byte> data)
    {
        if (data.IsEmpty)
        {
            throw new InvalidDataException("master_data.bin payload is empty.");
        }

        ReadOnlyMemory<byte> msgpackPayload = IsGzip(data.Span)
            ? Gunzip(data.Span)
            : data;

        object?[] root = MessagePackSerializer.Deserialize<object?[]>(msgpackPayload, CompressedOptions);
        if (root.Length < 2)
        {
            throw new InvalidDataException($"Expected [objects, version] array in master_data.bin, got length {root.Length}.");
        }

        IReadOnlyList<object?> objects = root[0] switch
        {
            object?[] arr => arr,
            IReadOnlyList<object?> list => list,
            _ => throw new InvalidDataException($"Expected master objects array at index 0, got {root[0]?.GetType().Name ?? "null"}.")
        };

        string version = root[1]?.ToString()
            ?? throw new InvalidDataException("Expected non-null version string at index 1.");

        return new MasterDataPackage(objects, version);
    }

    /// <summary>
    /// Read and decode a master_data.bin file from disk.
    /// </summary>
    public static MasterDataPackage DecodeMasterDataFile(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return DecodeMasterData(bytes);
    }

    private static bool IsGzip(ReadOnlySpan<byte> span) =>
        span.Length >= 2 && span[0] == 0x1F && span[1] == 0x8B;

    private static byte[] Gunzip(ReadOnlySpan<byte> compressed)
    {
        using var input = new MemoryStream(compressed.ToArray());
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }
}
