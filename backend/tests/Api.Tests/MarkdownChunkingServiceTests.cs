using Api.Services.Ingestion;
using Xunit;

namespace Api.Tests;

public sealed class MarkdownChunkingServiceTests
{
    [Fact]
    public async Task ChunkAsync_splits_on_headings_and_sets_source_and_indices()
    {
        var md = """
                 # Title
                 Intro paragraph.

                 ## Section_A
                 First section text.

                 ## Section_B
                 Second section text.
                 """;

        var service = new MarkdownChunkingService();
        var chunks = await service.ChunkAsync(md, sourceName: "SOP.md");

        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, c => Assert.Equal("SOP.md", c.Source));
        Assert.Equal(0, chunks[0].Index);
        Assert.Equal(chunks.Count - 1, chunks[^1].Index);
        Assert.Contains("# Title", chunks[0].Content);
        Assert.False(string.IsNullOrWhiteSpace(chunks[0].HeadingPath));
    }

    [Fact]
    public async Task ChunkAsync_splits_large_sections_into_multiple_chunks()
    {
        var bigParagraph = new string('a', 10000);
        var md = $"# Big\n\n{bigParagraph}\n";

        var service = new MarkdownChunkingService();
        var chunks = await service.ChunkAsync(md, sourceName: "SOP.md");

        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 2200));
    }

    [Fact]
    public async Task ChunkAsync_skips_table_of_contents_section()
    {
        var md = """
                 # Ops Manual

                 ## Table of Contents
                 1. Intro
                 2. Safety

                 ## Intro
                 Intro body.
                 """;

        var service = new MarkdownChunkingService();
        var chunks = await service.ChunkAsync(md, sourceName: "SOP.md");

        Assert.DoesNotContain(chunks, c => c.HeadingPath.Contains("Table of Contents"));
        Assert.Contains(chunks, c => c.HeadingPath.Contains("Intro"));
    }

    [Fact]
    public async Task ChunkAsync_does_not_stall_when_overlap_is_misconfigured()
    {
        var md = $"# Big\n{new string('a', 5000)}";

        var service = new MarkdownChunkingService(maxChunkChars: 300, overlapChars: 10_000);
        var chunks = await service.ChunkAsync(md, sourceName: "SOP.md");

        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, c => Assert.InRange(c.Content.Length, 1, 350));

        for (var i = 0; i < chunks.Count; i++)
            Assert.Equal(i, chunks[i].Index);
    }
}

