using Api.Models;
using Api.Services.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Api.Tests;

public sealed class FileVectorStoreServiceTests
{
    [Fact]
    public async Task SaveAsync_then_LoadAsync_roundtrips_records()
    {
        var tempDir = Directory.CreateTempSubdirectory("vector-store-tests-");
        try
        {
            var storePath = Path.Combine(tempDir.FullName, "Data", "vector-store.json");

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:VectorStoreJsonPath"] = storePath
                })
                .Build();

            var env = new FakeWebHostEnvironment(tempDir.FullName);

            var records =
                new List<VectorRecord>
                {
                    new()
                    {
                        Id = "a",
                        Source = "SOP.md",
                        ChunkText = "chunk-a",
                        Embedding = [1, 0],
                        Metadata = new Dictionary<string, string> { ["h"] = "A" }
                    },
                    new()
                    {
                        Id = "b",
                        Source = "SOP.md",
                        ChunkText = "chunk-b",
                        Embedding = [0, 1],
                        Metadata = new Dictionary<string, string> { ["h"] = "B" }
                    }
                };

            var writer = new FileVectorStoreService(config, env);
            await writer.SaveAsync(records);

            var reader = new FileVectorStoreService(config, env);
            var loaded = await reader.LoadAsync();

            Assert.Equal(2, loaded.Count);
            Assert.Contains(loaded, r => r.Id == "a" && r.ChunkText == "chunk-a");
            Assert.Contains(loaded, r => r.Id == "b" && r.ChunkText == "chunk-b");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SearchAsync_returns_topK_by_cosine_similarity()
    {
        var tempDir = Directory.CreateTempSubdirectory("vector-store-tests-");
        try
        {
            var storePath = Path.Combine(tempDir.FullName, "vector-store.json");
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:VectorStoreJsonPath"] = storePath
                })
                .Build();

            var env = new FakeWebHostEnvironment(tempDir.FullName);
            var store = new FileVectorStoreService(config, env);

            var records = new[]
            {
                new VectorRecord { Id = "x", ChunkText = "x", Embedding = [1, 0] },
                new VectorRecord { Id = "y", ChunkText = "y", Embedding = [0, 1] },
                new VectorRecord { Id = "z", ChunkText = "z", Embedding = [0.9f, 0.1f] },
            };

            await store.SaveAsync(records);

            var results = await store.SearchAsync([1, 0], topK: 2);
            Assert.Equal(2, results.Count);
            Assert.Equal("x", results[0].Record.Id);
            Assert.Equal("z", results[1].Record.Id);
            Assert.True(results[0].Score >= results[1].Score);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SearchAsync_handles_dimension_mismatch_by_scoring_zero()
    {
        var tempDir = Directory.CreateTempSubdirectory("vector-store-tests-");
        try
        {
            var storePath = Path.Combine(tempDir.FullName, "vector-store.json");
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:VectorStoreJsonPath"] = storePath
                })
                .Build();

            var env = new FakeWebHostEnvironment(tempDir.FullName);
            var store = new FileVectorStoreService(config, env);

            await store.SaveAsync(
            [
                new VectorRecord { Id = "good", Embedding = [1, 0] },
                new VectorRecord { Id = "bad-dims", Embedding = [1, 0, 0] },
                new VectorRecord { Id = "zero", Embedding = [0, 0] },
            ]);

            var results = await store.SearchAsync([1, 0], topK: 3);

            Assert.Equal(3, results.Count);
            Assert.Equal("good", results[0].Record.Id);

            var badDims = Assert.Single(results, r => r.Record.Id == "bad-dims");
            Assert.Equal(0.0, badDims.Score);

            var zero = Assert.Single(results, r => r.Record.Id == "zero");
            Assert.Equal(0.0, zero.Score);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private sealed class FakeWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Api.Tests";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

