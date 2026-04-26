using OpenAI.Chat;

namespace Api.Services.Infrastructure;

public sealed class OpenAIChatCompleter(ChatClient chatClient) : IChatCompleter
{
    public async Task<ChatCompletionOutcome> CompleteAsync(
        IReadOnlyList<ChatMessage> messages,
        ChatCompletionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(options);

        var response = await chatClient.CompleteChatAsync(messages, options, cancellationToken);
        var completion = response.Value;
        var text = completion.Content.Count > 0
            ? completion.Content[0].Text
            : string.Empty;

        if (completion.ToolCalls.Count == 0)
        {
            return new ChatCompletionOutcome(text, []);
        }

        var calls = new List<ChatToolInvocation>(completion.ToolCalls.Count);
        for (var i = 0; i < completion.ToolCalls.Count; i++)
        {
            var call = completion.ToolCalls[i];
            if (call.Kind != ChatToolCallKind.Function)
            {
                continue;
            }

            // NOTE: SDK docs don't show an Id property, but CreateFunctionToolCall requires one; the runtime type exposes it.
            var callId = call.Id;
            var name = call.FunctionName ?? string.Empty;
            var args = call.FunctionArguments.ToString();

            if (!string.IsNullOrWhiteSpace(callId) && !string.IsNullOrWhiteSpace(name))
            {
                calls.Add(new ChatToolInvocation(callId, name, args));
            }
        }

        return new ChatCompletionOutcome(text, calls);
    }
}

