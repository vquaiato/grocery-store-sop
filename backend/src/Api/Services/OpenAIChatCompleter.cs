using OpenAI.Chat;

namespace Api.Services;

public sealed class OpenAIChatCompleter(ChatClient chatClient) : IChatCompleter
{
    public async Task<string> CompleteAsync(
        IReadOnlyList<ChatMessage> messages,
        ChatCompletionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(options);

        var response = await chatClient.CompleteChatAsync(messages, options, cancellationToken);
        var completion = response.Value;
        return completion.Content.Count > 0
            ? completion.Content[0].Text
            : string.Empty;
    }
}

