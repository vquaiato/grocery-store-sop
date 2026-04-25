using System.Text;
using System.Text.RegularExpressions;
using Api.Models;

namespace Api.Services;

public sealed class MarkdownChunkingService : IChunkingService
{
    private const int DefaultMaxChunkChars = 1800;
    private const int DefaultOverlapChars = 250;
    private const bool SkipTableOfContentsSection = true;

    private readonly int _maxChunkChars;
    private readonly int _overlapChars;

    private static readonly Regex HeadingRegex = new(
        @"^(#{1,6})\s+(.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public MarkdownChunkingService(int? maxChunkChars = null, int? overlapChars = null)
    {
        _maxChunkChars = maxChunkChars ?? DefaultMaxChunkChars;
        _overlapChars = overlapChars ?? DefaultOverlapChars;
    }

    public Task<IReadOnlyList<TextChunk>> ChunkAsync(
        string sourceText,
        string sourceName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
        {
            return Task.FromResult<IReadOnlyList<TextChunk>>([]);
        }

        var normalized = sourceText.Replace("\r\n", "\n");
        var sections = SplitByHeadings(normalized);
        var maxChunkChars = _maxChunkChars;
        var overlapChars = Math.Clamp(_overlapChars, 0, Math.Max(0, maxChunkChars - 1));

        var chunks = new List<TextChunk>();
        var index = 0;

        foreach (var section in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var piece in SplitByMaxSize(section.Content, maxChunkChars, overlapChars))
            {
                var content = piece.Trim();
                if (content.Length == 0)
                {
                    continue;
                }

                chunks.Add(new TextChunk
                {
                    Id = $"{sourceName}:{index:D4}",
                    Source = sourceName,
                    Index = index,
                    HeadingPath = section.HeadingPath,
                    Content = content
                });

                index++;
            }
        }

        return Task.FromResult<IReadOnlyList<TextChunk>>(chunks);
    }

    private static List<Section> SplitByHeadings(string markdown)
    {
        var matches = HeadingRegex.Matches(markdown);
        if (matches.Count == 0)
        {
            return [new Section(string.Empty, markdown)];
        }

        var sections = new List<Section>();

        // Include any leading content before the first heading as its own section.
        if (matches[0].Index > 0)
        {
            sections.Add(new Section(string.Empty, markdown[..matches[0].Index]));
        }

        var headingStack = new string[6];

        for (var i = 0; i < matches.Count; i++)
        {
            var level = matches[i].Groups[1].Value.Length;
            var title = matches[i].Groups[2].Value.Trim();

            headingStack[level - 1] = title;
            for (var j = level; j < headingStack.Length; j++)
            {
                headingStack[j] = string.Empty;
            }

            if (SkipTableOfContentsSection &&
                title.Contains("Table of Contents", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var start = matches[i].Index;
            var end = (i + 1 < matches.Count) ? matches[i + 1].Index : markdown.Length;
            var headingPath = string.Join(
                " > ",
                headingStack.Take(level).Where(static x => !string.IsNullOrWhiteSpace(x)));
            sections.Add(new Section(headingPath, markdown[start..end]));
        }

        return sections;
    }

    private static IEnumerable<string> SplitByMaxSize(string text, int maxChars, int overlapChars)
    {
        if (text.Length <= maxChars)
        {
            yield return text;
            yield break;
        }

        if (maxChars <= 0)
        {
            yield return text;
            yield break;
        }

        overlapChars = Math.Clamp(overlapChars, 0, Math.Max(0, maxChars - 1));

        var start = 0;
        while (start < text.Length)
        {
            var end = Math.Min(start + maxChars, text.Length);

            // Try to break on a paragraph boundary within the last 25% of the chunk.
            var windowStart = start + (int)(maxChars * 0.75);
            if (windowStart < end)
            {
                var boundary = FindSafeBoundary(text, start, end, windowStart, "\n\n", addToBoundary: 2);
                if (boundary > start && boundary < end)
                {
                    end = boundary;
                }
            }

            // Fallback to a single-line break boundary when paragraph boundary isn't safe/found.
            if (end == Math.Min(start + maxChars, text.Length))
            {
                var lineWindowStart = start + (int)(maxChars * 0.80);
                if (lineWindowStart < end)
                {
                    var lineBoundary = FindSafeBoundary(text, start, end, lineWindowStart, "\n", addToBoundary: 1);
                    if (lineBoundary > start && lineBoundary < end)
                    {
                        end = lineBoundary;
                    }
                }
            }

            yield return text[start..end];

            if (end >= text.Length)
            {
                yield break;
            }

            var nextStart = Math.Max(0, end - overlapChars);
            start = nextStart > start ? nextStart : end;
        }
    }

    private static int FindSafeBoundary(
        string text,
        int start,
        int end,
        int windowStart,
        string separator,
        int addToBoundary)
    {
        var searchLength = end - windowStart;
        var boundary = text.LastIndexOf(separator, end - 1, searchLength, StringComparison.Ordinal);
        while (boundary > start)
        {
            var splitIndex = boundary + addToBoundary;
            if (!WouldSplitProtectedMarkdownRun(text, splitIndex))
            {
                return splitIndex;
            }

            var nextSearchStart = boundary - 1;
            if (nextSearchStart < windowStart)
            {
                break;
            }

            boundary = text.LastIndexOf(separator, nextSearchStart, nextSearchStart - windowStart + 1, StringComparison.Ordinal);
        }

        return -1;
    }

    private static bool WouldSplitProtectedMarkdownRun(string text, int splitIndex)
    {
        var previousType = GetNearestNonEmptyLineTypeBefore(text, splitIndex);
        var nextType = GetNearestNonEmptyLineTypeAfter(text, splitIndex);

        return previousType != LineType.Other &&
               previousType == nextType;
    }

    private static LineType GetNearestNonEmptyLineTypeBefore(string text, int splitIndex)
    {
        var index = Math.Min(splitIndex - 1, text.Length - 1);
        while (index >= 0)
        {
            var lineStart = text.LastIndexOf('\n', index);
            lineStart = lineStart < 0 ? 0 : lineStart + 1;
            var lineEnd = index + 1;
            var line = text[lineStart..lineEnd].Trim();
            if (line.Length > 0)
            {
                return GetLineType(line);
            }

            index = lineStart - 2;
        }

        return LineType.Other;
    }

    private static LineType GetNearestNonEmptyLineTypeAfter(string text, int splitIndex)
    {
        var index = Math.Max(0, splitIndex);
        while (index < text.Length)
        {
            var lineEnd = text.IndexOf('\n', index);
            lineEnd = lineEnd < 0 ? text.Length : lineEnd;
            var line = text[index..lineEnd].Trim();
            if (line.Length > 0)
            {
                return GetLineType(line);
            }

            index = lineEnd + 1;
        }

        return LineType.Other;
    }

    private static LineType GetLineType(string line)
    {
        if (line.StartsWith("|", StringComparison.Ordinal))
        {
            return LineType.Table;
        }

        if (line.StartsWith("- [ ] ", StringComparison.Ordinal) ||
            line.StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase))
        {
            return LineType.Checklist;
        }

        return LineType.Other;
    }

    private sealed record Section(string HeadingPath, string Content);

    private enum LineType
    {
        Other,
        Table,
        Checklist
    }
}

