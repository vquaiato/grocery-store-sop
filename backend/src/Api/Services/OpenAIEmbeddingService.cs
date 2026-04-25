using OpenAI.Embeddings;

namespace Api.Services;

public sealed class OpenAIEmbeddingService(EmbeddingClient embeddingClient) : IEmbeddingService
{
    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Text to embed must not be empty.", nameof(text));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var result = await embeddingClient.GenerateEmbeddingAsync(text, cancellationToken: cancellationToken);
        return result.Value.ToFloats().ToArray();
    }
}
