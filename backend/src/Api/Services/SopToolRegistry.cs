using System.Text.Json;
using OpenAI.Chat;

namespace Api.Services;

public sealed class SopToolRegistry(ISopSectionsCatalog catalog) : IToolRegistryService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly ChatTool ListSectionsTool = ChatTool.CreateFunctionTool(
        functionName: "list_sop_sections",
        functionDescription:
        "List SOP sections in a grouped menu for discovery questions like 'what can you help me with?'. " +
        "Optionally drill into a group by id, section number, or free text like 'stock'.",
        functionParameters: BinaryData.FromString("""
        {
          "type": "object",
          "properties": {
            "groupId": {
              "type": "string",
              "description": "Optional. Group id from the menu, a section number like '7', or any free text like 'stock'."
            }
          }
        }
        """),
        functionSchemaIsStrict: false);

    public IReadOnlyList<ChatTool> GetToolDefinitions() => [ListSectionsTool];

    public async Task<string> ExecuteAsync(
        string toolName,
        string argumentsJson,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(toolName, "list_sop_sections", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Unknown tool '{toolName}'.");
        }

        var args = ParseArgs(argumentsJson);
        var groups = await catalog.GetGroupsAsync(cancellationToken);
        var storeNotIngested = groups.Count == 0;

        if (string.IsNullOrWhiteSpace(args.GroupId))
        {
            var menuGroups = groups.Select(static g => new
            {
                id = g.Id,
                label = g.Label,
                description = g.Description
            }).ToArray();

            return JsonSerializer.Serialize(new
            {
                resolved = false,
                store_not_ingested = storeNotIngested,
                groups = menuGroups
            }, JsonOptions);
        }

        var resolved = catalog.Resolve(args.GroupId, groups);
        if (resolved is null)
        {
            var menuGroups = groups.Select(static g => new
            {
                id = g.Id,
                label = g.Label,
                description = g.Description
            }).ToArray();

            return JsonSerializer.Serialize(new
            {
                resolved = false,
                query = args.GroupId,
                store_not_ingested = storeNotIngested,
                groups = menuGroups
            }, JsonOptions);
        }

        var sections = resolved.SectionHeadings
            .Select(static h =>
            {
                var number = h.Split('.', 2)[0].Trim();
                return new { number, heading = h };
            })
            .ToArray();

        return JsonSerializer.Serialize(new
        {
            resolved = true,
            group = new
            {
                id = resolved.Id,
                label = resolved.Label,
                description = resolved.Description,
                keywords = resolved.Keywords,
                sectionNumbers = resolved.SectionNumbers
            },
            sections
        }, JsonOptions);
    }

    private static Args ParseArgs(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return new Args(null);
        }

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new Args(null);
            }

            if (doc.RootElement.TryGetProperty("groupId", out var g) && g.ValueKind == JsonValueKind.String)
            {
                return new Args(g.GetString());
            }

            return new Args(null);
        }
        catch (JsonException)
        {
            return new Args(null);
        }
    }

    private sealed record Args(string? GroupId);
}

