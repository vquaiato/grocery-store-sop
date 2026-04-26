using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Models;
using Api.Services.Infrastructure;
using OpenAI.Chat;

namespace Api.Services.Tools;

public sealed class SopToolRegistry(
    ISopSectionsCatalog catalog,
    IVectorStoreService vectorStore) : IToolRegistryService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly Regex ChecklistItemRegex = new(
        @"^- \[[ xX]\]\s+(?<item>.+?)\s*$",
        RegexOptions.Compiled);

    private static readonly Regex PhaseHeadingRegex = new(
        @"^\*\*(?<phase>.+?)\*\*\s*$",
        RegexOptions.Compiled);

    private static readonly ChecklistSpec[] ChecklistSpecs =
    [
        new ChecklistSpec(
            Id: "opening",
            Label: "Opening Checklist",
            SourceSection: "2.2 Opening Checklist",
            DefaultPhaseLabel: "Checklist",
            Aliases: ["opening", "open", "start of day", "start-of-day"]),
        new ChecklistSpec(
            Id: "closing",
            Label: "Closing Checklist",
            SourceSection: "3.1 Closing Checklist",
            DefaultPhaseLabel: "Checklist",
            Aliases: ["closing", "close", "end of day", "end-of-day"]),
        new ChecklistSpec(
            Id: "receiving",
            Label: "Receiving Checklist",
            SourceSection: "8.2 Receiving Checklist",
            DefaultPhaseLabel: "Checklist",
            Aliases: ["receiving", "receive", "delivery", "receiving dock"])
    ];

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

    private static readonly ChatTool GetChecklistTool = ChatTool.CreateFunctionTool(
        functionName: "get_checklist",
        functionDescription:
        "Get a store operations checklist from the SOP. Supports opening, closing, and receiving. " +
        "Optionally filter by phase name such as 'At Opening Time' or 'At Close'.",
        functionParameters: BinaryData.FromString("""
        {
          "type": "object",
          "properties": {
            "checklistType": {
              "type": "string",
              "description": "Optional. Checklist type or alias such as opening, start-of-day, closing, or delivery."
            },
            "phase": {
              "type": "string",
              "description": "Optional. Phase label filter like 'At Opening Time'."
            }
          }
        }
        """),
        functionSchemaIsStrict: false);

    public IReadOnlyList<ChatTool> GetToolDefinitions() => [ListSectionsTool, GetChecklistTool];

    public async Task<string> ExecuteAsync(
        string toolName,
        string argumentsJson,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(toolName, "list_sop_sections", StringComparison.Ordinal))
        {
            return await ExecuteListSectionsAsync(argumentsJson, cancellationToken);
        }

        if (string.Equals(toolName, "get_checklist", StringComparison.Ordinal))
        {
            return await ExecuteGetChecklistAsync(argumentsJson, cancellationToken);
        }

        throw new InvalidOperationException($"Unknown tool '{toolName}'.");
    }

    private async Task<string> ExecuteListSectionsAsync(string argumentsJson, CancellationToken cancellationToken)
    {
        var args = ParseListSectionsArgs(argumentsJson);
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

    private async Task<string> ExecuteGetChecklistAsync(string argumentsJson, CancellationToken cancellationToken)
    {
        var args = ParseGetChecklistArgs(argumentsJson);
        var records = await vectorStore.LoadAsync(cancellationToken);
        var storeNotIngested = records.Count == 0;
        var checklistTypes = BuildChecklistTypeMenu();

        if (storeNotIngested)
        {
            return JsonSerializer.Serialize(new
            {
                resolved = false,
                query = args.ChecklistType,
                store_not_ingested = true,
                checklist_types = checklistTypes
            }, JsonOptions);
        }

        if (string.IsNullOrWhiteSpace(args.ChecklistType))
        {
            return JsonSerializer.Serialize(new
            {
                resolved = false,
                store_not_ingested = false,
                checklist_types = checklistTypes
            }, JsonOptions);
        }

        var spec = ResolveChecklistSpec(args.ChecklistType);
        if (spec is null)
        {
            return JsonSerializer.Serialize(new
            {
                resolved = false,
                query = args.ChecklistType,
                store_not_ingested = false,
                checklist_types = checklistTypes
            }, JsonOptions);
        }

        var candidates = records
            .Where(r => RecordMatchesChecklist(r, spec))
            .OrderBy(GetIndex)
            .ThenBy(static r => r.Id, StringComparer.Ordinal)
            .ToArray();

        if (candidates.Length == 0)
        {
            return JsonSerializer.Serialize(new
            {
                resolved = false,
                checklist_type = spec.Id,
                store_not_ingested = false,
                checklist_types = checklistTypes
            }, JsonOptions);
        }

        var phases = ExtractChecklistPhases(candidates, spec);
        if (phases.Count == 0)
        {
            return JsonSerializer.Serialize(new
            {
                resolved = false,
                checklist_type = spec.Id,
                store_not_ingested = false,
                checklist_types = checklistTypes
            }, JsonOptions);
        }

        var filteredPhases = FilterByPhase(phases, args.Phase);
        if (!string.IsNullOrWhiteSpace(args.Phase) && filteredPhases.Count == 0)
        {
            var available = phases.Select(static p => new
            {
                id = p.Id,
                label = p.Label
            }).ToArray();

            return JsonSerializer.Serialize(new
            {
                resolved = false,
                checklist_type = spec.Id,
                phase_query = args.Phase,
                available_phases = available
            }, JsonOptions);
        }

        var responsePhases = filteredPhases
            .Select(p => new
            {
                id = p.Id,
                label = p.Label,
                item_count = p.Items.Count,
                items = p.Items.Select((item, idx) => new
                {
                    order = idx + 1,
                    text = item
                }).ToArray()
            })
            .ToArray();

        return JsonSerializer.Serialize(new
        {
            resolved = true,
            checklist = new
            {
                id = spec.Id,
                label = spec.Label,
                aliases = spec.Aliases,
                sourceSection = spec.SourceSection,
                phases = responsePhases
            }
        }, JsonOptions);
    }

    private static object[] BuildChecklistTypeMenu() =>
        ChecklistSpecs
            .Select(static s => (object)new
            {
                id = s.Id,
                label = s.Label,
                aliases = s.Aliases,
                sourceSection = s.SourceSection
            })
            .ToArray();

    private static ChecklistSpec? ResolveChecklistSpec(string? checklistType)
    {
        if (string.IsNullOrWhiteSpace(checklistType))
        {
            return null;
        }

        var q = checklistType.Trim();
        for (var i = 0; i < ChecklistSpecs.Length; i++)
        {
            var spec = ChecklistSpecs[i];
            if (string.Equals(spec.Id, q, StringComparison.OrdinalIgnoreCase))
            {
                return spec;
            }

            for (var j = 0; j < spec.Aliases.Length; j++)
            {
                if (string.Equals(spec.Aliases[j], q, StringComparison.OrdinalIgnoreCase))
                {
                    return spec;
                }
            }
        }

        return null;
    }

    private static bool RecordMatchesChecklist(VectorRecord record, ChecklistSpec spec)
    {
        record.Metadata.TryGetValue("headingPath", out var headingPath);
        var content = record.ChunkText;

        return ContainsIgnoreCase(headingPath, spec.SourceSection) ||
               ContainsIgnoreCase(content, spec.SourceSection);
    }

    private static int GetIndex(VectorRecord record)
    {
        if (!record.Metadata.TryGetValue("index", out var idxRaw))
        {
            return int.MaxValue;
        }

        return int.TryParse(idxRaw, out var idx) ? idx : int.MaxValue;
    }

    private static List<ChecklistPhaseAccumulator> ExtractChecklistPhases(
        IReadOnlyList<VectorRecord> records,
        ChecklistSpec spec)
    {
        var phases = new List<ChecklistPhaseAccumulator>();
        var phaseById = new Dictionary<string, ChecklistPhaseAccumulator>(StringComparer.OrdinalIgnoreCase);
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        var currentPhase = EnsurePhase(spec.DefaultPhaseLabel);

        for (var i = 0; i < records.Count; i++)
        {
            var lines = records[i].ChunkText.Replace("\r\n", "\n").Split('\n');
            for (var j = 0; j < lines.Length; j++)
            {
                var line = lines[j].Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                var phaseMatch = PhaseHeadingRegex.Match(line);
                if (phaseMatch.Success)
                {
                    var label = phaseMatch.Groups["phase"].Value.Trim();
                    if (label.Length > 0)
                    {
                        currentPhase = EnsurePhase(label);
                    }

                    continue;
                }

                var itemMatch = ChecklistItemRegex.Match(line);
                if (!itemMatch.Success)
                {
                    continue;
                }

                var itemText = itemMatch.Groups["item"].Value.Trim();
                if (itemText.Length == 0)
                {
                    continue;
                }

                var dedupeKey = $"{spec.Id}|{currentPhase.Id}|{NormalizeForMatch(itemText)}";
                if (!seenKeys.Add(dedupeKey))
                {
                    continue;
                }

                currentPhase.Items.Add(itemText);
            }
        }

        return phases.Where(static p => p.Items.Count > 0).ToList();

        ChecklistPhaseAccumulator EnsurePhase(string label)
        {
            var phaseId = NormalizeId(label);
            if (phaseById.TryGetValue(phaseId, out var existing))
            {
                return existing;
            }

            var phase = new ChecklistPhaseAccumulator(phaseId, label);
            phaseById.Add(phaseId, phase);
            phases.Add(phase);
            return phase;
        }
    }

    private static List<ChecklistPhaseAccumulator> FilterByPhase(
        IReadOnlyList<ChecklistPhaseAccumulator> phases,
        string? phaseFilter)
    {
        if (string.IsNullOrWhiteSpace(phaseFilter))
        {
            return phases.ToList();
        }

        var query = phaseFilter.Trim();
        var queryId = NormalizeId(query);

        return phases.Where(p =>
                ContainsIgnoreCase(p.Label, query) ||
                p.Id.Contains(queryId, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static bool ContainsIgnoreCase(string? haystack, string needle) =>
        !string.IsNullOrWhiteSpace(haystack) &&
        haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeForMatch(string value)
    {
        var collapsedWhitespace = Regex.Replace(value, "\\s+", " ");
        return collapsedWhitespace.Trim().ToLowerInvariant();
    }

    private static string NormalizeId(string value)
    {
        var lower = value.Trim().ToLowerInvariant();
        lower = Regex.Replace(lower, @"[^a-z0-9]+", "_");
        return lower.Trim('_');
    }

    private static ListSectionsArgs ParseListSectionsArgs(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return new ListSectionsArgs(null);
        }

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new ListSectionsArgs(null);
            }

            if (doc.RootElement.TryGetProperty("groupId", out var g) && g.ValueKind == JsonValueKind.String)
            {
                return new ListSectionsArgs(g.GetString());
            }

            return new ListSectionsArgs(null);
        }
        catch (JsonException)
        {
            return new ListSectionsArgs(null);
        }
    }

    private static GetChecklistArgs ParseGetChecklistArgs(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return new GetChecklistArgs(null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new GetChecklistArgs(null, null);
            }

            var checklistType = TryGetString(doc.RootElement, "checklistType")
                                ?? TryGetString(doc.RootElement, "checklist_type");
            var phase = TryGetString(doc.RootElement, "phase");

            return new GetChecklistArgs(checklistType, phase);
        }
        catch (JsonException)
        {
            return new GetChecklistArgs(null, null);
        }
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private sealed record ListSectionsArgs(string? GroupId);

    private sealed record GetChecklistArgs(string? ChecklistType, string? Phase);

    private sealed record ChecklistSpec(
        string Id,
        string Label,
        string SourceSection,
        string DefaultPhaseLabel,
        string[] Aliases);

    private sealed class ChecklistPhaseAccumulator(string id, string label)
    {
        public string Id { get; } = id;

        public string Label { get; } = label;

        public List<string> Items { get; } = [];
    }
}
