using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PrivateServer.Tests;

public class RealtimeEndpointTests : IDisposable
{
    private readonly string _tempDir;

    public RealtimeEndpointTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mlgg_t5_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private WebApplicationFactory<Program> CreateFactory()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string cacheDir = Path.Combine(_tempDir, "cache");
        string masterPath = TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_data.bin"));

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PrivateServer:SavePath"] = savePath,
                    ["PrivateServer:MasterDataPath"] = masterPath,
                    ["PrivateServer:CacheDir"] = cacheDir,
                    ["PrivateServer:EnableRealtimeWebSocket"] = "true",
                });
            });
        });
    }

    [Fact]
    public async Task RealtimeNegotiate_ReturnsWebSocketsTransport()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        HttpResponseMessage resp = await client.PostAsync("/realtime/negotiate", new ByteArrayContent(Array.Empty<byte>()));
        resp.EnsureSuccessStatusCode();

        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(1, doc.RootElement.GetProperty("negotiateVersion").GetInt32());
        Assert.Contains(
            doc.RootElement.GetProperty("availableTransports").EnumerateArray(),
            t => t.GetProperty("transport").GetString() == "WebSockets");
    }

    [Fact]
    public async Task RealtimeWebSocket_CompletesSignalRHandshakeAndInvocation()
    {
        using var factory = CreateFactory();
        var wsClient = factory.Server.CreateWebSocketClient();

        using WebSocket ws = await wsClient.ConnectAsync(new Uri(factory.Server.BaseAddress, "realtime"), CancellationToken.None);

        // 1. Handshake
        byte[] hs = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
        await ws.SendAsync(hs, WebSocketMessageType.Text, true, CancellationToken.None);

        byte[] buf = new byte[1024];
        WebSocketReceiveResult r1 = await ws.ReceiveAsync(buf, CancellationToken.None);
        string ack = Encoding.UTF8.GetString(buf, 0, r1.Count);
        Assert.Equal("{}\u001e", ack);

        // 2. Invocation -> Completion
        byte[] inv = Encoding.UTF8.GetBytes("{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinGlobalChatAsync\",\"arguments\":[]}\u001e");
        await ws.SendAsync(inv, WebSocketMessageType.Text, true, CancellationToken.None);

        WebSocketReceiveResult r2 = await ws.ReceiveAsync(buf, CancellationToken.None);
        string comp = Encoding.UTF8.GetString(buf, 0, r2.Count).TrimEnd('\u001e');
        using JsonDocument compDoc = JsonDocument.Parse(comp);
        Assert.Equal(3, compDoc.RootElement.GetProperty("type").GetInt32());
        Assert.Equal("1", compDoc.RootElement.GetProperty("invocationId").GetString());
        Assert.True(compDoc.RootElement.GetProperty("result").GetBoolean());

        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    [Fact]
    public async Task RealtimeWebSocket_CompletesMessagePackHandshakeAndBinaryInvocation()
    {
        using var factory = CreateFactory();
        var wsClient = factory.Server.CreateWebSocketClient();

        using WebSocket ws = await wsClient.ConnectAsync(new Uri(factory.Server.BaseAddress, "realtime"), CancellationToken.None);

        // 1. MessagePack handshake (still JSON + 0x1e)
        byte[] hs = Encoding.UTF8.GetBytes("{\"protocol\":\"messagepack\",\"version\":1}\u001e");
        await ws.SendAsync(hs, WebSocketMessageType.Text, true, CancellationToken.None);

        byte[] buf = new byte[1024];
        WebSocketReceiveResult r1 = await ws.ReceiveAsync(buf, CancellationToken.None);
        Assert.Equal("{}\u001e", Encoding.UTF8.GetString(buf, 0, r1.Count));

        // 2. Binary SignalR MessagePack Invocation: [1, {}, "inv1", "JoinGlobalChatAsync", []]
        var opts = MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance);
        byte[] body = MessagePack.MessagePackSerializer.Serialize(
            new object?[] { 1, new Dictionary<string, string>(), "inv1", "JoinGlobalChatAsync", Array.Empty<object?>() },
            opts);
        byte[] framed = new byte[1 + body.Length];
        framed[0] = (byte)body.Length;
        Buffer.BlockCopy(body, 0, framed, 1, body.Length);
        await ws.SendAsync(framed, WebSocketMessageType.Binary, true, CancellationToken.None);

        WebSocketReceiveResult r2 = await ws.ReceiveAsync(buf, CancellationToken.None);
        Assert.Equal(WebSocketMessageType.Binary, r2.MessageType);
        int len = buf[0];
        var resp = MessagePack.MessagePackSerializer.Deserialize<object?[]>(new ReadOnlyMemory<byte>(buf, 1, len), opts);
        Assert.Equal(3, Convert.ToInt32(resp[0])); // Completion
        Assert.Equal("inv1", resp[2]?.ToString());
        Assert.Equal(2, Convert.ToInt32(resp[3])); // Void

        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }
}
