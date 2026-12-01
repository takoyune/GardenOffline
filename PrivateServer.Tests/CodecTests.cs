using System.IO.Compression;
using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.Codec;

namespace PrivateServer.Tests;

public class CodecTests
{
    [Fact]
    public void RoundTrip_SmallUncompressed_ApiResponse_PreservesFiveElementArray()
    {
        var envelope = new ApiResponse<string>(
            Errors: Array.Empty<object>(),
            Result: "ok",
            Present: null,
            Deleted: null,
            Notifications: null);

        byte[] encoded = ApiEnvelope.Encode(envelope, compressMinLength: 64);

        // Small payload (< 64 bytes) must not be wrapped in Lz4BlockArray;
        // 5-object sequential stream starts with Errors=[] (0x90).
        Assert.True(encoded.Length < 64);
        Assert.Equal(0x90, encoded[0]);

        var decoded = ApiEnvelope.Decode<string>(encoded);
        Assert.Empty(decoded.Errors);
        Assert.Equal("ok", decoded.Result);
        Assert.IsType<object[]>(decoded.Present);
        Assert.Empty((object[])decoded.Present!);
        Assert.IsType<object[]>(decoded.Deleted);
        Assert.Empty((object[])decoded.Deleted!);
        Assert.NotNull(decoded.Notifications);
        Assert.Empty(decoded.Notifications);
    }

    [Fact]
    public void RoundTrip_LargePayload_UsesLz4BlockArrayExt98()
    {
        var payload = new Dictionary<string, object?>
        {
            ["User"] = new Dictionary<string, object?>
            {
                ["Id"] = 999999,
                ["Code"] = "LOCALPRIV01",
                ["Name"] = new string('A', 200),
            }
        };

        var envelope = new ApiResponse<Dictionary<string, object?>>(
            Errors: new object[] { },
            Result: payload,
            Present: new Dictionary<string, object?> { ["10"] = "bonus" },
            Deleted: null,
            Notifications: new object[] { "notice-1" });

        byte[] encoded = ApiEnvelope.Encode(envelope, compressMinLength: 64);

        // Verify outer MessagePack frame is an array whose first element is ExtType(98) (Lz4BlockArray)
        var reader = new MessagePackReader(encoded);
        int arrayLen = reader.ReadArrayHeader();
        Assert.True(arrayLen >= 2);
        var extHeader = reader.ReadExtensionFormatHeader();
        Assert.Equal((sbyte)98, extHeader.TypeCode);

        var decoded = ApiEnvelope.Decode<Dictionary<string, object?>>(encoded);
        Assert.Empty(decoded.Errors);
        Assert.NotNull(decoded.Result);
        Assert.NotNull(decoded.Present);
        Assert.IsType<object[]>(decoded.Deleted);
        Assert.Empty((object[])decoded.Deleted!);
        Assert.NotNull(decoded.Notifications);
        Assert.Single(decoded.Notifications);
        Assert.Equal("notice-1", decoded.Notifications[0]?.ToString());

        var user = Assert.IsType<Dictionary<object, object>>(decoded.Result["User"]);
        Assert.Equal("LOCALPRIV01", user["Code"]);
    }

    [Fact]
    public void Decode_RawFiveElementArray_DecodesCorrectly()
    {
        var rawArray = new object?[]
        {
            new object[] { "err1" },
            42,
            null,
            null,
            null,
        };

        var options = MessagePackSerializerOptions.Standard
            .WithResolver(ContractlessStandardResolver.Instance);
        byte[] rawBytes = MessagePackSerializer.Serialize(rawArray, options);

        var decoded = ApiEnvelope.Decode<int>(rawBytes);
        Assert.Single(decoded.Errors);
        Assert.Equal("err1", decoded.Errors[0]?.ToString());
        Assert.Equal(42, decoded.Result);
        Assert.Null(decoded.Present);
        Assert.Null(decoded.Deleted);
        Assert.Null(decoded.Notifications);
    }

    [Fact]
    public void DecodeMasterData_GzipCompressedMessagePack_ExtractsObjectsAndVersion()
    {
        var masterRows = new List<object?[]>
        {
            new object?[] { 53, new Dictionary<string, object?> { ["Id"] = 1001, ["Name"] = "Sumika" } },
            new object?[] { 8, new Dictionary<string, object?> { ["Id"] = 2001, ["Title"] = "Prologue" } },
        };
        var package = new object[] { masterRows, "1.2.3-local" };

        var options = MessagePackSerializerOptions.Standard
            .WithResolver(ContractlessStandardResolver.Instance);
        byte[] msgpackBytes = MessagePackSerializer.Serialize(package, options);

        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(msgpackBytes, 0, msgpackBytes.Length);
        }
        byte[] gzipped = ms.ToArray();

        MasterDataPackage decoded = ApiEnvelope.DecodeMasterData(gzipped);
        Assert.Equal("1.2.3-local", decoded.Version);
        Assert.Equal(2, decoded.Objects.Count);
    }
}
