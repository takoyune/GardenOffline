using System.Collections;
using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.Codec;

namespace PrivateServer.Endpoints;

/// <summary>
/// Shared MessagePack response, request body, and DTO helpers for PrivateServer endpoints.
/// </summary>
internal static class MsgPackResults
{
    private static readonly MessagePackSerializerOptions ContractlessOptions =
        MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance);

    public static IResult Ok<T>(T result, object?[]? present = null, object?[]? deleted = null)
    {
        byte[] bytes = ApiEnvelope.Encode(ApiResponse<T>.Ok(result, present: present, deleted: deleted));
        return Results.Bytes(bytes, "application/vnd.msgpack");
    }

    public static object[] Bool(bool isSuccess = true) => new object[] { isSuccess };

    public static object?[] ReceivedThing(
        int type,
        long id,
        int quantity,
        int? originalType = null,
        long? originalId = null,
        int? afterPhase = null,
        bool sentInbox = false) =>
        new object?[] { type, id, quantity, originalType, originalId, afterPhase, sentInbox };

    public static async Task<object?[]> ReadBodyArrayAsync(HttpRequest req)
    {
        if (req.ContentLength == 0 || req.Body is null || !req.Body.CanRead)
        {
            return Array.Empty<object?>();
        }

        using var ms = new MemoryStream();
        await req.Body.CopyToAsync(ms);
        byte[] bytes = ms.ToArray();
        if (bytes.Length == 0)
        {
            return Array.Empty<object?>();
        }

        object? decoded = MessagePackSerializer.Deserialize<object?>(bytes, ApiEnvelope.CompressedOptions);
        return ToArray(decoded);
    }

    public static object?[] ToArray(object? raw)
    {
        if (raw is object?[] arr)
        {
            return arr;
        }

        if (raw is IList list)
        {
            var result = new object?[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                result[i] = list[i];
            }
            return result;
        }

        return Array.Empty<object?>();
    }

    public static long? ToNullableLong(object? raw)
    {
        if (raw is null)
        {
            return null;
        }

        return raw switch
        {
            long l => l,
            int i => i,
            short s => s,
            sbyte sb => sb,
            byte b => b,
            ushort us => us,
            uint ui => ui,
            ulong ul when ul <= long.MaxValue => (long)ul,
            string str when long.TryParse(str, out long parsed) => parsed,
            _ => null,
        };
    }

    public static int? ToNullableInt(object? raw)
    {
        long? l = ToNullableLong(raw);
        return l is >= int.MinValue and <= int.MaxValue ? (int)l.Value : null;
    }

    public static bool? ToNullableBool(object? raw)
    {
        if (raw is null)
        {
            return null;
        }

        return raw switch
        {
            bool b => b,
            string s when bool.TryParse(s, out bool parsed) => parsed,
            _ => ToNullableLong(raw) is long l ? l != 0 : null,
        };
    }
}
