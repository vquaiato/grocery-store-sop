using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Models;
using Api.Services.Infrastructure;
using Api.Services.Tools;

namespace Api.Services.Ingestion;

public sealed class SopIngestService(
    FileSopDocumentReader reader,
    MarkdownChunkingService chunker,
    IEmbeddingService embedder,
    IVectorStoreService store,
    SopSectionsGenerator sectionsGenerator,
    IConfiguration configuration,
    IWebHostEnvironment environment)
{
    private static readonly JsonSerializerOptions MetaJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _vectorStorePath = ResolveArtifactPath(configuration, environment);
    private readonly string _sectionsPath = ResolveArtifactPath(configuration, environment) + ".sections.json";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IngestResult> IngestAsync(
        string? sourcePath,
        bool forceReingest,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var (content, sourceName) = await reader.ReadAsync(sourcePath, cancellationToken);
            var sourceHash = ComputeSha256Hex(content);
            var metaPath = GetMetaPath(_vectorStorePath);
            var existingMeta = await TryReadMetaAsync(metaPath, cancellationToken);
            var existingRecords = await store.LoadAsync(cancellationToken);

            var hashMatches = existingMeta is not null
                && string.Equals(existingMeta.SourceHash, sourceHash, StringComparison.Ordinal);
            var storeHasRecords = existingRecords.Count > 0;

            if (!forceReingest && hashMatches && storeHasRecords)
            {
                return new IngestResult(
                    Reingested: false,
                    ChunksCreated: existingRecords.Count,
                    RecordsPersisted: existingRecords.Count,
                    SourcePath: sourceName,
                    VectorStorePath: _vectorStorePath,
                    Message: "Source unchanged; reused existing vector store.",
                    SectionsPath: _sectionsPath);
            }

            var chunks = await chunker.ChunkAsync(content, sourceName, cancellationToken);

            if (chunks.Count == 0)
            {
                await store.SaveAsync([], cancellationToken);
                await WriteMetaAsync(metaPath, new IngestMeta(sourceHash, sourceName, 0, DateTimeOffset.UtcNow), cancellationToken);
                await WriteSectionsAsync(_sectionsPath, new SectionsPayload([]), cancellationToken);
                return new IngestResult(
                    Reingested: true,
                    ChunksCreated: 0,
                    RecordsPersisted: 0,
                    SourcePath: sourceName,
                    VectorStorePath: _vectorStorePath,
                    Message: "Source produced no chunks; vector store cleared.",
                    SectionsPath: _sectionsPath);
            }

            var texts = new string[chunks.Count];
            for (var i = 0; i < chunks.Count; i++)
            {
                texts[i] = chunks[i].Content;
            }

            var embeddings = await embedder.EmbedBatchAsync(texts, cancellationToken);
            if (embeddings.Count != chunks.Count)
            {
                throw new InvalidOperationException(
                    $"Embedding count mismatch: expected {chunks.Count}, got {embeddings.Count}.");
            }

            var records = new List<VectorRecord>(chunks.Count);
            for (var i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                records.Add(new VectorRecord
                {
                    Id = chunk.Id,
                    Source = chunk.Source,
                    ChunkText = chunk.Content,
                    Embedding = embeddings[i],
                    Metadata = new Dictionary<string, string>
                    {
                        ["headingPath"] = chunk.HeadingPath,
                        ["index"] = chunk.Index.ToString()
                    }
                });
            }

            await store.SaveAsync(records, cancellationToken);
            await WriteMetaAsync(
                metaPath,
                new IngestMeta(sourceHash, sourceName, records.Count, DateTimeOffset.UtcNow),
                cancellationToken);

            var groups = await sectionsGenerator.GenerateAsync(chunks, cancellationToken);
            var sectionsPayload = BuildSectionsPayload(groups, chunks);
            await WriteSectionsAsync(_sectionsPath, sectionsPayload, cancellationToken);

            return new IngestResult(
                Reingested: true,
                ChunksCreated: chunks.Count,
                RecordsPersisted: records.Count,
                SourcePath: sourceName,
                VectorStorePath: _vectorStorePath,
                Message: forceReingest
                    ? "Force re-ingest complete."
                    : hashMatches
                        ? "Vector store was empty; re-ingested from source."
                        : "Source changed; re-ingested.",
                SectionsPath: _sectionsPath);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<IngestMeta?> TryReadMetaAsync(string metaPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(metaPath))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(metaPath);
            return await JsonSerializer.DeserializeAsync<IngestMeta>(stream, MetaJsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task WriteMetaAsync(string metaPath, IngestMeta meta, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(metaPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{metaPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, meta, MetaJsonOptions, cancellationToken);
            }

            File.Move(tempPath, metaPath, overwrite: true);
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
        }
    }

    private static string GetMetaPath(string vectorStorePath) => vectorStorePath + ".meta.json";

    private static string ComputeSha256Hex(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string ResolveArtifactPath(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var configuredPath = configuration["Challenge:VectorStoreJsonPath"] ?? "Data/vector-store.json";
        configuredPath = PathNormalization.NormalizeConfiguredPath(configuredPath);

        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredPath));
    }

    private sealed record IngestMeta(
        string SourceHash,
        string Source,
        int ChunkCount,
        DateTimeOffset IngestedAt);

    private static async Task WriteSectionsAsync(string sectionsPath, SectionsPayload payload, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(sectionsPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{sectionsPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, payload, MetaJsonOptions, cancellationToken);
            }

            File.Move(tempPath, sectionsPath, overwrite: true);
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
        }
    }

    private static SectionsPayload BuildSectionsPayload(
        IReadOnlyList<SopGroup> groups,
        IReadOnlyList<Api.Models.TextChunk> chunks)
    {
        if (groups.Count == 0)
        {
            return new SectionsPayload([]);
        }

        var headingByNumber = ExtractH2NumberToHeading(chunks);
        var hydrated = new List<SopGroup>(groups.Count);

        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var headings = new List<string>(g.SectionNumbers.Count);
            for (var j = 0; j < g.SectionNumbers.Count; j++)
            {
                if (headingByNumber.TryGetValue(g.SectionNumbers[j], out var h))
                {
                    headings.Add(h);
                }
            }

            hydrated.Add(g with { SectionHeadings = headings });
        }

        return new SectionsPayload(hydrated);
    }

    private static Dictionary<string, string> ExtractH2NumberToHeading(IReadOnlyList<Api.Models.TextChunk> chunks)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var h2 = new Regex(@"^##\s+(?<heading>(?<num>\\d+)\\.\\s+.+?)\\s*$", RegexOptions.Multiline);

        for (var i = 0; i < chunks.Count; i++)
        {
            var content = chunks[i].Content;
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            foreach (Match m in h2.Matches(content))
            {
                var num = m.Groups["num"].Value;
                var heading = m.Groups["heading"].Value.Trim();
                if (num.Length == 0 || heading.Length == 0)
                {
                    continue;
                }

                map.TryAdd(num, heading);
            }
        }

        return map;
    }

    private sealed record SectionsPayload(IReadOnlyList<SopGroup> Groups);
}

public sealed record IngestResult(
    bool Reingested,
    int ChunksCreated,
    int RecordsPersisted,
    string SourcePath,
    string VectorStorePath,
    string Message,
    string SectionsPath = "");
