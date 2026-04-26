namespace Api.Services.Infrastructure;

public sealed record ChatToolInvocation(
    string CallId,
    string Name,
    string ArgumentsJson);

public sealed record ChatCompletionOutcome(
    string Text,
    IReadOnlyList<ChatToolInvocation> ToolCalls);

public interface IChatCompleter
{
    Task<ChatCompletionOutcome> CompleteAsync(
        IReadOnlyList<OpenAI.Chat.ChatMessage> messages,
        OpenAI.Chat.ChatCompletionOptions options,
        CancellationToken cancellationToken = default);
}

