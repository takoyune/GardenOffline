using System.Net;
using System.Text;
using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class AccountSceneSyncTests : IDisposable
{
    private readonly string _tempDir;

    public AccountSceneSyncTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GardenSandboxSyncTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_WhenUserDeclinesConsent_DoesNotReadTokenOrCallNetwork()
    {
        bool tokenCalled = false;
        var input = new StringReader("n\n");
        var output = new StringWriter();

        AccountSceneSync.SyncReport report = await AccountSceneSync.RunAsync(
            Path.Combine(_tempDir, "master_data.bin"),
            Path.Combine(_tempDir, "scenes"),
            Path.Combine(_tempDir, "upload"),
            () => { tokenCalled = true; return "secret"; },
            autoConsent: false,
            input: input,
            output: output);

        Assert.False(report.Consented);
        Assert.False(tokenCalled);
    }

    [Fact]
    public async Task RunAsync_DownloadsOwnedScenes_AndExportsMissingFromCommunityRepo()
    {
        string masterPath = TestHelpers.WriteMasterDataFile(
            Path.Combine(_tempDir, "master_data.bin"),
            new object?[][]
            {
                new object?[] { 13, new object?[] { 40000201L, 400002L, 1, 1, false, "Test Scene 1" } },
                new object?[] { 13, new object?[] { 50001102L, 500011L, 2, 2, true, "Test Scene 2" } },
            },
            "test_v1");
        string scenesDir = Path.Combine(_tempDir, "cache", "episode_scenes");
        string uploadDir = Path.Combine(_tempDir, "scenes_to_upload");
        byte[] expectedBin = { 0x91, 0x95, 0x01, 0xCE, 0x02, 0x62, 0x5E, 0xC1 };

        var handler = new MockHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            if (url.EndsWith("/api/Account/erolabs/auth", StringComparison.Ordinal))
            {
                return MsgPackOkResponse(new object?[] { new object?[] { 1, "auth-tok", false }, false, true, 2L, "U1", true, 50 });
            }
            if (url.EndsWith("/api/worlds/2/login", StringComparison.Ordinal))
            {
                return MsgPackOkResponse(new object?[] { 1, "sess-tok", false });
            }
            if (url.EndsWith("/api/episode/scenes/40000201/dataSource", StringComparison.Ordinal))
            {
                return MsgPackOkResponse(new object?[] { "en/master-data/scenes/40000201.bin?sv=test" });
            }
            if (url.EndsWith("/api/episode/scenes/50001102/dataSource", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }
            if (url.Contains("en/master-data/scenes/40000201.bin", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(expectedBin) };
            }
            if (req.Method == HttpMethod.Head && url.EndsWith("/40000201.bin", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        AccountSceneSync.SyncReport report = await AccountSceneSync.RunAsync(
            masterPath,
            scenesDir,
            uploadDir,
            () => "registry-access-token",
            handler: handler,
            autoConsent: true,
            output: new StringWriter(),
            backendUrl: "https://api.example",
            privateCdnUrl: "https://cdn.example/",
            communityScenesUrl: "https://community.example/scenes/");

        Assert.True(report.Consented);
        Assert.Equal(2, report.TotalScenes);
        Assert.Equal(1, report.Downloaded);
        Assert.Equal(1, report.Unavailable);
        Assert.Equal(1, report.ExportedForUpload);
        Assert.Equal(expectedBin, File.ReadAllBytes(Path.Combine(scenesDir, "40000201.bin")));
        Assert.Equal(expectedBin, File.ReadAllBytes(Path.Combine(uploadDir, "40000201.bin")));
    }

    private static HttpResponseMessage MsgPackOkResponse(object? result)
    {
        byte[] bytes = ApiEnvelope.Encode(ApiResponse<object?>.Ok(result));
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes),
        };
    }

    private sealed class MockHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(fn(request));
    }
}
