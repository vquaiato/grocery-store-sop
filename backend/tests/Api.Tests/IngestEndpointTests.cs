using System.Net;
using System.Net.Http.Json;
using Api.Contracts;
using Api.Services.Infrastructure;
using Api.Services.Ingestion;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Api.Tests;

public sealed class IngestEndpointTests
{
    private const string SampleMarkdown = """
        # Welcome

        Hello world.

        ## Hours

        We are open 9-5.
        """;

    [Fact]
    public async Task Post_ingest_returns_200_with_real_counts_and_isPlaceholder_false()
    {
        var tempDir = Directory.CreateTempSubdirectory("ingest-endpoint-tests-");
        try
        {
            var sourcePath = Path.Combine(tempDir.FullName, "SOP.md");
            await File.WriteAllTextAsync(sourcePath, SampleMarkdown);

            var storePath = Path.Combine(tempDir.FullName, "vector-store.json");

            var embedder = new CountingStubEmbedder();

            await using var factory = CreateFactory(sourcePath, storePath, embedder);
            using var client = factory.CreateClient();

            using var response = await client.PostAsJsonAsync(
                "/api/ingest",
                new IngestRequest { ForceReingest = false });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content.ReadFromJsonAsync<IngestResponse>();
            Assert.NotNull(body);
            Assert.True(body!.Accepted);
            Assert.False(body.IsPlaceholder);
            Assert.True(body.ChunksCreated > 0);
            Assert.Equal(body.ChunksCreated, body.RecordsPersisted);
            Assert.False(string.IsNullOrWhiteSpace(body.SourcePath));
            Assert.False(string.IsNullOrWhiteSpace(body.VectorStorePath));
            Assert.True(File.Exists(storePath));
            Assert.True(File.Exists(storePath + ".meta.json"));
            Assert.Equal(1, embedder.BatchCallCount);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Post_ingest_with_forceReingest_replays_pipeline()
    {
        var tempDir = Directory.CreateTempSubdirectory("ingest-endpoint-tests-");
        try
        {
            var sourcePath = Path.Combine(tempDir.FullName, "SOP.md");
            await File.WriteAllTextAsync(sourcePath, SampleMarkdown);

            var storePath = Path.Combine(tempDir.FullName, "vector-store.json");

            var embedder = new CountingStubEmbedder();

            await using var factory = CreateFactory(sourcePath, storePath, embedder);
            using var client = factory.CreateClient();

            using var first = await client.PostAsJsonAsync(
                "/api/ingest",
                new IngestRequest { ForceReingest = false });
            first.EnsureSuccessStatusCode();

            Assert.Equal(1, embedder.BatchCallCount);

            using var second = await client.PostAsJsonAsync(
                "/api/ingest",
                new IngestRequest { ForceReingest = true });
            second.EnsureSuccessStatusCode();

            Assert.Equal(2, embedder.BatchCallCount);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string sourcePath,
        string storePath,
        IEmbeddingService embedder)
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["OpenAI:ApiKey"] = "test-key",
                        ["OpenAI:ChatModel"] = "gpt-4o-mini",
                        ["OpenAI:EmbeddingModel"] = "text-embedding-3-small",
                        ["Challenge:SourceDocumentPath"] = sourcePath,
                        ["Challenge:VectorStoreJsonPath"] = storePath
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IEmbeddingService>();
                    services.AddSingleton(embedder);

                    services.AddSingleton<SopSectionsGenerator>(_ =>
                        new SopSectionsGenerator(new StubChatCompleter(), NullLogger<SopSectionsGenerator>.Instance));
                });
            });
    }

    private sealed class CountingStubEmbedder : IEmbeddingService
    {
        private int _batchCalls;
        public int BatchCallCount => Volatile.Read(ref _batchCalls);
        private static readonly float[] result = [1f, 0f, 0f, 0f];

        public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default) =>
            Task.FromResult(result);

        public Task<IReadOnlyList<float[]>> EmbedBatchAsync(
            IReadOnlyList<string> texts,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _batchCalls);
            var vectors = new float[texts.Count][];
            for (var i = 0; i < texts.Count; i++)
                vectors[i] = [1f, 0f, 0f, 0f];

            return Task.FromResult<IReadOnlyList<float[]>>(vectors);
        }
    }

    private sealed class StubChatCompleter : IChatCompleter
    {
        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<OpenAI.Chat.ChatMessage> messages,
            OpenAI.Chat.ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatCompletionOutcome("{\"groups\":[]}", []));
        }
    }
}

