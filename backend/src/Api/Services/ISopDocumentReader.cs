namespace Api.Services;

public interface ISopDocumentReader
{
    Task<(string Content, string SourceName)> ReadAsync(
        string? sourcePathOverride,
        CancellationToken cancellationToken = default);
}

