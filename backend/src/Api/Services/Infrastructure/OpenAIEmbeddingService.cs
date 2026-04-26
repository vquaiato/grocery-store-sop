using OpenAI.Embeddings;

namespace Api.Services.Infrastructure;

public sealed class OpenAIEmbeddingService(EmbeddingClient embeddingClient) : IEmbeddingService
{
    private const int BatchSize = 64;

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

    public async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texts);

        if (texts.Count == 0)
            return [];

        for (var i = 0; i < texts.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(texts[i]))
            {
                throw new ArgumentException(
                    $"Text at index {i} is null or whitespace; all batch inputs must be non-empty.",
                    nameof(texts));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var results = new float[texts.Count][];

        for (var offset = 0; offset < texts.Count; offset += BatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var take = Math.Min(BatchSize, texts.Count - offset);
            var batch = new string[take];
            for (var i = 0; i < take; i++)
                batch[i] = texts[offset + i];

            var response = await embeddingClient.GenerateEmbeddingsAsync(batch, cancellationToken: cancellationToken);
            var collection = response.Value;

            if (collection.Count != take)
            {
                throw new InvalidOperationException(
                    $"Embedding response returned {collection.Count} vectors for {take} inputs.");
            }

            for (var i = 0; i < take; i++)
                results[offset + i] = collection[i].ToFloats().ToArray();
        }

        return results;
    }
}
