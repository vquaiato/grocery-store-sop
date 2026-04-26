using Api.Contracts;
using Api.Services.Ingestion;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class IngestController(SopIngestService ingestService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<IngestResponse>> Post(
        [FromBody] IngestRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await ingestService.IngestAsync(
            request?.SourcePath,
            request?.ForceReingest ?? false,
            cancellationToken);

        return Ok(new IngestResponse
        {
            Accepted = true,
            Message = result.Message,
            SourcePath = result.SourcePath,
            ChunksCreated = result.ChunksCreated,
            RecordsPersisted = result.RecordsPersisted,
            VectorStorePath = result.VectorStorePath,
            IsPlaceholder = false
        });
    }
}
