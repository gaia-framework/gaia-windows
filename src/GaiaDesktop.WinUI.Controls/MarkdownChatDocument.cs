namespace GaiaDesktop.WinUI.Controls;

/// <summary>Recognizes complete Markdown document examples used as wrappers by chat models.</summary>
internal static class MarkdownChatDocument
{
    internal static string Project(string source, CancellationToken cancellationToken)
    {
        if (!source.Contains("markdown", StringComparison.OrdinalIgnoreCase) &&
            !source.Contains("md", StringComparison.OrdinalIgnoreCase))
        {
            return source;
        }

        List<WrapperRange>? ranges = null;
        Fence ordinary = default;
        Fence wrapper = default;
        Fence sample = default;
        int wrapperStart = 0;
        int wrapperLength = 0;
        int listIndent = 0;
        int sampleBaseIndent = 0;
        bool documentStructure = false;
        bool hasSample = false;
        int lastSampleEnd = -1;
        bool sampleHasContent = false;
        bool recoveredSameFence = false;

        for (int start = 0; start < source.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = source.AsSpan(start);
            int end = remaining.IndexOfAny('\r', '\n');
            var line = end < 0 ? remaining : remaining[..end];
            int lineStart = start;
            start += line.Length;
            if (start < source.Length)
            {
                int endingLength = source[start] == '\r' && start + 1 < source.Length && source[start + 1] == '\n' ? 2 : 1;
                start += endingLength;
            }

            var fence = Fence.Read(line, wrapper.IsOpen ? listIndent + 3 : 3);
            if (ordinary.IsOpen)
            {
                if (fence.Closes(ordinary))
                {
                    ordinary = default;
                }
                continue;
            }

            if (!wrapper.IsOpen)
            {
                if (fence.IsOpen && fence.Indent == 0 && fence.IsMarkdown)
                {
                    wrapper = fence;
                    wrapperStart = lineStart;
                    wrapperLength = line.Length;
                    sample = default;
                    listIndent = 0;
                    documentStructure = false;
                    hasSample = false;
                    lastSampleEnd = -1;
                    recoveredSameFence = false;
                }
                else if (fence.IsOpen)
                {
                    ordinary = fence;
                }
                continue;
            }

            if (sample.IsOpen)
            {
                bool distinctCloser = sample.IsDistinctFrom(wrapper) && !fence.Closes(wrapper);
                bool withinContainer = fence.Indent >= sampleBaseIndent && fence.Indent <= sampleBaseIndent + 3;
                if (fence.Closes(sample) && (fence.Indent == sample.Indent || (distinctCloser && withinContainer)))
                {
                    hasSample |= sampleHasContent;
                    lastSampleEnd = start;
                    recoveredSameFence |= fence.Indent <= 3 && fence.Closes(wrapper);
                    sample = default;
                }
                else if (fence.Closes(wrapper) && fence.Indent == wrapper.Indent)
                {
                    // A document wrapper ending with an unfinished inner sample is ambiguous.
                    wrapper = default;
                    sample = default;
                }
                else if (!line.Trim().IsEmpty)
                {
                    sampleHasContent = true;
                }
                continue;
            }

            if (fence.Closes(wrapper) && fence.Indent == wrapper.Indent)
            {
                // A different or shorter inner fence is unambiguous. Recovering
                // equal fences needs additional document structure or a distinct
                // outer closing line immediately following the sample closer.
                if (hasSample && (!recoveredSameFence || documentStructure || lastSampleEnd == lineStart))
                {
                    ranges ??= [];
                    ranges.Add(new WrapperRange(wrapperStart, wrapperLength, lineStart, line.Length, recoveredSameFence));
                }
                wrapper = default;
                continue;
            }

            if (fence.IsOpen)
            {
                // A bare same-width fence at the document margin always closes the wrapper.
                // An indented bare fence is a sample only under an actual list item.
                bool isListSample = listIndent > 0 && fence.Indent >= listIndent;
                bool distinctSample = fence.IsDistinctFrom(wrapper) && (isListSample || fence.Indent <= 3);
                bool repairableSample = (fence.Indent == 0 || isListSample) &&
                    (fence.HasLanguage || (fence.IsBare && isListSample));
                if (distinctSample || repairableSample)
                {
                    sample = fence;
                    sampleBaseIndent = isListSample ? listIndent : 0;
                    sampleHasContent = false;
                }
                else if (fence.Closes(wrapper))
                {
                    wrapper = default;
                }
                continue;
            }

            var content = line.TrimStart(' ');
            int indent = line.Length - content.Length;
            if (content.IsEmpty)
            {
                continue;
            }

            int marker = ListMarkerWidth(content);
            bool validIndent = indent <= 3 || (listIndent > 0 && indent >= listIndent && indent <= listIndent + 3);
            if (marker > 0 && validIndent)
            {
                documentStructure = true;
                listIndent = indent + marker;
            }
            else if (indent < listIndent)
            {
                listIndent = 0;
            }

            int hashes = content.Length - content.TrimStart('#').Length;
            documentStructure |= validIndent && hashes is >= 1 and <= 6 && hashes < content.Length && char.IsWhiteSpace(content[hashes]);
        }

        if (ranges is null)
        {
            return source;
        }

        // With a repaired same-width wrapper, a dangling bare fence later in the
        // reply can be the closer of a separate, unlabelled code block. Prefer the
        // original parse to guessing which of those two blocks the author intended.
        if (ordinary.IsBare && ordinary.IsOpen)
        {
            ranges.RemoveAll(static range => range.RecoveredSameFence);
            if (ranges.Count == 0)
            {
                return source;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return string.Create(source.Length, (source, ranges), static (destination, state) =>
        {
            state.source.AsSpan().CopyTo(destination);
            foreach (var range in state.ranges)
            {
                destination.Slice(range.OpenStart, range.OpenLength).Fill(' ');
                destination.Slice(range.CloseStart, range.CloseLength).Fill(' ');
            }
        });
    }

    private static int ListMarkerWidth(ReadOnlySpan<char> text)
    {
        int width = 1;
        if (text[0] is not ('-' or '+' or '*'))
        {
            int digits = 0;
            while (digits < text.Length && digits < 9 && char.IsAsciiDigit(text[digits]))
            {
                digits++;
            }
            if (digits == 0 || digits == text.Length || text[digits] is not ('.' or ')'))
            {
                return 0;
            }
            width = digits + 1;
        }
        return width < text.Length && text[width] == ' ' ? width + 1 : 0;
    }

    private readonly record struct WrapperRange(int OpenStart, int OpenLength, int CloseStart, int CloseLength,
        bool RecoveredSameFence);

    private readonly record struct Fence(char Marker, int Width, int Indent, bool IsBare, bool HasLanguage, bool IsMarkdown)
    {
        public bool IsOpen => Width >= 3;

        public bool IsDistinctFrom(Fence wrapper) => Marker != wrapper.Marker || Width < wrapper.Width;

        public bool Closes(Fence opener) => IsBare && Marker == opener.Marker && Width >= opener.Width;

        public static Fence Read(ReadOnlySpan<char> line, int maximumIndent)
        {
            var content = line.TrimStart(' ');
            int indent = line.Length - content.Length;
            if (indent > maximumIndent || content.Length < 3 || content[0] is not ('`' or '~'))
            {
                return default;
            }

            char marker = content[0];
            int width = content.Length - content.TrimStart(marker).Length;
            if (width < 3)
            {
                return default;
            }

            var info = content[width..].Trim();
            if (marker == '`' && info.Contains('`'))
            {
                return default;
            }

            bool language = !info.IsEmpty;
            foreach (char character in info)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '+' or '#' or '.'))
                {
                    language = false;
                    break;
                }
            }
            bool markdown = info.Equals("markdown", StringComparison.OrdinalIgnoreCase) ||
                info.Equals("md", StringComparison.OrdinalIgnoreCase);
            return new Fence(marker, width, indent, info.IsEmpty, language, markdown);
        }
    }
}
