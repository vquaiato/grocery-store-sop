namespace Api.Services;

public interface IChatCompleter
{
    Task<string> CompleteAsync(
        IReadOnlyList<OpenAI.Chat.ChatMessage> messages,
        OpenAI.Chat.ChatCompletionOptions options,
        CancellationToken cancellationToken = default);
}

