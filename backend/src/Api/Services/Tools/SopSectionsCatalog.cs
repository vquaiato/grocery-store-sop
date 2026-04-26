using System.Text.Json;
using Api.Services.Infrastructure;

namespace Api.Services.Tools;

public sealed class SopSectionsCatalog(
    IConfiguration configuration,
    IWebHostEnvironment environment,
    ILogger<SopSectionsCatalog> logger) : ISopSectionsCatalog
{
    private static readonly JsonSerializerOptions SectionsJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _sectionsPath = ResolveSectionsPath(configuration, environment);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _cachedLastWriteUtc;
    private IReadOnlyList<SopGroup> _cachedGroups = [];

    public async Task<IReadOnlyList<SopGroup>> GetGroupsAsync(CancellationToken cancellationToken = default)
    {
        var lastWriteUtc = TryGetLastWriteUtc(_sectionsPath);

        if (lastWriteUtc is null)
        {
            return [];
        }

        if (_cachedLastWriteUtc is not null && lastWriteUtc == _cachedLastWriteUtc)
        {
            return _cachedGroups;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            lastWriteUtc = TryGetLastWriteUtc(_sectionsPath);
            if (lastWriteUtc is null)
            {
                _cachedLastWriteUtc = null;
                _cachedGroups = [];
                return [];
            }

            if (_cachedLastWriteUtc is not null && lastWriteUtc == _cachedLastWriteUtc)
            {
                return _cachedGroups;
            }

            var groups = await TryReadGroupsAsync(_sectionsPath, cancellationToken);
            _cachedGroups = groups;
            _cachedLastWriteUtc = lastWriteUtc;
            return _cachedGroups;
        }
        finally
        {
            _gate.Release();
        }
    }

    public SopGroup? Resolve(string query, IReadOnlyList<SopGroup> groups)
    {
        if (string.IsNullOrWhiteSpace(query) || groups.Count == 0)
        {
            return null;
        }

        var q = query.Trim();
        var qLower = q.ToLowerInvariant();

        // 1) exact id match
        for (var i = 0; i < groups.Count; i++)
        {
            if (string.Equals(groups[i].Id, q, StringComparison.OrdinalIgnoreCase))
            {
                return groups[i];
            }
        }

        // 2) exact section number match (e.g. "7")
        for (var i = 0; i < groups.Count; i++)
        {
            var nums = groups[i].SectionNumbers;
            for (var j = 0; j < nums.Count; j++)
            {
                if (string.Equals(nums[j], q, StringComparison.OrdinalIgnoreCase))
                {
                    return groups[i];
                }
            }
        }

        // 3) label/description substring
        for (var i = 0; i < groups.Count; i++)
        {
            if (groups[i].Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                groups[i].Description.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                return groups[i];
            }
        }

        // 4) keyword substring (free text like "stock")
        for (var i = 0; i < groups.Count; i++)
        {
            var keywords = groups[i].Keywords;
            for (var j = 0; j < keywords.Count; j++)
            {
                var kw = keywords[j];
                if (string.IsNullOrWhiteSpace(kw))
                {
                    continue;
                }

                if (qLower.Contains(kw.Trim().ToLowerInvariant(), StringComparison.Ordinal) ||
                    kw.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    return groups[i];
                }
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<SopGroup>> TryReadGroupsAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            var payload = await JsonSerializer.DeserializeAsync<SectionsPayload>(stream, SectionsJsonOptions, cancellationToken);
            return payload?.Groups ?? [];
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Failed to parse SOP sections file. path={SectionsPath}", path);
            return [];
        }
    }

    private static DateTimeOffset? TryGetLastWriteUtc(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return File.GetLastWriteTimeUtc(path);
        }
        catch
        {
            return null;
        }
    }

    private static string ResolveSectionsPath(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var configuredPath = configuration["Challenge:VectorStoreJsonPath"] ?? "Data/vector-store.json";
        configuredPath = PathNormalization.NormalizeConfiguredPath(configuredPath);
        var vectorStorePath = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredPath));

        return vectorStorePath + ".sections.json";
    }

    private sealed class SectionsPayload
    {
        public List<SopGroup> Groups { get; init; } = [];
    }
}

