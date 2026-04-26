using OpenAI.Chat;

namespace Api.Services;

public interface IToolRegistryService
{
    IReadOnlyList<ChatTool> GetToolDefinitions();

    Task<string> ExecuteAsync(string toolName, string argumentsJson, CancellationToken cancellationToken = default);
}