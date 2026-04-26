using OpenAI.Chat;

namespace Api.Services.Tools;

public interface IToolRegistryService
{
    IReadOnlyList<ChatTool> GetToolDefinitions();

    Task<string> ExecuteAsync(string toolName, string argumentsJson, CancellationToken cancellationToken = default);
}