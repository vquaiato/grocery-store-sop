using Api.Services;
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
}
