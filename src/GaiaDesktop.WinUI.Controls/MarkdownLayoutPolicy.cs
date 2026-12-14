namespace GaiaDesktop.WinUI.Controls;

internal static class MarkdownLayoutPolicy
{
    // Both one very long paragraph and many tiny blocks can be expensive.
    public static bool MeasureAll(int length, int count) => length <= 16_384 && count <= 96;
}

/// <summary>Prefix heights for an immutable document or an append-only preview.</summary>
internal sealed class MarkdownBlockOffsets
{
    // One estimate per unseen block, independent of which rows are visible.
    private const double EstimatedHeight = 48;
    private double[] tops = [0];
    public double this[int index] { get => tops[index]; set => tops[index] = value; }

    public void Prepare(int count, bool reset)
    {
        var firstUnknown = reset ? 1 : tops.Length;
        if (tops.Length != count + 1) Array.Resize(ref tops, count + 1);
        for (var i = firstUnknown; i <= count; i++)
            tops[i] = tops[i - 1] + EstimatedHeight;
    }

    public int IndexAt(double offset)
    {
        var match = Array.BinarySearch(tops, offset);
        return Math.Clamp(match >= 0 ? match : ~match - 1, 0, tops.Length - 2);
    }

    public void Finish(int next, double bottom)
    {
        var delta = bottom - tops[next];
        if (delta == 0) return;
        for (var i = next; i < tops.Length; i++) tops[i] += delta;
    }
}
