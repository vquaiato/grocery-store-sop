namespace Api.Services;

public interface IIngestService
{
    Task<IngestResult> IngestAsync(
        string? sourcePath,
        bool forceReingest,
        CancellationToken cancellationToken = default);
}

public sealed record IngestResult(
    bool Reingested,
    int ChunksCreated,
    int RecordsPersisted,
    string SourcePath,
    string VectorStorePath,
    string Message,
    string SectionsPath = "");
