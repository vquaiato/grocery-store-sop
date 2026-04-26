using Api.Services.Infrastructure;

namespace Api.Services.Retrieval;

public sealed class RetrievalService(
    IEmbeddingService embedder,
    IVectorStoreService store,
    ILogger<RetrievalService> logger) : IRetrievalService
{
    public async Task<RetrievalResult> RetrieveAsync(
        string query,
        int topK,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new ArgumentException("Query must not be empty.", nameof(query));
        }

        topK = Math.Clamp(topK, 1, 20);

        var queryEmbedding = await embedder.EmbedAsync(query, cancellationToken);
        var matches = await store.SearchAsync(queryEmbedding, topK, cancellationToken);

        if (matches.Count == 0)
        {
            logger.LogInformation(
                "Retrieval returned no matches. queryLength={QueryLength} topK={TopK}",
                query.Length,
                topK);

            // TODO(production): emit a metric (e.g. retrieval_empty_total) so engineers can alert on this,
            // instead of surfacing UI errors that drive support pressure.
            return new RetrievalResult(query, [], string.Empty);
        }

        var citations = new List<RetrievalCitation>(matches.Count);
        var blocks = new List<string>(matches.Count);

        for (var i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            var record = match.Record;

            var headingPath = record.Metadata.TryGetValue("headingPath", out var hp)
                ? hp
                : string.Empty;

            var number = i + 1;
            citations.Add(new RetrievalCitation(
                Number: number,
                ChunkId: record.Id,
                Source: record.Source,
                HeadingPath: headingPath,
                Snippet: record.ChunkText,
                Score: match.Score));

            var sourceLine = string.IsNullOrWhiteSpace(headingPath)
                ? $"[{number}] Source: {record.Source}"
                : $"[{number}] Source: {record.Source} > {headingPath}";

            blocks.Add($"{sourceLine}\n{record.ChunkText.TrimEnd()}");
        }

        var contextBlock = string.Join("\n\n", blocks);

        return new RetrievalResult(query, citations, contextBlock);
    }
}

