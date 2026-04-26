using System.Text;

namespace Api.Services;

public sealed class FileSopDocumentReader(IHostEnvironment hostEnvironment, IConfiguration configuration) : ISopDocumentReader
{
    public async Task<(string Content, string SourceName)> ReadAsync(
        string? sourcePathOverride,
        CancellationToken cancellationToken = default)
    {
        var configuredPath = !string.IsNullOrWhiteSpace(sourcePathOverride)
            ? sourcePathOverride
            : configuration["Challenge:SourceDocumentPath"];
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException("Challenge:SourceDocumentPath is not set.");
        }

        var absolutePath = ResolveAbsolutePath(hostEnvironment.ContentRootPath, configuredPath);

        var content = await File.ReadAllTextAsync(absolutePath, Encoding.UTF8, cancellationToken);
        return (content, Path.GetFileName(absolutePath));
    }

    private static string ResolveAbsolutePath(string contentRootPath, string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        // Primary: interpret relative paths as anchored to ContentRootPath.
        var attempted = new List<string>();
        var candidate = Path.GetFullPath(Path.Combine(contentRootPath, configuredPath));
        attempted.Add(candidate);
        if (File.Exists(candidate))
        {
            return candidate;
        }

        // If the file isn't found, try again by stripping leading "../" segments one-by-one.
        // This makes the default path resilient to different launch working directories/content roots
        // (e.g. running from `backend/` vs `backend/src/Api/`).
        var remaining = configuredPath.Replace('\\', '/');
        var stripCount = 0;
        while (remaining.StartsWith("../", StringComparison.Ordinal) && stripCount < 10)
        {
            remaining = remaining[3..];
            stripCount++;

            candidate = Path.GetFullPath(Path.Combine(contentRootPath, remaining));
            attempted.Add(candidate);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            $"SOP source file not found. ContentRootPath='{contentRootPath}'. ConfiguredPath='{configuredPath}'. " +
            $"Tried: {string.Join(" | ", attempted)}",
            attempted[0]);
    }
}

