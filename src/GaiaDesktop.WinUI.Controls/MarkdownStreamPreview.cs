using System.Collections.ObjectModel;
using System.Globalization;

namespace GaiaDesktop.WinUI.Controls;

/// <summary>Retains completed chunks across updates while leaving the latest text element open for an append.</summary>
internal sealed class MarkdownStreamPreview
{
    public ObservableCollection<string> Chunks { get; } = [];
    public string Snapshot { get; private set; } = string.Empty;
    public int Revision { get; private set; }

    public int Update(string source)
    {
        if (source == Snapshot)
        {
            return Chunks.Count;
        }

        if (!source.StartsWith(Snapshot, StringComparison.Ordinal))
        {
            Clear();
        }

        // Always reconsider the last chunk. Even a full chunk can end with a grapheme
        // or CR that becomes part of a longer text element when the next delta arrives.
        int firstChanged = Math.Max(0, Chunks.Count - 1);
        int position = Chunks.Count == 0 ? 0 : Snapshot.Length - Chunks[^1].Length;
        int index = firstChanged;
        Snapshot = source;
        while (position < source.Length)
        {
            int length = NextLength(source.AsSpan(position));
            string chunk = source.Substring(position, length);
            if (index == Chunks.Count)
            {
                Chunks.Add(chunk);
            }
            else if (chunk != Chunks[index])
            {
                Chunks[index] = chunk;
            }

            position += length;
            index++;
        }

        return firstChanged;
    }

    public static string DisplayText(string chunk, bool hasNext)
    {
        // The next TextBlock starts on a new visual line. Render the shared line
        // separator exactly once, preserving the original bytes in Chunks.
        if (hasNext && chunk.EndsWith('\n'))
        {
            return chunk.EndsWith("\r\n", StringComparison.Ordinal) ? chunk[..^2] : chunk[..^1];
        }

        return hasNext && chunk.EndsWith('\r') ? chunk[..^1] : chunk;
    }

    public void Clear()
    {
        Revision++;
        Snapshot = string.Empty;
        if (Chunks.Count > 0)
        {
            Chunks.Clear();
        }
    }

    private static int NextLength(ReadOnlySpan<char> text)
    {
        const int limit = MarkdownRunChunks.MaxCharacters;
        if (text.Length <= limit)
        {
            return text.Length;
        }

        int newline = text[..limit].LastIndexOfAny('\r', '\n');
        if (newline >= 0)
        {
            return text[newline] == '\r' && text[newline + 1] == '\n' ? newline + 2 : newline + 1;
        }

        int length = MarkdownRunChunks.FindBreak(text, limit);
        return length > 0 ? length : StringInfo.GetNextTextElementLength(text);
    }
}
