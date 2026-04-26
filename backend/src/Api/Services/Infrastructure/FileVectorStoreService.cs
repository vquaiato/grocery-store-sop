using System.Text.Json;
using Api.Models;

namespace Api.Services.Infrastructure;

public sealed class FileVectorStoreService(IConfiguration configuration, IWebHostEnvironment environment) : IVectorStoreService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _artifactPath = ResolveArtifactPath(configuration, environment);
    private readonly SemaphoreSlim _gate = new(1, 1);

    private List<VectorRecord>? _cache;

    public async Task<IReadOnlyList<VectorRecord>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cache is not null)
            {
                return _cache;
            }

            if (!File.Exists(_artifactPath))
            {
                _cache = [];
                return _cache;
            }

            await using var stream = File.OpenRead(_artifactPath);
            var records = await JsonSerializer.DeserializeAsync<List<VectorRecord>>(stream, JsonOptions, cancellationToken)
                          ?? [];
            _cache = records;
            return _cache;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(IEnumerable<VectorRecord> records, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);

        var list = records.ToList();

        var directory = Path.GetDirectoryName(_artifactPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{_artifactPath}.{Guid.NewGuid():N}.tmp";

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, list, JsonOptions, cancellationToken);
            }

            if (File.Exists(_artifactPath))
            {
                File.Replace(tempPath, _artifactPath, destinationBackupFileName: null);
            }
            else
            {
                File.Move(tempPath, _artifactPath);
            }

            _cache = list;
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // best-effort cleanup
            }

            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<VectorSearchMatch>> SearchAsync(float[] queryEmbedding, int topK, CancellationToken cancellationToken = default)
    {
        if (queryEmbedding is null || queryEmbedding.Length == 0)
        {
            return [];
        }

        topK = Math.Clamp(topK, 1, 50);

        var records = await LoadAsync(cancellationToken);
        if (records.Count == 0)
        {
            return [];
        }

        var matches = new List<VectorSearchMatch>(Math.Min(topK, records.Count));

        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var score = VectorMath.CosineSimilarity(queryEmbedding, record.Embedding);

            matches.Add(new VectorSearchMatch
            {
                Record = record,
                Score = score
            });
        }

        return matches
            .OrderByDescending(m => m.Score)
            .Take(topK)
            .ToList();
    }

    private static string ResolveArtifactPath(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var configuredPath = configuration["Challenge:VectorStoreJsonPath"] ?? "Data/vector-store.json";
        configuredPath = PathNormalization.NormalizeConfiguredPath(configuredPath);

        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredPath));
    }
}