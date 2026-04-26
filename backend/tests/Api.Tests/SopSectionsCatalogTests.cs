using Api.Services.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Api.Tests;

public sealed class SopSectionsCatalogTests
{
    [Fact]
    public async Task GetGroupsAsync_returns_empty_when_file_missing()
    {
        var tempDir = Directory.CreateTempSubdirectory("sections-catalog-tests-");
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:VectorStoreJsonPath"] = Path.Combine("Data", "vector-store.json")
                })
                .Build();

            var env = new FakeWebHostEnvironment(tempDir.FullName);
            var catalog = new SopSectionsCatalog(config, env, NullLogger<SopSectionsCatalog>.Instance);

            var groups = await catalog.GetGroupsAsync();
            Assert.Empty(groups);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Resolve_matches_by_exact_id()
    {
        List<SopGroup> groups =
        [
            new SopGroup("inventory_receiving", "Inventory & Receiving", "desc", ["stock"], ["7", "8"], ["7. Inventory Management"]),
        ];

        var resolved = new SopSectionsCatalogStub().Resolve("inventory_receiving", groups);
        Assert.NotNull(resolved);
        Assert.Equal("inventory_receiving", resolved!.Id);
    }

    [Fact]
    public void Resolve_matches_by_section_number()
    {
        List<SopGroup> groups =
        [
            new SopGroup("inventory_receiving", "Inventory & Receiving", "desc", ["stock"], ["7", "8"], ["7. Inventory Management"]),
        ];

        var resolved = new SopSectionsCatalogStub().Resolve("8", groups);
        Assert.NotNull(resolved);
        Assert.Equal("inventory_receiving", resolved!.Id);
    }

    [Fact]
    public void Resolve_matches_by_label_substring()
    {
        List<SopGroup> groups =
        [
            new SopGroup("cash", "Cash & POS", "desc", ["register"], ["6"], ["6. Cash Handling & Point of Sale (POS)"]),
        ];

        var resolved = new SopSectionsCatalogStub().Resolve("pos", groups);
        Assert.NotNull(resolved);
        Assert.Equal("cash", resolved!.Id);
    }

    [Fact]
    public void Resolve_matches_by_keyword_case_insensitive()
    {
        List<SopGroup> groups =
        [
            new SopGroup("inventory_receiving", "Inventory & Receiving", "desc", ["stock"], ["7", "8"], ["7. Inventory Management"]),
        ];

        var resolved = new SopSectionsCatalogStub().Resolve("How do I STOCK shelves?", groups);
        Assert.NotNull(resolved);
        Assert.Equal("inventory_receiving", resolved!.Id);
    }

    [Fact]
    public void Resolve_returns_null_when_no_match()
    {
        List<SopGroup> groups =
        [
            new SopGroup("inventory_receiving", "Inventory & Receiving", "desc", ["stock"], ["7", "8"], ["7. Inventory Management"]),
        ];

        var resolved = new SopSectionsCatalogStub().Resolve("bananas", groups);
        Assert.Null(resolved);
    }

    // We don't want to couple these unit tests to file caching;
    // use a thin stub that exercises the resolve logic via the real implementation contract.
    private sealed class SopSectionsCatalogStub : ISopSectionsCatalog
    {
        private readonly SopSectionsCatalog _impl;

        public SopSectionsCatalogStub()
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
            var env = new FakeWebHostEnvironment(Directory.GetCurrentDirectory());
            _impl = new SopSectionsCatalog(config, env, NullLogger<SopSectionsCatalog>.Instance);
        }

        public Task<IReadOnlyList<SopGroup>> GetGroupsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SopGroup>>([]);

        public SopGroup? Resolve(string query, IReadOnlyList<SopGroup> groups) => _impl.Resolve(query, groups);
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

