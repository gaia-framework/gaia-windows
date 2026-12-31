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

        var projection = new DocumentProjection();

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

            projection.ReadLine(line, lineStart, start);
        }

        return projection.Apply(source, cancellationToken);
    }

    private sealed class DocumentProjection
    {
        private List<WrapperRange>? _ranges;
        private Fence _ordinary;
        private Fence _wrapper;
        private Fence _sample;
        private int _wrapperStart;
        private int _wrapperLength;
        private int _listIndent;
        private int _sampleBaseIndent;
        private bool _documentStructure;
        private bool _hasSample;
        private int _lastSampleEnd = -1;
        private bool _sampleHasContent;
        private bool _recoveredSameFence;

        public void ReadLine(ReadOnlySpan<char> line, int lineStart, int nextLineStart)
        {
            var fence = Fence.Read(line, _wrapper.IsOpen ? _listIndent + 3 : 3);
            if (_ordinary.IsOpen)
            {
                if (fence.Closes(_ordinary))
                {
                    _ordinary = default;
                }
            }
            else if (!_wrapper.IsOpen)
            {
                OpenFence(fence, lineStart, line.Length);
            }
            else if (_sample.IsOpen)
            {
                ReadSample(fence, line, nextLineStart);
            }
            else if (fence.Closes(_wrapper) && fence.Indent == _wrapper.Indent)
            {
                CloseWrapper(lineStart, line.Length);
            }
            else if (fence.IsOpen)
            {
                OpenSample(fence);
            }
            else
            {
                ReadStructure(line);
            }
        }

        private void OpenFence(Fence fence, int lineStart, int length)
        {
            if (fence.IsOpen && fence.Indent == 0 && fence.IsMarkdown)
            {
                _wrapper = fence;
                _wrapperStart = lineStart;
                _wrapperLength = length;
                _sample = default;
                _listIndent = 0;
                _documentStructure = false;
                _hasSample = false;
                _lastSampleEnd = -1;
                _recoveredSameFence = false;
            }
            else if (fence.IsOpen)
            {
                _ordinary = fence;
            }
        }

        private void ReadSample(Fence fence, ReadOnlySpan<char> line, int nextLineStart)
        {
            bool distinctCloser = _sample.IsDistinctFrom(_wrapper) && !fence.Closes(_wrapper);
            bool withinContainer = fence.Indent >= _sampleBaseIndent && fence.Indent <= _sampleBaseIndent + 3;
            if (fence.Closes(_sample) && (fence.Indent == _sample.Indent || (distinctCloser && withinContainer)))
            {
                _hasSample |= _sampleHasContent;
                _lastSampleEnd = nextLineStart;
                _recoveredSameFence |= fence.Indent <= 3 && fence.Closes(_wrapper);
                _sample = default;
            }
            else if (fence.Closes(_wrapper) && fence.Indent == _wrapper.Indent)
            {
                // A document wrapper ending with an unfinished inner sample is ambiguous.
                _wrapper = default;
                _sample = default;
            }
            else if (!line.Trim().IsEmpty)
            {
                _sampleHasContent = true;
            }
        }

        private void CloseWrapper(int lineStart, int length)
        {
            // A different or shorter inner fence is unambiguous. Recovering
            // equal fences needs additional document structure or a distinct
            // outer closing line immediately following the sample closer.
            if (_hasSample && (!_recoveredSameFence || _documentStructure || _lastSampleEnd == lineStart))
            {
                _ranges ??= [];
                _ranges.Add(new WrapperRange(_wrapperStart, _wrapperLength, lineStart, length, _recoveredSameFence));
            }
            _wrapper = default;
        }

        private void OpenSample(Fence fence)
        {
            // A bare same-width fence at the document margin always closes the wrapper.
            // An indented bare fence is a sample only under an actual list item.
            bool isListSample = _listIndent > 0 && fence.Indent >= _listIndent;
            bool distinctSample = fence.IsDistinctFrom(_wrapper) && (isListSample || fence.Indent <= 3);
            bool repairableSample = (fence.Indent == 0 || isListSample) &&
                (fence.HasLanguage || (fence.IsBare && isListSample));
            if (distinctSample || repairableSample)
            {
                _sample = fence;
                _sampleBaseIndent = isListSample ? _listIndent : 0;
                _sampleHasContent = false;
            }
            else if (fence.Closes(_wrapper))
            {
                _wrapper = default;
            }
        }

        private void ReadStructure(ReadOnlySpan<char> line)
        {
            var content = line.TrimStart(' ');
            int indent = line.Length - content.Length;
            if (content.IsEmpty)
            {
                return;
            }

            int marker = ListMarkerWidth(content);
            bool validIndent = indent <= 3 || (_listIndent > 0 && indent >= _listIndent && indent <= _listIndent + 3);
            if (marker > 0 && validIndent)
            {
                _documentStructure = true;
                _listIndent = indent + marker;
            }
            else if (indent < _listIndent)
            {
                _listIndent = 0;
            }

            int hashes = content.Length - content.TrimStart('#').Length;
            _documentStructure |= validIndent && hashes is >= 1 and <= 6 && hashes < content.Length && char.IsWhiteSpace(content[hashes]);
        }

        public string Apply(string source, CancellationToken cancellationToken)
        {
            var ranges = _ranges;
            if (ranges is null)
            {
                return source;
            }

            // With a repaired same-width wrapper, a dangling bare fence later in the
            // reply can be the closer of a separate, unlabelled code block. Prefer the
            // original parse to guessing which of those two blocks the author intended.
            if (_ordinary.IsBare && _ordinary.IsOpen)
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
