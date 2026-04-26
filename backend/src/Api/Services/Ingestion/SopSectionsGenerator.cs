using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Models;
using Api.Services.Infrastructure;
using Api.Services.Tools;
using OpenAI.Chat;

namespace Api.Services.Ingestion;

public sealed class SopSectionsGenerator(
    IChatCompleter completer,
    ILogger<SopSectionsGenerator> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly Regex H2Regex = new(
        @"^##\s+(?<title>.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public async Task<IReadOnlyList<SopGroup>> GenerateAsync(
        IReadOnlyList<TextChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);

        var sectionHeadings = ExtractDistinctSectionHeadings(chunks);
        if (sectionHeadings.Count == 0)
        {
            return [];
        }

        var headingsBlock = string.Join("\n", sectionHeadings.Select(static h => $"- {h}"));

        var messages = new List<ChatMessage>
        {
            new SystemChatMessage(
                "You are generating a grouped menu for a grocery store SOP. " +
                "Return ONLY valid JSON with the shape {\"groups\":[...]} and no additional text. " +
                "Create 6-8 groups. Each group must include: id (snake_case), label, description, keywords (3-8 items), sectionNumbers (array of strings like \"7\"). " +
                "Only use sectionNumbers that exist in the provided section heading list."),
            new UserChatMessage(
                "SOP top-level sections (H2):\n" +
                headingsBlock +
                "\n\nNow generate the grouped menu JSON.")
        };

        var options = new ChatCompletionOptions
        {
            Temperature = 0.1f
        };

        try
        {
            var outcome = await completer.CompleteAsync(messages, options, cancellationToken);
            var text = outcome.Text;
            var payload = JsonSerializer.Deserialize<GroupsPayload>(text, JsonOptions);
            return payload?.Groups ?? [];
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Failed to parse generated SOP section groups JSON.");
            return [];
        }
    }

    private static List<string> ExtractDistinctSectionHeadings(IReadOnlyList<TextChunk> chunks)
    {
        var headings = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < chunks.Count; i++)
        {
            var content = chunks[i].Content;
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            foreach (Match match in H2Regex.Matches(content))
            {
                var title = match.Groups["title"].Value.Trim();
                if (title.Length == 0)
                {
                    continue;
                }

                // Skip TOC
                if (title.Contains("Table of Contents", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Only keep numbered top-level sections like "7. Inventory Management"
                if (!char.IsDigit(title[0]))
                {
                    continue;
                }

                if (seen.Add(title))
                {
                    headings.Add(title);
                }
            }
        }

        return headings;
    }

    private sealed class GroupsPayload
    {
        public List<SopGroup> Groups { get; init; } = [];
    }
}

