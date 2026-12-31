using System.Globalization;
using System.Text;

namespace GaiaDesktop.WinUI.Controls;

/// <summary>Bounds the text and inline elements owned by any single realized text block.</summary>
internal sealed class MarkdownRunChunks(CancellationToken cancellationToken)
{
    internal const int MaxCharacters = 4096;
    private const int MaxRuns = 128;
    private readonly List<IReadOnlyList<MarkdownTextRun>> _chunks = [];
    private List<MarkdownTextRun> _runs = [];
    private StringBuilder? _joined;
    private int _characters;

    public void Append(ReadOnlySpan<char> text, MarkdownTextStyle style, Uri? link = null)
    {
        int offset = 0;
        while (offset < text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool merge = _runs.Count > 0 && _runs[^1].Style == style && ReferenceEquals(_runs[^1].Link, link);
            if (_characters >= MaxCharacters || (_runs.Count == MaxRuns && !merge))
            {
                EndChunk();
                merge = false;
            }

            int count = FittingPrefixLength(text[offset..]);
            if (count == 0)
            {
                EndChunk();
                continue;
            }

            if (merge)
            {
                _joined ??= new StringBuilder(_runs[^1].Text);
                _joined.Append(text.Slice(offset, count));
            }
            else
            {
                FinishRun();
                _runs.Add(new MarkdownTextRun(text.Slice(offset, count).ToString(), style, link));
            }

            _characters += count;
            offset += count;
        }
    }

    private int FittingPrefixLength(ReadOnlySpan<char> text)
    {
        int remaining = MaxCharacters - _characters;
        if (text.Length <= remaining)
        {
            return text.Length;
        }

        int count = FindBreak(text, remaining);
        // An empty chunk must always consume at least one whole grapheme.
        return count == 0 && _characters == 0 ? StringInfo.GetNextTextElementLength(text) : count;
    }

    public int EndChunk()
    {
        FinishRun();
        _chunks.Add(_runs);
        _runs = [];
        _characters = 0;
        return _chunks.Count;
    }

    public List<IReadOnlyList<MarkdownTextRun>> Finish()
    {
        EndChunk();
        return _chunks;
    }

    private void FinishRun()
    {
        if (_joined is not null)
        {
            _runs[^1] = _runs[^1] with { Text = _joined.ToString() };
            _joined = null;
        }
    }

    internal static int FindBreak(ReadOnlySpan<char> text, int limit)
    {
        int space = text[..limit].LastIndexOfAny(' ', '\t', '\n');
        if (space >= limit / 2 && space >= 0)
        {
            limit = space + 1;
        }

        int offset = 0;
        while (offset < limit)
        {
            int length = StringInfo.GetNextTextElementLength(text[offset..]);
            if (offset + length > limit)
            {
                break;
            }

            offset += length;
        }

        return offset;
    }
}
