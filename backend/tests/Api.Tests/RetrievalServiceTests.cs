using Api.Models;
using Api.Services.Infrastructure;
using Api.Services.Retrieval;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Api.Tests;

public sealed class RetrievalServiceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task RetrieveAsync_throws_for_empty_or_whitespace_query(string query)
    {
        var service = new RetrievalService(
            embedder: new StubEmbedder(),
            store: new StubStore([]),
            logger: NullLogger<RetrievalService>.Instance);

        await Assert.ThrowsAsync<ArgumentException>(() => service.RetrieveAsync(query, topK: 3));
    }

    [Fact]
    public async Task RetrieveAsync_returns_empty_result_when_store_is_empty()
    {
        var service = new RetrievalService(
            embedder: new StubEmbedder(),
            store: new StubStore([]),
            logger: NullLogger<RetrievalService>.Instance);

        var result = await service.RetrieveAsync("hours", topK: 3);

        Assert.Equal("hours", result.Query);
        Assert.Empty(result.Citations);
        Assert.Equal(string.Empty, result.ContextBlock);
    }

    [Fact]
    public async Task RetrieveAsync_returns_topK_in_descending_score_order()
    {
        var matches = new[]
        {
            Match("c", score: 0.1),
            Match("a", score: 0.9),
            Match("b", score: 0.5),
        };

        var service = new RetrievalService(
            embedder: new StubEmbedder(),
            store: new StubStore(matches),
            logger: NullLogger<RetrievalService>.Instance);

        var result = await service.RetrieveAsync("query", topK: 2);

        Assert.Equal(2, result.Citations.Count);
        Assert.Equal("a", result.Citations[0].ChunkId);
        Assert.Equal("b", result.Citations[1].ChunkId);
        Assert.True(result.Citations[0].Score >= result.Citations[1].Score);
    }

    [Fact]
    public async Task RetrieveAsync_formats_context_block_with_numbered_markers()
    {
        var matches = new[]
        {
            Match("a", score: 0.9, source: "SOP.md", headingPath: "Hours", chunkText: "chunk-a"),
            Match("b", score: 0.5, source: "SOP.md", headingPath: "Returns", chunkText: "chunk-b"),
        };

        var service = new RetrievalService(
            embedder: new StubEmbedder(),
            store: new StubStore(matches),
            logger: NullLogger<RetrievalService>.Instance);

        var result = await service.RetrieveAsync("query", topK: 5);

        Assert.Contains("[1] Source:", result.ContextBlock, StringComparison.Ordinal);
        Assert.Contains("[2] Source:", result.ContextBlock, StringComparison.Ordinal);
        Assert.Contains("chunk-a", result.ContextBlock, StringComparison.Ordinal);
        Assert.Contains("chunk-b", result.ContextBlock, StringComparison.Ordinal);
        Assert.Equal(1, result.Citations[0].Number);
        Assert.Equal(2, result.Citations[1].Number);
    }

    [Fact]
    public async Task RetrieveAsync_clamps_topK_within_bounds()
    {
        var matches = new[]
        {
            Match("a", score: 0.9),
            Match("b", score: 0.5),
            Match("c", score: 0.1),
        };

        var service = new RetrievalService(
            embedder: new StubEmbedder(),
            store: new StubStore(matches),
            logger: NullLogger<RetrievalService>.Instance);

        var low = await service.RetrieveAsync("query", topK: 0);
        Assert.Single(low.Citations);

        var high = await service.RetrieveAsync("query", topK: 1000);
        Assert.Equal(3, high.Citations.Count);
    }

    private static VectorSearchMatch Match(
        string id,
        double score,
        string source = "SOP.md",
        string headingPath = "H",
        string chunkText = "chunk")
    {
        return new VectorSearchMatch
        {
            Score = score,
            Record = new VectorRecord
            {
                Id = id,
                Source = source,
                ChunkText = chunkText,
                Embedding = [1, 0],
                Metadata = new Dictionary<string, string>
                {
                    ["headingPath"] = headingPath
                }
            }
        };
    }

    private sealed class StubEmbedder : IEmbeddingService
    {
        public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default) =>
            Task.FromResult(new[] { 1f, 0f });

        public Task<IReadOnlyList<float[]>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => new[] { 1f, 0f }).ToArray());
    }

    private sealed class StubStore(IReadOnlyList<VectorSearchMatch> matches) : IVectorStoreService
    {
        public Task<IReadOnlyList<VectorRecord>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<VectorRecord>>([]);

        public Task SaveAsync(IEnumerable<VectorRecord> records, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<VectorSearchMatch>> SearchAsync(
            float[] queryEmbedding,
            int topK,
            CancellationToken cancellationToken = default)
        {
            var result = matches
                .OrderByDescending(m => m.Score)
                .Take(topK)
                .ToList();
            return Task.FromResult<IReadOnlyList<VectorSearchMatch>>(result);
        }
    }

}

