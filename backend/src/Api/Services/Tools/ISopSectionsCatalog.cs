namespace Api.Services.Tools;

public sealed record SopGroup(
    string Id,
    string Label,
    string Description,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> SectionNumbers,
    IReadOnlyList<string> SectionHeadings);

public interface ISopSectionsCatalog
{
    Task<IReadOnlyList<SopGroup>> GetGroupsAsync(CancellationToken cancellationToken = default);

    SopGroup? Resolve(string query, IReadOnlyList<SopGroup> groups);
}

