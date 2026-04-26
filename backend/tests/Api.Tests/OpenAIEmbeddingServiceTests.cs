using Api.Services.Infrastructure;
using Xunit;

namespace Api.Tests;

public sealed class OpenAIEmbeddingServiceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task EmbedAsync_throws_for_empty_or_whitespace_input(string text)
    {
        var service = new OpenAIEmbeddingService(embeddingClient: null!);

        await Assert.ThrowsAsync<ArgumentException>(() => service.EmbedAsync(text));
    }

    [Fact]
    public async Task EmbedAsync_throws_when_token_is_already_cancelled()
    {
        var service = new OpenAIEmbeddingService(embeddingClient: null!);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.EmbedAsync("anything", cts.Token));
    }

    [Fact]
    public async Task EmbedBatchAsync_returns_empty_for_empty_input()
    {
        var service = new OpenAIEmbeddingService(embeddingClient: null!);

        var result = await service.EmbedBatchAsync([]);

        Assert.Empty(result);
    }

    [Fact]
    public async Task EmbedBatchAsync_throws_for_whitespace_item()
    {
        var service = new OpenAIEmbeddingService(embeddingClient: null!);

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.EmbedBatchAsync(["valid", "  ", "also-valid"]));
    }

    [Fact]
    public async Task EmbedBatchAsync_throws_when_token_is_already_cancelled()
    {
        var service = new OpenAIEmbeddingService(embeddingClient: null!);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.EmbedBatchAsync(["a", "b"], cts.Token));
    }
}
