namespace Api.Services;

public interface ISopDocumentReader
{
    Task<(string Content, string SourceName)> ReadAsync(CancellationToken cancellationToken = default);
}

