using Api.Contracts;
using Api.Services.Infrastructure;
using Api.Services.Retrieval;
using Api.Services.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI.Chat;
using Xunit;

namespace Api.Tests;

public sealed class OpenAIRetrievalChatServiceTests
{
    [Fact]
    public async Task GenerateResponseAsync_uses_latest_user_message_for_retrieval()
    {
        var retrieval = new CapturingRetrievalService();
        var completer = new StubChatCompleter("ok");
        var tools = new StubToolRegistryService();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest
        {
            ConversationId = "c1",
            Messages =
            [
                new ChatMessageDto { Role = "user", Content = "first" },
                new ChatMessageDto { Role = "assistant", Content = "ack" },
                new ChatMessageDto { Role = "user", Content = "second" }
            ]
        };

        _ = await service.GenerateResponseAsync(request);

        Assert.Equal("second", retrieval.LastQuery);
        Assert.Equal(5, retrieval.LastTopK);
    }

    [Fact]
    public async Task GenerateResponseAsync_filters_citations_to_those_referenced_in_answer()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(
                Query: "q",
                Citations:
                [
                    new RetrievalCitation(1, "id1", "src1", "H1", "chunk1", 0.9),
                    new RetrievalCitation(2, "id2", "src2", "H2", "chunk2", 0.8),
                    new RetrievalCitation(3, "id3", "src3", "", "chunk3", 0.7),
                ],
                ContextBlock: "[1] Source: src1\nchunk1\n\n[2] Source: src2\nchunk2\n\n[3] Source: src3\nchunk3")
        };

        var completer = new StubChatCompleter("Answer uses [1] and [3].");
        var tools = new StubToolRegistryService();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest { Messages = [new ChatMessageDto { Role = "user", Content = "q" }] };
        var response = await service.GenerateResponseAsync(request);

        Assert.Equal("ok", response.Status);
        Assert.False(response.IsPlaceholder);
        Assert.Equal(2, response.Citations.Count);
        Assert.Equal(1, response.Citations[0].Number);
        Assert.Equal("src1", response.Citations[0].Source);
        Assert.Equal(3, response.Citations[1].Number);
        Assert.Equal("src3", response.Citations[1].Source);
    }

    [Fact]
    public async Task GenerateResponseAsync_returns_no_citations_when_model_cites_none()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(
                Query: "q",
                Citations: [new RetrievalCitation(1, "id1", "src1", "H1", "chunk1", 0.9)],
                ContextBlock: "[1] Source: src1\nchunk1")
        };

        var completer = new StubChatCompleter("No markers here.");
        var tools = new StubToolRegistryService();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest { Messages = [new ChatMessageDto { Role = "user", Content = "q" }] };
        var response = await service.GenerateResponseAsync(request);

        Assert.Empty(response.Citations);
    }

    [Fact]
    public async Task GenerateResponseAsync_returns_polite_no_data_message_when_retrieval_is_empty()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(Query: "q", Citations: [], ContextBlock: string.Empty)
        };

        var completer = new CapturingChatCompleter("I don't have that in the SOP.");
        var tools = new StubToolRegistryService();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest { Messages = [new ChatMessageDto { Role = "user", Content = "q" }] };
        var response = await service.GenerateResponseAsync(request);

        Assert.Empty(response.Citations);
        Assert.Equal("I don't have that in the SOP.", response.AssistantMessage);
        Assert.Contains(completer.LastMessages!, m => m is SystemChatMessage sm && sm.Content[0].Text.Contains("No SOP context is available", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GenerateResponseAsync_dedupes_repeated_markers()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(
                Query: "q",
                Citations: [new RetrievalCitation(1, "id1", "src1", "", "chunk1", 0.9)],
                ContextBlock: "[1] Source: src1\nchunk1")
        };

        var completer = new StubChatCompleter("Ref [1] and again [1].");
        var tools = new StubToolRegistryService();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest { Messages = [new ChatMessageDto { Role = "user", Content = "q" }] };
        var response = await service.GenerateResponseAsync(request);

        Assert.Single(response.Citations);
        Assert.Equal(1, response.Citations[0].Number);
    }

    [Fact]
    public async Task GenerateResponseAsync_ignores_invalid_marker_numbers()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(
                Query: "q",
                Citations: [new RetrievalCitation(1, "id1", "src1", "", "chunk1", 0.9)],
                ContextBlock: "[1] Source: src1\nchunk1")
        };

        var completer = new StubChatCompleter("Ref [99] only.");
        var tools = new StubToolRegistryService();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest { Messages = [new ChatMessageDto { Role = "user", Content = "q" }] };
        var response = await service.GenerateResponseAsync(request);

        Assert.Empty(response.Citations);
    }

    [Fact]
    public async Task GenerateResponseAsync_executes_tool_call_and_runs_second_completion()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(Query: "q", Citations: [], ContextBlock: string.Empty)
        };

        var tools = new CapturingToolRegistryService();
        var completer = new ToolCallingCompleter();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest
        {
            ConversationId = "c-tools",
            Messages = [new ChatMessageDto { Role = "user", Content = "what can you help me with?" }],
            UseTools = true
        };

        var response = await service.GenerateResponseAsync(request);

        Assert.Equal("Here are some procedures you can ask about.", response.AssistantMessage);
        Assert.Single(response.ToolCalls);
        Assert.Equal("list_sop_sections", response.ToolCalls[0]);
        Assert.Equal(1, tools.ExecuteCount);
    }

    [Fact]
    public async Task GenerateResponseAsync_does_not_attach_tools_when_useTools_is_false()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(Query: "q", Citations: [], ContextBlock: string.Empty)
        };

        var tools = new CapturingToolRegistryService();
        var completer = new CapturingOptionsCompleter();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest
        {
            ConversationId = "c-no-tools",
            Messages = [new ChatMessageDto { Role = "user", Content = "q" }],
            UseTools = false
        };

        _ = await service.GenerateResponseAsync(request);

        Assert.NotNull(completer.LastOptions);
        Assert.Empty(completer.LastOptions!.Tools);
    }

    [Fact]
    public async Task GenerateResponseAsync_stops_after_tool_iteration_cap()
    {
        var retrieval = new CapturingRetrievalService
        {
            Next = new RetrievalResult(Query: "q", Citations: [], ContextBlock: string.Empty)
        };

        var tools = new CapturingToolRegistryService();
        var completer = new AlwaysToolCallingCompleter();
        var service = new OpenAIRetrievalChatService(completer, retrieval, tools, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest
        {
            ConversationId = "c-cap",
            Messages = [new ChatMessageDto { Role = "user", Content = "q" }],
            UseTools = true
        };

        var response = await service.GenerateResponseAsync(request);

        Assert.NotNull(response.AssistantMessage);
        Assert.True(completer.CallCount <= 3); // initial + up to 2 tool iterations
    }

    private sealed class CapturingRetrievalService : IRetrievalService
    {
        public string? LastQuery { get; private set; }
        public int? LastTopK { get; private set; }
        public RetrievalResult Next { get; set; } = new RetrievalResult("q", [], string.Empty);

        public Task<RetrievalResult> RetrieveAsync(string query, int topK, CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            LastTopK = topK;
            return Task.FromResult(Next with { Query = query });
        }
    }

    private sealed class StubChatCompleter(string text) : IChatCompleter
    {
        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatCompletionOutcome(text, []));
        }
    }

    private sealed class CapturingChatCompleter(string assistantText) : IChatCompleter
    {
        public IReadOnlyList<ChatMessage>? LastMessages { get; private set; }

        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            LastMessages = messages;
            return Task.FromResult(new ChatCompletionOutcome(assistantText, []));
        }
    }

    private sealed class StubToolRegistryService : IToolRegistryService
    {
        public IReadOnlyList<ChatTool> GetToolDefinitions() => [];

        public Task<string> ExecuteAsync(string toolName, string argumentsJson, CancellationToken cancellationToken = default) =>
            Task.FromResult("{}");
    }

    private sealed class CapturingToolRegistryService : IToolRegistryService
    {
        public int ExecuteCount { get; private set; }

        public IReadOnlyList<ChatTool> GetToolDefinitions() =>
        [
            ChatTool.CreateFunctionTool(
                "list_sop_sections",
                "List grouped SOP sections",
                BinaryData.FromString("{\"type\":\"object\",\"properties\":{\"groupId\":{\"type\":\"string\"}}}"),
                functionSchemaIsStrict: false)
        ];

        public Task<string> ExecuteAsync(string toolName, string argumentsJson, CancellationToken cancellationToken = default)
        {
            ExecuteCount++;
            return Task.FromResult("{\"resolved\":false,\"groups\":[{\"id\":\"inventory_receiving\",\"label\":\"Inventory\",\"description\":\"...\"}]}");
        }
    }

    private sealed class ToolCallingCompleter : IChatCompleter
    {
        private int _calls;

        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            _calls++;
            if (_calls == 1)
            {
                return Task.FromResult(new ChatCompletionOutcome(
                    Text: string.Empty,
                    ToolCalls: [new ChatToolInvocation("call_1", "list_sop_sections", "{\"groupId\":null}")]));
            }

            return Task.FromResult(new ChatCompletionOutcome("Here are some procedures you can ask about.", []));
        }
    }

    private sealed class CapturingOptionsCompleter : IChatCompleter
    {
        public ChatCompletionOptions? LastOptions { get; private set; }

        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            return Task.FromResult(new ChatCompletionOutcome("ok", []));
        }
    }

    private sealed class AlwaysToolCallingCompleter : IChatCompleter
    {
        public int CallCount { get; private set; }

        public Task<ChatCompletionOutcome> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new ChatCompletionOutcome(
                Text: string.Empty,
                ToolCalls: [new ChatToolInvocation($"call_{CallCount}", "list_sop_sections", "{}")]));
        }
    }
}

