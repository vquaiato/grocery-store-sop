using Api.Services.Infrastructure;
using Api.Services.Ingestion;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Api.Tests;

public sealed class SopIngestServiceTests
{
    private const string SampleMarkdown = """
        # Welcome

        Welcome paragraph with enough words to look like a real chunk.

        ## Hours

        We are open from nine to five every day except holidays.
        """;

    [Fact]
    public async Task IngestAsync_first_call_writes_records_and_meta()
    {
        await using var ctx = await IngestTestContext.CreateAsync(SampleMarkdown);

        var result = await ctx.Service.IngestAsync(sourcePath: null, forceReingest: false);

        Assert.True(result.Reingested);
        Assert.True(result.ChunksCreated > 0);
        Assert.Equal(result.ChunksCreated, result.RecordsPersisted);
        Assert.True(File.Exists(ctx.VectorStorePath));
        Assert.True(File.Exists(ctx.MetaPath));
        Assert.True(File.Exists(ctx.SectionsPath));

        var loaded = await ctx.Store.LoadAsync();
        Assert.Equal(result.RecordsPersisted, loaded.Count);
        Assert.All(loaded, r =>
        {
            Assert.NotEmpty(r.Embedding);
            Assert.NotEmpty(r.ChunkText);
            Assert.True(r.Metadata.ContainsKey("headingPath"));
            Assert.True(r.Metadata.ContainsKey("index"));
        });
    }

    [Fact]
    public async Task IngestAsync_second_call_without_force_skips_when_hash_matches()
    {
        await using var ctx = await IngestTestContext.CreateAsync(SampleMarkdown);

        var first = await ctx.Service.IngestAsync(sourcePath: null, forceReingest: false);
        var batchCallsAfterFirst = ctx.Embedder.BatchCallCount;
        var sectionsLastWrite = File.GetLastWriteTimeUtc(ctx.SectionsPath);

        var second = await ctx.Service.IngestAsync(sourcePath: null, forceReingest: false);

        Assert.True(first.Reingested);
        Assert.False(second.Reingested);
        Assert.Equal(first.RecordsPersisted, second.RecordsPersisted);
        Assert.Equal(batchCallsAfterFirst, ctx.Embedder.BatchCallCount);
        Assert.Equal(sectionsLastWrite, File.GetLastWriteTimeUtc(ctx.SectionsPath));
    }

    [Fact]
    public async Task IngestAsync_reingests_when_source_content_changes()
    {
        await using var ctx = await IngestTestContext.CreateAsync(SampleMarkdown);

        var first = await ctx.Service.IngestAsync(sourcePath: null, forceReingest: false);
        Assert.True(first.Reingested);

        await ctx.OverwriteSourceAsync(SampleMarkdown + "\n\n## Extra\n\nNew section after edit.\n");

        var second = await ctx.Service.IngestAsync(sourcePath: null, forceReingest: false);

        Assert.True(second.Reingested);
        Assert.True(second.ChunksCreated >= first.ChunksCreated);
    }

    [Fact]
    public async Task IngestAsync_force_reingests_even_when_hash_matches()
    {
        await using var ctx = await IngestTestContext.CreateAsync(SampleMarkdown);

        var first = await ctx.Service.IngestAsync(sourcePath: null, forceReingest: false);
        Assert.True(first.Reingested);

        var batchCallsAfterFirst = ctx.Embedder.BatchCallCount;
        var sectionsLastWrite = File.GetLastWriteTimeUtc(ctx.SectionsPath);

        var second = await ctx.Service.IngestAsync(sourcePath: null, forceReingest: true);

        Assert.True(second.Reingested);
        Assert.True(ctx.Embedder.BatchCallCount > batchCallsAfterFirst);
        Assert.True(File.GetLastWriteTimeUtc(ctx.SectionsPath) >= sectionsLastWrite);
    }

    [Fact]
    public async Task IngestAsync_serializes_concurrent_calls()
    {
        await using var ctx = await IngestTestContext.CreateAsync(SampleMarkdown);

        var task1 = Task.Run(() => ctx.Service.IngestAsync(sourcePath: null, forceReingest: false));
        var task2 = Task.Run(() => ctx.Service.IngestAsync(sourcePath: null, forceReingest: false));

        var results = await Task.WhenAll(task1, task2);

        Assert.Equal(1, results.Count(r => r.Reingested));
        Assert.Equal(1, results.Count(r => !r.Reingested));
        Assert.Equal(1, ctx.Embedder.BatchCallCount);
    }

    private sealed class IngestTestContext : IAsyncDisposable
    {
        public required SopIngestService Service { get; init; }
        public required FileVectorStoreService Store { get; init; }
        public required CountingStubEmbedder Embedder { get; init; }
        public required string VectorStorePath { get; init; }
        public required string MetaPath { get; init; }
        public required string SectionsPath { get; init; }
        public required string SourcePath { get; init; }
        public required DirectoryInfo TempDir { get; init; }

        public Task OverwriteSourceAsync(string content) =>
            File.WriteAllTextAsync(SourcePath, content);

        public static async Task<IngestTestContext> CreateAsync(string sourceContent)
        {
            var tempDir = Directory.CreateTempSubdirectory("sop-ingest-tests-");

            var sourceRelative = Path.Combine("knowledge-base", "Sample.md");
            var sourceAbsolute = Path.Combine(tempDir.FullName, sourceRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(sourceAbsolute)!);
            await File.WriteAllTextAsync(sourceAbsolute, sourceContent);

            var storeRelative = Path.Combine("Data", "vector-store.json");
            var storeAbsolute = Path.Combine(tempDir.FullName, storeRelative);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:SourceDocumentPath"] = sourceRelative,
                    ["Challenge:VectorStoreJsonPath"] = storeRelative
                })
                .Build();

            var hostEnv = new FakeHostEnvironment(tempDir.FullName);
            var webEnv = new FakeWebHostEnvironment(tempDir.FullName);

            var reader = new FileSopDocumentReader(hostEnv, config);
            var chunker = new MarkdownChunkingService();
            var embedder = new CountingStubEmbedder();
            var store = new FileVectorStoreService(config, webEnv);
            var generator = new SopSectionsGenerator(new StubChatCompleter(), NullLogger<SopSectionsGenerator>.Instance);

            var service = new SopIngestService(reader, chunker, embedder, store, generator, config, webEnv);

            return new IngestTestContext
            {
                Service = service,
                Store = store,
                Embedder = embedder,
                VectorStorePath = storeAbsolute,
                MetaPath = storeAbsolute + ".meta.json",
                SectionsPath = storeAbsolute + ".sections.json",
                SourcePath = sourceAbsolute,
                TempDir = tempDir
            };
        }

        public ValueTask DisposeAsync()
        {
            try
            {
                TempDir.Delete(recursive: true);
            }
            catch
            {
                // best-effort cleanup on Windows file locks etc.
            }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubChatCompleter : IChatCompleter
    {
        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<OpenAI.Chat.ChatMessage> messages,
            OpenAI.Chat.ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            // Minimal valid payload with no groups; tests only assert file existence/mtime.
            return Task.FromResult(new ChatCompletionOutcome("{\"groups\":[]}", []));
        }
    }

    private sealed class CountingStubEmbedder : IEmbeddingService
    {
        private int _batchCalls;

        public int BatchCallCount => Volatile.Read(ref _batchCalls);

        public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default) =>
            Task.FromResult(DeterministicVector(text));

        public Task<IReadOnlyList<float[]>> EmbedBatchAsync(
            IReadOnlyList<string> texts,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _batchCalls);
            var vectors = new float[texts.Count][];
            for (var i = 0; i < texts.Count; i++)
            {
                vectors[i] = DeterministicVector(texts[i]);
            }
            return Task.FromResult<IReadOnlyList<float[]>>(vectors);
        }

        private static float[] DeterministicVector(string text)
        {
            var hash = text.GetHashCode(StringComparison.Ordinal);
            return
            [
                ((hash & 0xFF) - 128) / 128f,
                (((hash >> 8) & 0xFF) - 128) / 128f,
                (((hash >> 16) & 0xFF) - 128) / 128f,
                (((hash >> 24) & 0xFF) - 128) / 128f
            ];
        }
    }

    private sealed class FakeHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Api.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Api.Tests";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
