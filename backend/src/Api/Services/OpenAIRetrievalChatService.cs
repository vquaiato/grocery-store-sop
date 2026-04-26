using System.Text.RegularExpressions;
using Api.Contracts;
using OpenAI.Chat;

namespace Api.Services;

public sealed partial class OpenAIRetrievalChatService(
    IChatCompleter completer,
    IRetrievalService retrieval,
    ILogger<OpenAIRetrievalChatService> logger) : IRetrievalChatService
{
    private const int TopK = 5;

    public async Task<ChatResponse> GenerateResponseAsync(
        ChatRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var latestUserMessage = request.Messages.LastOrDefault(m =>
            string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase));

        if (latestUserMessage is null || string.IsNullOrWhiteSpace(latestUserMessage.Content))
        {
            throw new ArgumentException("At least one non-empty user message is required.", nameof(request));
        }

        var query = latestUserMessage.Content;
        var retrievalResult = await retrieval.RetrieveAsync(query, TopK, cancellationToken);

        var messages = BuildChatMessages(request.Messages, retrievalResult.ContextBlock);

        var options = new ChatCompletionOptions
        {
            Temperature = 0.2f
        };

        if (string.IsNullOrWhiteSpace(retrievalResult.ContextBlock))
        {
            messages.Insert(0, new SystemChatMessage(
                "No SOP context is available. Respond with: \"I don't have that in the SOP.\" Do not add citations."));
        }

        var assistantText = await completer.CompleteAsync(messages, options, cancellationToken);

        var cited = ExtractCitedNumbers(assistantText);
        var citations = BuildCitationDtos(cited, retrievalResult.Citations);

        logger.LogInformation(
            "ChatResponse generated. conversationId={ConversationId} chunksRetrieved={ChunksRetrieved} citationsCited={CitationsCited}",
            request.ConversationId,
            retrievalResult.Citations.Count,
            citations.Count);

        return new ChatResponse
        {
            ConversationId = request.ConversationId,
            Status = "ok",
            IsPlaceholder = false,
            AssistantMessage = assistantText,
            ToolCalls = [],
            Citations = citations
        };
    }

    private static List<ChatMessage> BuildChatMessages(
        IReadOnlyList<ChatMessageDto> history,
        string contextBlock)
    {
        var messages = new List<ChatMessage>
        {
            new SystemChatMessage(
            "You are a helpful assistant answering questions about a grocery store SOP. " +
            "You must answer strictly from the SOP context provided. " +
            "When you use a fact from the context, cite it inline using [N] matching the source numbers. " +
            "If the context does not contain the answer, say you don't have that in the SOP. " +
            "Do not invent numbers, prices, or process steps.")
        };

        if (!string.IsNullOrWhiteSpace(contextBlock))
        {
            messages.Add(new SystemChatMessage("SOP context:\n\n" + contextBlock));
        }

        for (var i = 0; i < history.Count; i++)
        {
            var msg = history[i];
            if (string.IsNullOrWhiteSpace(msg.Content))
            {
                continue;
            }

            if (string.Equals(msg.Role, "system", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase))
            {
                messages.Add(new AssistantChatMessage(msg.Content));
                continue;
            }

            messages.Add(new UserChatMessage(msg.Content));
        }

        return messages;
    }

    private static List<CitationDto> BuildCitationDtos(
        IReadOnlyList<int> citedNumbers,
        IReadOnlyList<RetrievalCitation> retrieved)
    {
        if (citedNumbers.Count == 0 || retrieved.Count == 0)
        {
            return [];
        }

        var byNumber = new Dictionary<int, RetrievalCitation>(retrieved.Count);
        for (var i = 0; i < retrieved.Count; i++)
        {
            byNumber[retrieved[i].Number] = retrieved[i];
        }

        var results = new List<CitationDto>(citedNumbers.Count);
        for (var i = 0; i < citedNumbers.Count; i++)
        {
            if (!byNumber.TryGetValue(citedNumbers[i], out var c))
            {
                continue;
            }

            results.Add(new CitationDto
            {
                Number = c.Number,
                Source = c.Source,
                HeadingPath = c.HeadingPath,
                Snippet = c.Snippet,
                Score = c.Score,
                StartLine = null,
                EndLine = null
            });
        }

        return results;
    }

    private static IReadOnlyList<int> ExtractCitedNumbers(string assistantText)
    {
        if (string.IsNullOrWhiteSpace(assistantText))
        {
            return [];
        }

        var matches = CitationMarkerRegex().Matches(assistantText);
        if (matches.Count == 0)
        {
            return [];
        }

        var orderedUnique = new List<int>(matches.Count);
        var seen = new HashSet<int>();

        foreach (Match m in matches)
        {
            if (!int.TryParse(m.Groups[1].Value, out var n) || n <= 0)
            {
                continue;
            }

            if (seen.Add(n))
            {
                orderedUnique.Add(n);
            }
        }

        return orderedUnique;
    }

    [GeneratedRegex("\\[(\\d{1,3})\\]")]
    private static partial Regex CitationMarkerRegex();
}

