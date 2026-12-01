using System.Collections;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MessagePack;
using MessagePack.Resolvers;

namespace PrivateServer.Endpoints;

/// <summary>
/// Maps offline SignalR negotiate and WebSocket /realtime hub support
/// for both JSON and MessagePack SignalR hub protocols.
/// </summary>
public static class RealtimeEndpoints
{
    private const char RecordSeparator = '\u001e';
    private static readonly MessagePackSerializerOptions MsgPackOpts =
        MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance);

    public static IEndpointRouteBuilder MapRealtimeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/realtime/negotiate", () =>
        {
            string id = Guid.NewGuid().ToString("N");
            return Results.Json(new
            {
                negotiateVersion = 1,
                connectionId = id,
                connectionToken = id,
                availableTransports = new[]
                {
                    new
                    {
                        transport = "WebSockets",
                        transferFormats = new[] { "Text", "Binary" },
                    },
                },
            });
        });

        app.Map("/realtime", async (HttpContext ctx, IConfiguration config, ILoggerFactory loggerFactory) =>
        {
            bool enableWs = config.GetValue("PrivateServer:EnableRealtimeWebSocket", false);
            if (!enableWs || !ctx.WebSockets.IsWebSocketRequest)
            {
                return Results.NotFound();
            }

            ILogger logger = loggerFactory.CreateLogger("PrivateServer.Realtime");
            using WebSocket ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await HandleSignalRSessionAsync(ws, logger, ctx.RequestAborted);
            return Results.Empty;
        });

        return app;
    }

    private static async Task HandleSignalRSessionAsync(WebSocket ws, ILogger logger, CancellationToken ct)
    {
        byte[] buffer = new byte[16384];
        var pendingText = new StringBuilder();
        var pendingBytes = new List<byte>();
        bool handshakeCompleted = false;
        bool useMessagePack = false;

        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                WebSocketReceiveResult recv = await ws.ReceiveAsync(buffer, ct);
                if (recv.MessageType == WebSocketMessageType.Close)
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
                    break;
                }

                if (recv.MessageType == WebSocketMessageType.Binary)
                {
                    for (int i = 0; i < recv.Count; i++)
                    {
                        pendingBytes.Add(buffer[i]);
                    }

                    if (recv.EndOfMessage)
                    {
                        await ProcessBinaryFramesAsync(ws, pendingBytes, logger, ct);
                    }
                    continue;
                }

                pendingText.Append(Encoding.UTF8.GetString(buffer, 0, recv.Count));
                string accumulated = pendingText.ToString();
                int sepIdx;
                while ((sepIdx = accumulated.IndexOf(RecordSeparator)) >= 0)
                {
                    string frame = accumulated[..sepIdx];
                    accumulated = accumulated[(sepIdx + 1)..];
                    if (string.IsNullOrWhiteSpace(frame))
                    {
                        continue;
                    }

                    if (!handshakeCompleted)
                    {
                        handshakeCompleted = true;
                        useMessagePack = IsMessagePackHandshake(frame);
                        logger.LogInformation("[Realtime] Handshake protocol={Protocol}", useMessagePack ? "messagepack" : "json");
                        await SendTextFrameAsync(ws, "{}", ct);
                        continue;
                    }

                    await HandleJsonFrameAsync(ws, frame, logger, ct);
                }

                pendingText.Clear();
                pendingText.Append(accumulated);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
    }

    private static bool IsMessagePackHandshake(string frame)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(frame);
            return doc.RootElement.TryGetProperty("protocol", out JsonElement proto) &&
                   string.Equals(proto.GetString(), "messagepack", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task ProcessBinaryFramesAsync(WebSocket ws, List<byte> pendingBytes, ILogger logger, CancellationToken ct)
    {
        int offset = 0;
        byte[] all = pendingBytes.ToArray();
        while (TryReadVarInt(all, offset, out int frameLen, out int headerBytes))
        {
            if (offset + headerBytes + frameLen > all.Length)
            {
                break;
            }

            offset += headerBytes;
            ReadOnlyMemory<byte> payload = new(all, offset, frameLen);
            offset += frameLen;

            object? decoded = MessagePackSerializer.Deserialize<object?>(payload, MsgPackOpts);
            object?[] arr = MsgPackResults.ToArray(decoded);
            if (arr.Length == 0)
            {
                continue;
            }

            int msgType = MsgPackResults.ToNullableInt(arr[0]) ?? 0;
            if (msgType == 6) // Ping: [6]
            {
                await SendBinaryFrameAsync(ws, new object?[] { 6 }, ct);
            }
            else if (msgType == 1) // Invocation: [1, headers, invocationId, target, args...]
            {
                string? invId = arr.Length > 2 ? arr[2]?.ToString() : null;
                string? target = arr.Length > 3 ? arr[3]?.ToString() : null;
                logger.LogInformation("[Realtime] Binary invocation target={Target} id={InvocationId}", target, invId);
                if (!string.IsNullOrEmpty(invId))
                {
                    // Completion: [3, headers, invocationId, resultKind(2=Void)]
                    await SendBinaryFrameAsync(ws, new object?[] { 3, new Dictionary<string, string>(), invId, 2 }, ct);
                }
            }
        }

        pendingBytes.RemoveRange(0, offset);
    }

    private static async Task HandleJsonFrameAsync(WebSocket ws, string frame, ILogger logger, CancellationToken ct)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(frame);
            if (!doc.RootElement.TryGetProperty("type", out JsonElement typeEl))
            {
                return;
            }

            int msgType = typeEl.GetInt32();
            if (msgType == 6)
            {
                await SendTextFrameAsync(ws, "{\"type\":6}", ct);
            }
            else if (msgType == 1 && doc.RootElement.TryGetProperty("invocationId", out JsonElement invId))
            {
                string? target = doc.RootElement.TryGetProperty("target", out JsonElement tEl) ? tEl.GetString() : null;
                logger.LogInformation("[Realtime] Json invocation target={Target} id={InvocationId}", target, invId.GetString());
                string idJson = JsonSerializer.Serialize(invId.GetString());
                await SendTextFrameAsync(ws, $"{{\"type\":3,\"invocationId\":{idJson},\"result\":true}}", ct);
            }
        }
        catch (JsonException) { }
    }

    private static Task SendTextFrameAsync(WebSocket ws, string json, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json + RecordSeparator);
        return ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private static Task SendBinaryFrameAsync(WebSocket ws, object?[] msg, CancellationToken ct)
    {
        byte[] body = MessagePackSerializer.Serialize(msg, MsgPackOpts);
        byte[] framed = WriteVarIntPrefixed(body);
        return ws.SendAsync(framed, WebSocketMessageType.Binary, true, ct);
    }

    private static bool TryReadVarInt(byte[] data, int start, out int value, out int bytesRead)
    {
        value = 0;
        bytesRead = 0;
        int shift = 0;
        while (start + bytesRead < data.Length && bytesRead < 5)
        {
            byte b = data[start + bytesRead];
            bytesRead++;
            value |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return true;
            }
            shift += 7;
        }
        return false;
    }

    private static byte[] WriteVarIntPrefixed(byte[] payload)
    {
        var prefix = new List<byte>(5);
        uint len = (uint)payload.Length;
        do
        {
            byte b = (byte)(len & 0x7F);
            len >>= 7;
            if (len > 0) b |= 0x80;
            prefix.Add(b);
        } while (len > 0);

        byte[] result = new byte[prefix.Count + payload.Length];
        prefix.CopyTo(result, 0);
        Buffer.BlockCopy(payload, 0, result, prefix.Count, payload.Length);
        return result;
    }
}
