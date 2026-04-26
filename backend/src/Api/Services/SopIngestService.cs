using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Api.Models;

namespace Api.Services;

public sealed class SopIngestService(
    ISopDocumentReader reader,
    IChunkingService chunker,
    IEmbeddingService embedder,
    IVectorStoreService store,
    IConfiguration configuration,
    IWebHostEnvironment environment) : IIngestService
{
    private static readonly JsonSerializerOptions MetaJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _vectorStorePath = ResolveArtifactPath(configuration, environment);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IngestResult> IngestAsync(bool forceReingest, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var (content, sourceName) = await reader.ReadAsync(cancellationToken);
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
                    Message: "Source unchanged; reused existing vector store.");
            }

            var chunks = await chunker.ChunkAsync(content, sourceName, cancellationToken);

            if (chunks.Count == 0)
            {
                await store.SaveAsync([], cancellationToken);
                await WriteMetaAsync(metaPath, new IngestMeta(sourceHash, sourceName, 0, DateTimeOffset.UtcNow), cancellationToken);
                return new IngestResult(
                    Reingested: true,
                    ChunksCreated: 0,
                    RecordsPersisted: 0,
                    SourcePath: sourceName,
                    VectorStorePath: _vectorStorePath,
                    Message: "Source produced no chunks; vector store cleared.");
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
                        : "Source changed; re-ingested.");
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

        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredPath));
    }

    private sealed record IngestMeta(
        string SourceHash,
        string Source,
        int ChunkCount,
        DateTimeOffset IngestedAt);
}
