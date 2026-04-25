using System.Text;

namespace Api.Services;

public sealed class FileSopDocumentReader(IHostEnvironment hostEnvironment, IConfiguration configuration) : ISopDocumentReader
{
    public async Task<(string Content, string SourceName)> ReadAsync(CancellationToken cancellationToken = default)
    {
        var configuredPath = configuration["Challenge:SourceDocumentPath"];
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException("Challenge:SourceDocumentPath is not set.");
        }

        var absolutePath = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(hostEnvironment.ContentRootPath, configuredPath));

        var content = await File.ReadAllTextAsync(absolutePath, Encoding.UTF8, cancellationToken);
        return (content, Path.GetFileName(absolutePath));
    }
}

