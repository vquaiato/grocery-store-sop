namespace Api.Services.Retrieval;

public interface IRetrievalService
{
    Task<RetrievalResult> RetrieveAsync(
        string query,
        int topK,
        CancellationToken cancellationToken = default);
}

public sealed record RetrievalCitation(
    int Number,
    string ChunkId,
    string Source,
    string HeadingPath,
    string Snippet,
    double Score);

public sealed record RetrievalResult(
    string Query,
    IReadOnlyList<RetrievalCitation> Citations,
    string ContextBlock);

