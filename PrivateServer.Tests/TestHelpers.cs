using System.Collections.Concurrent;
using System.IO.Compression;
using MessagePack;
using MessagePack.Resolvers;
using Microsoft.Extensions.Logging;

namespace PrivateServer.Tests;

internal static class TestHelpers
{
    public static string WriteMasterDataFile(string path, IReadOnlyList<object?[]> masterRows, string version)
    {
        var package = new object[] { masterRows, version };
        byte[] msgpackBytes = MessagePackSerializer.Serialize(
            package,
            MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance));

        using var fs = File.Create(path);
        using var gzip = new GZipStream(fs, CompressionLevel.Fastest);
        gzip.Write(msgpackBytes, 0, msgpackBytes.Length);
        return path;
    }

    public static string WriteDefaultGachaMasterData(string path)
    {
        var masterRows = new List<object?[]>
        {
            new object?[] { 41, new object?[] { 100L, "Meru Momozono" } },
            new object?[] { 53, new object?[] { 100301L, 100L, true, "SSR Meru", 1, 3, 1, 1 } },
            new object?[] { 53, new object?[] { 101301L, 101L, true, "SSR Smart", 1, 3, 2, 2 } },
            new object?[] { 53, new object?[] { 125101L, 125L, true, "R Unit", 1, 1, 1, 1 } },
            new object?[] { 121, new object?[] { 1L, 1, "Standard Recruit", "", null, null, 7000, "1_005", "1_005", 1004, null, 2, false, null, 1L, 65531 } },
            new object?[] { 122, new object?[] { 15L, 1L, null, 1, 1, 1 } },
        };

        return WriteMasterDataFile(path, masterRows, "test_gacha_1");
    }
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);
    public void Dispose() { }

    private sealed class CapturingLogger(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => entries.Enqueue((logLevel, formatter(state, exception)));
    }
}
