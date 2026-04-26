using System.Text.Json;
using Api.Models;
using Api.Services.Infrastructure;
using Api.Services.Tools;
using Xunit;

namespace Api.Tests;

public sealed class SopToolRegistryTests
{
    [Fact]
    public void GetToolDefinitions_includes_list_and_checklist_tools()
    {
        var registry = CreateRegistry(groups: [], records: []);

        var defs = registry.GetToolDefinitions();

        Assert.Equal(2, defs.Count);
    }

    [Fact]
    public async Task ExecuteAsync_get_checklist_returns_unresolved_when_store_not_ingested()
    {
        var registry = CreateRegistry(groups: [], records: []);

        var json = await registry.ExecuteAsync("get_checklist", "{}");
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.GetProperty("resolved").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("store_not_ingested").GetBoolean());
        Assert.Equal(3, doc.RootElement.GetProperty("checklist_types").GetArrayLength());
    }

    [Fact]
    public async Task ExecuteAsync_get_checklist_returns_unresolved_for_unknown_type()
    {
        var registry = CreateRegistry(groups: [], records: BuildChecklistRecords());

        var json = await registry.ExecuteAsync("get_checklist", "{\"checklistType\":\"foobar\"}");
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.GetProperty("resolved").GetBoolean());
        Assert.Equal("foobar", doc.RootElement.GetProperty("query").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("checklist_types").GetArrayLength());
    }

    [Fact]
    public async Task ExecuteAsync_get_checklist_resolves_opening_by_alias_and_dedupes_overlap()
    {
        var registry = CreateRegistry(groups: [], records: BuildChecklistRecords());

        var json = await registry.ExecuteAsync("get_checklist", "{\"checklistType\":\"start-of-day\"}");
        using var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("resolved").GetBoolean());

        var checklist = doc.RootElement.GetProperty("checklist");
        Assert.Equal("opening", checklist.GetProperty("id").GetString());

        var phases = checklist.GetProperty("phases");
        Assert.Equal(2, phases.GetArrayLength());
        Assert.Equal("Arrival - 45 Minutes Before Opening", phases[0].GetProperty("label").GetString());
        Assert.Equal("At Opening Time", phases[1].GetProperty("label").GetString());

        // Duplicate across overlapping chunks should be removed.
        Assert.Equal(2, phases[0].GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task ExecuteAsync_get_checklist_resolves_receiving_by_delivery_alias()
    {
        var registry = CreateRegistry(groups: [], records: BuildChecklistRecords());

        var json = await registry.ExecuteAsync("get_checklist", "{\"checklistType\":\"delivery\"}");
        using var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("resolved").GetBoolean());

        var checklist = doc.RootElement.GetProperty("checklist");
        Assert.Equal("receiving", checklist.GetProperty("id").GetString());

        var phases = checklist.GetProperty("phases");
        Assert.Single(phases.EnumerateArray());
        Assert.Equal("Checklist", phases[0].GetProperty("label").GetString());
        Assert.Equal(2, phases[0].GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task ExecuteAsync_get_checklist_returns_all_closing_phases_in_order()
    {
        var registry = CreateRegistry(groups: [], records: BuildChecklistRecords());

        var json = await registry.ExecuteAsync("get_checklist", "{\"checklistType\":\"closing\"}");
        using var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("resolved").GetBoolean());

        var phases = doc.RootElement.GetProperty("checklist").GetProperty("phases");
        Assert.Equal(3, phases.GetArrayLength());
        Assert.Equal("Two Hours Before Close", phases[0].GetProperty("label").GetString());
        Assert.Equal("30 Minutes Before Close", phases[1].GetProperty("label").GetString());
        Assert.Equal("At Close", phases[2].GetProperty("label").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_get_checklist_filters_by_phase()
    {
        var registry = CreateRegistry(groups: [], records: BuildChecklistRecords());

        var json = await registry.ExecuteAsync("get_checklist", "{\"checklistType\":\"opening\",\"phase\":\"At Opening Time\"}");
        using var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("resolved").GetBoolean());

        var phases = doc.RootElement.GetProperty("checklist").GetProperty("phases");
        Assert.Single(phases.EnumerateArray());
        Assert.Equal("At Opening Time", phases[0].GetProperty("label").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_get_checklist_returns_unresolved_when_phase_filter_has_no_match()
    {
        var registry = CreateRegistry(groups: [], records: BuildChecklistRecords());

        var json = await registry.ExecuteAsync("get_checklist", "{\"checklistType\":\"opening\",\"phase\":\"night\"}");
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.GetProperty("resolved").GetBoolean());
        Assert.Equal("night", doc.RootElement.GetProperty("phase_query").GetString());
        Assert.True(doc.RootElement.GetProperty("available_phases").GetArrayLength() >= 1);
    }

    [Fact]
    public async Task ExecuteAsync_list_sop_sections_behavior_still_works()
    {
        var groups =
            new List<SopGroup>
            {
                new(
                    "inventory_receiving",
                    "Inventory & Receiving",
                    "desc",
                    ["stock"],
                    ["7", "8"],
                    ["7. Inventory Management", "8. Receiving & Stocking"])
            };

        var registry = CreateRegistry(groups, BuildChecklistRecords());

        var json = await registry.ExecuteAsync("list_sop_sections", "{\"groupId\":\"inventory_receiving\"}");
        using var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("resolved").GetBoolean());
        Assert.Equal("inventory_receiving", doc.RootElement.GetProperty("group").GetProperty("id").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("sections").GetArrayLength());
    }

    private static SopToolRegistry CreateRegistry(IReadOnlyList<SopGroup> groups, IReadOnlyList<VectorRecord> records)
    {
        return new SopToolRegistry(new StubSectionsCatalog(groups), new StubVectorStoreService(records));
    }

    private static IReadOnlyList<VectorRecord> BuildChecklistRecords()
    {
        return
        [
            new VectorRecord
            {
                Id = "open-1",
                Source = "SOP.md",
                ChunkText = """
                            ### 2.2 Opening Checklist (Manager on Duty)

                            **Arrival - 45 Minutes Before Opening**
                            - [ ] Arrive at store, disarm security alarm
                            - [ ] Conduct a walk-through of the entire store
                            """,
                Metadata = new Dictionary<string, string>
                {
                    ["headingPath"] = "2. Store Hours & Opening Procedures > 2.2 Opening Checklist (Manager on Duty)",
                    ["index"] = "10"
                }
            },
            new VectorRecord
            {
                Id = "open-2",
                Source = "SOP.md",
                ChunkText = """
                            ### 2.2 Opening Checklist (Manager on Duty)
                            - [ ] Arrive at store, disarm security alarm

                            **At Opening Time**
                            - [ ] Unlock main entrance doors
                            - [ ] Confirm all scheduled staff are at their posts
                            """,
                Metadata = new Dictionary<string, string>
                {
                    ["headingPath"] = "2. Store Hours & Opening Procedures > 2.2 Opening Checklist (Manager on Duty)",
                    ["index"] = "11"
                }
            },
            new VectorRecord
            {
                Id = "close-1",
                Source = "SOP.md",
                ChunkText = """
                            ### 3.1 Closing Checklist (Manager on Duty)
                            **Two Hours Before Close**
                            - [ ] Review sales performance vs. daily goals
                            **30 Minutes Before Close**
                            - [ ] Announce store closing to customers over PA system
                            **At Close**
                            - [ ] Lock entrance doors once all customers have exited
                            """,
                Metadata = new Dictionary<string, string>
                {
                    ["headingPath"] = "3. Closing Procedures > 3.1 Closing Checklist (Manager on Duty)",
                    ["index"] = "20"
                }
            },
            new VectorRecord
            {
                Id = "recv-1",
                Source = "SOP.md",
                ChunkText = """
                            ### 8.2 Receiving Checklist
                            - [ ] Verify driver ID and delivery manifest before unloading
                            - [ ] Check product quantities against the purchase order
                            """,
                Metadata = new Dictionary<string, string>
                {
                    ["headingPath"] = "8. Receiving & Stocking > 8.2 Receiving Checklist",
                    ["index"] = "30"
                }
            },
            new VectorRecord
            {
                Id = "other-1",
                Source = "SOP.md",
                ChunkText = "### 9.1 Core Food Safety Principles\n- Wash hands",
                Metadata = new Dictionary<string, string>
                {
                    ["headingPath"] = "9. Food Safety & Handling > 9.1 Core Food Safety Principles",
                    ["index"] = "40"
                }
            }
        ];
    }

    private sealed class StubSectionsCatalog(IReadOnlyList<SopGroup> groups) : ISopSectionsCatalog
    {
        public Task<IReadOnlyList<SopGroup>> GetGroupsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(groups);

        public SopGroup? Resolve(string query, IReadOnlyList<SopGroup> groups)
        {
            for (var i = 0; i < groups.Count; i++)
            {
                if (string.Equals(groups[i].Id, query, StringComparison.OrdinalIgnoreCase))
                {
                    return groups[i];
                }
            }

            return null;
        }
    }

    private sealed class StubVectorStoreService(IReadOnlyList<VectorRecord> records) : IVectorStoreService
    {
        public Task<IReadOnlyList<VectorRecord>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(records);

        public Task SaveAsync(IEnumerable<VectorRecord> records, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<VectorSearchMatch>> SearchAsync(float[] queryEmbedding, int topK, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<VectorSearchMatch>>([]);
    }
}
