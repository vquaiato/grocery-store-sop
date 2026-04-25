using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace Api.Tests;

public sealed class HealthEndpointTests
{
    [Fact]
    public async Task Get_health_returns_ok()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["OpenAI:ApiKey"] = "test-key",
                        ["OpenAI:ChatModel"] = "gpt-4o-mini",
                        ["OpenAI:EmbeddingModel"] = "text-embedding-3-small",
                    });
                });
            });

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void Startup_fails_when_openai_api_key_is_missing()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        // Explicitly set the placeholder value so options validation fails deterministically,
                        // regardless of any machine-level/user-secrets configuration.
                        ["OpenAI:ApiKey"] = "YOUR_OPENAI_API_KEY",
                        ["OpenAI:ChatModel"] = "gpt-4o-mini",
                        ["OpenAI:EmbeddingModel"] = "text-embedding-3-small",
                    });
                });
            });

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("Do not leave ApiKey as the placeholder value", ex.Message);
    }
}

