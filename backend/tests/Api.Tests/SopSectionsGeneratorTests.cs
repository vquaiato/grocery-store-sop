using Api.Models;
using Api.Services.Infrastructure;
using Api.Services.Ingestion;
using Api.Services.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI.Chat;
using Xunit;

namespace Api.Tests;

public sealed class SopSectionsGeneratorTests
{
    [Fact]
    public async Task GenerateAsync_parses_valid_json()
    {
        var completer = new StubCompleter("""
        {
          "groups": [
            {
              "id": "inventory_receiving",
              "label": "Inventory & Receiving",
              "description": "desc",
              "keywords": ["stock"],
              "sectionNumbers": ["7"],
              "sectionHeadings": []
            }
          ]
        }
        """);

        var generator = new SopSectionsGenerator(completer, NullLogger<SopSectionsGenerator>.Instance);
        List<TextChunk> chunks =
        [
            new TextChunk
            {
                Source = "SOP",
                HeadingPath = "7. Inventory Management",
                Content = "## 7. Inventory Management\n\nText"
            },
        ];

        var groups = await generator.GenerateAsync(chunks);
        Assert.Single(groups);
        Assert.Equal("inventory_receiving", groups[0].Id);
        Assert.Equal("7", groups[0].SectionNumbers[0]);
    }

    [Fact]
    public async Task GenerateAsync_returns_empty_on_malformed_json()
    {
        var completer = new StubCompleter("not-json");
        var generator = new SopSectionsGenerator(completer, NullLogger<SopSectionsGenerator>.Instance);
        List<TextChunk> chunks =
        [
            new TextChunk
            {
                Source = "SOP",
                HeadingPath = "7. Inventory Management",
                Content = "## 7. Inventory Management\n\nText"
            },
        ];

        var groups = await generator.GenerateAsync(chunks);
        Assert.Empty(groups);
    }

    private sealed class StubCompleter(string text) : IChatCompleter
    {
        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatCompletionOutcome(text, []));
        }
    }
}

