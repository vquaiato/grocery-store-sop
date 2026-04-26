using Api.Contracts;
using Api.Services;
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
        var service = new OpenAIRetrievalChatService(completer, retrieval, NullLogger<OpenAIRetrievalChatService>.Instance);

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
        var service = new OpenAIRetrievalChatService(completer, retrieval, NullLogger<OpenAIRetrievalChatService>.Instance);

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
        var service = new OpenAIRetrievalChatService(completer, retrieval, NullLogger<OpenAIRetrievalChatService>.Instance);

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
        var service = new OpenAIRetrievalChatService(completer, retrieval, NullLogger<OpenAIRetrievalChatService>.Instance);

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
        var service = new OpenAIRetrievalChatService(completer, retrieval, NullLogger<OpenAIRetrievalChatService>.Instance);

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
        var service = new OpenAIRetrievalChatService(completer, retrieval, NullLogger<OpenAIRetrievalChatService>.Instance);

        var request = new ChatRequest { Messages = [new ChatMessageDto { Role = "user", Content = "q" }] };
        var response = await service.GenerateResponseAsync(request);

        Assert.Empty(response.Citations);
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
        public Task<string> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(text);
        }
    }

    private sealed class CapturingChatCompleter(string assistantText) : IChatCompleter
    {
        public IReadOnlyList<ChatMessage>? LastMessages { get; private set; }

        public Task<string> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            ChatCompletionOptions options,
            CancellationToken cancellationToken = default)
        {
            LastMessages = messages;
            return Task.FromResult(assistantText);
        }
    }
}

