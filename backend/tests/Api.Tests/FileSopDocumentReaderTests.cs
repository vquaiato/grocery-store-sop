using Api.Services.Ingestion;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace Api.Tests;

public sealed class FileSopDocumentReaderTests
{
    [Fact]
    public async Task ReadAsync_with_relative_path_is_anchored_to_content_root()
    {
        var tempDir = Directory.CreateTempSubdirectory("sop-reader-tests-");
        try
        {
            var relativePath = Path.Combine("knowledge-base", "Grocery_Store_SOP.md");
            var filePath = Path.Combine(tempDir.FullName, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await File.WriteAllTextAsync(filePath, "hello-from-relative");

            var hostEnv = new FakeHostEnvironment(tempDir.FullName);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:SourceDocumentPath"] = relativePath,
                })
                .Build();

            var reader = new FileSopDocumentReader(hostEnv, config);
            var (content, sourceName) = await reader.ReadAsync(sourcePathOverride: null);

            Assert.Equal("hello-from-relative", content);
            Assert.Equal("Grocery_Store_SOP.md", sourceName);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ReadAsync_with_absolute_path_reads_file_and_source_name_is_filename()
    {
        var tempDir = Directory.CreateTempSubdirectory("sop-reader-tests-");
        try
        {
            var filePath = Path.Combine(tempDir.FullName, "SOP.md");
            await File.WriteAllTextAsync(filePath, "hello-from-absolute");

            var hostEnv = new FakeHostEnvironment(contentRootPath: "/does-not-matter");
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:SourceDocumentPath"] = filePath,
                })
                .Build();

            var reader = new FileSopDocumentReader(hostEnv, config);
            var (content, sourceName) = await reader.ReadAsync(sourcePathOverride: null);

            Assert.Equal("hello-from-absolute", content);
            Assert.Equal("SOP.md", sourceName);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ReadAsync_when_file_does_not_exist_throws_file_not_found()
    {
        var tempDir = Directory.CreateTempSubdirectory("sop-reader-tests-");
        try
        {
            var missingRelativePath = Path.Combine("knowledge-base", "missing.md");
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "knowledge-base"));

            var hostEnv = new FakeHostEnvironment(tempDir.FullName);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Challenge:SourceDocumentPath"] = missingRelativePath,
                })
                .Build();

            var reader = new FileSopDocumentReader(hostEnv, config);

            var ex = await Assert.ThrowsAsync<FileNotFoundException>(() => reader.ReadAsync(sourcePathOverride: null));
            Assert.EndsWith(Path.Combine("knowledge-base", "missing.md"), ex.FileName);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private sealed class FakeHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Api.Tests";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = default!;
    }
}

