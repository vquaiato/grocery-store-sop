using System.ClientModel;
using Api.Configuration;
using Api.Services.Infrastructure;
using Api.Services.Ingestion;
using Api.Services.Retrieval;
using Api.Services.Tools;
using Microsoft.Extensions.Options;
using OpenAI;

var builder = WebApplication.CreateBuilder(args);

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
	?? ["http://localhost:5173"];

builder.Services.AddControllers();
builder.Services.AddCors(options =>
{
	options.AddPolicy("LocalFrontend", policy =>
	{
		policy.WithOrigins(allowedOrigins)
			.AllowAnyHeader()
			.AllowAnyMethod();
	});
});

builder.Services
	.AddOptions<OpenAIOptions>()
	.Bind(builder.Configuration.GetSection(OpenAIOptions.SectionName))
	.Validate(o =>
	{
		if (string.IsNullOrWhiteSpace(o.ApiKey)
		    || string.Equals(o.ApiKey.Trim(), "YOUR_OPENAI_API_KEY", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		if (string.IsNullOrWhiteSpace(o.ChatModel) || string.IsNullOrWhiteSpace(o.EmbeddingModel))
		{
			return false;
		}

		return true;
	},
		"OpenAI: set ApiKey (user secrets or OPENAI__ApiKey), ChatModel, and EmbeddingModel. Do not leave ApiKey as the placeholder value.")
	.ValidateOnStart();

builder.Services.AddSingleton(sp =>
{
	var options = sp.GetRequiredService<IOptions<OpenAIOptions>>().Value;
	return new OpenAIClient(new ApiKeyCredential(options.ApiKey));
});

builder.Services.AddSingleton(sp =>
{
	var options = sp.GetRequiredService<IOptions<OpenAIOptions>>().Value;
	var client = sp.GetRequiredService<OpenAIClient>();
	return client.GetChatClient(options.ChatModel);
});

builder.Services.AddSingleton(sp =>
{
	var options = sp.GetRequiredService<IOptions<OpenAIOptions>>().Value;
	var client = sp.GetRequiredService<OpenAIClient>();
	return client.GetEmbeddingClient(options.EmbeddingModel);
});

builder.Services.AddSingleton<FileSopDocumentReader>();

builder.Services.AddSingleton<MarkdownChunkingService>();
builder.Services.AddSingleton<IEmbeddingService, OpenAIEmbeddingService>();
builder.Services.AddSingleton<IVectorStoreService, FileVectorStoreService>();
builder.Services.AddSingleton<SopIngestService>();
builder.Services.AddSingleton<IRetrievalService, RetrievalService>();
builder.Services.AddSingleton<IChatCompleter, OpenAIChatCompleter>();
builder.Services.AddSingleton<ISopSectionsCatalog, SopSectionsCatalog>();
builder.Services.AddSingleton<SopSectionsGenerator>();
builder.Services.AddSingleton<IToolRegistryService, SopToolRegistry>();
builder.Services.AddSingleton<OpenAIRetrievalChatService>();

var app = builder.Build();

app.UseHttpsRedirection();
app.UseCors("LocalFrontend");
app.UseAuthorization();
app.MapControllers();

app.Run();

// This is required to make the program class available to the test project.
public partial class Program;
