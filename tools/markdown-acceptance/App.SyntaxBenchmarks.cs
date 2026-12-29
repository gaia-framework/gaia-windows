using System.Diagnostics;
using System.Globalization;
using GaiaDesktop.WinUI.Controls;
using Microsoft.UI.System;
using Microsoft.UI.Xaml.Controls;

namespace MarkdownAcceptance;

public partial class App
{
    private async Task MeasureSyntaxRenderingAsync(bool enabled)
    {
        _renderer.IsSyntaxHighlightingEnabled = enabled;
        using var process = Process.GetCurrentProcess();
        long initialPrivateBytes = process.PrivateMemorySize64;

        const string shell = """
            ```bash
            # Build the project
            set -eu
            npm run build -- --mode "production"
            ```
            """;
        const string typescript = """
            ```typescript
            export function welcome(name: string): string {
                return "Hello, " + name;
            }
            ```
            """;
        string feed = string.Concat(Enumerable.Repeat($"## Setup\n\n{shell}\n\n{typescript}\n\n", 200));
        await MeasureSyntaxViewportAsync("Bash, cold process", shell, enabled);
        await MeasureSyntaxViewportAsync("TypeScript after Bash", typescript, enabled);
        await MeasureSyntaxViewportAsync("400 mixed fences", feed, enabled);

        process.Refresh();
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Highlighting {enabled}: process private memory change {(process.PrivateMemorySize64 - initialPrivateBytes) / 1048576.0:F1} MiB"));
        await MeasureSettledMemoryAsync(process, initialPrivateBytes);
    }

    private async Task MeasureSyntaxViewportAsync(string name, string source, bool enabled)
    {
        _renderer.Text = string.Empty;
        await UntilAsync(() => Blocks.ItemsSource is null);

        var watch = Stopwatch.StartNew();
        _renderer.Text = source;
        await UntilAsync(() => Blocks.ItemsSourceView?.Count > 0 && FirstViewportCode().Any());

        double firstLayout = watch.Elapsed.TotalMilliseconds;
        int realized = Realized();
        double? firstColor = null;

        if (enabled && !ThemeSettings.CreateForWindowId(_window.AppWindow.Id).HighContrast)
        {
            await UntilAsync(() => FirstViewportCode().Any(chunk =>
                Descendants<TextBlock>(chunk).Any(code => code.TextHighlighters.Count > 0)));
            firstColor = watch.Elapsed.TotalMilliseconds;
        }

        string color = firstColor?.ToString("F1", CultureInfo.InvariantCulture) is { } ms ? ms + " ms" : "plain";
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name}: highlighting={enabled}, {realized}/{Blocks.ItemsSourceView.Count} blocks realized, first viewport {firstLayout:F1} ms, first color {color}"));

        if (Blocks.ItemsSourceView.Count > 1)
        {
            await UntilAsync(() => _renderer.HasMeasuredDocumentWidth);
            Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name}: layout, color and full-document width ready by {watch.Elapsed.TotalMilliseconds:F1} ms"));
        }
    }

    private async Task MeasureSyntaxStreamAsync(bool enabled)
    {
        const int updates = 256;
        _renderer.IsSyntaxHighlightingEnabled = enabled;
        var builder = new System.Text.StringBuilder(1024 * 1024);

        for (int section = 1; builder.Length < 1024 * 1024; section++)
        {
            builder.Append("## Build ").Append(section).Append("\n\n");
            builder.Append("Install dependencies, run the checks, and review the output before publishing.\n\n");
            builder.Append("```bash\nset -eu\nnpm run build -- --mode \"production\"\n```\n\n");
            builder.Append("```typescript\nexport const release = { id: ").Append(section)
                .Append(", name: \"stable\" };\n```\n\n");
        }

        string source = builder.ToString();

        _renderer.IsStreaming = true;
        using var process = Process.GetCurrentProcess();
        long initialPrivateBytes = process.PrivateMemorySize64;
        var stream = Stopwatch.StartNew();

        for (int index = 1; index <= updates; index++)
        {
            _renderer.Text = source[..(source.Length * index / updates)];

            if (index % 4 == 0)
            {
                await Task.Delay(4);
            }
        }

        await UntilAsync(() => Blocks.ItemsSource is IEnumerable<string> chunks && string.Concat(chunks) == source);

        double streamTime = stream.Elapsed.TotalMilliseconds;
        int previewRealized = Realized();
        int previewChunks = Blocks.ItemsSourceView.Count;
        Require(previewRealized > 0 && previewRealized < previewChunks / 2 && !FirstViewportCode().Any(),
            "The streaming preview should use virtualized plain text.");

        var settle = Stopwatch.StartNew();

        _renderer.IsStreaming = false;
        await UntilAsync(() => Blocks.ItemsSource is IReadOnlyList<MarkdownDisplayBlock> && FirstViewportCode().Any());

        double firstLayout = settle.Elapsed.TotalMilliseconds;
        int formattedBlocks = Blocks.ItemsSourceView.Count;
        int formattedRealized = Realized();
        double? firstColor = null;

        if (enabled && !ThemeSettings.CreateForWindowId(_window.AppWindow.Id).HighContrast)
        {
            await UntilAsync(() => FirstViewportCode().Any(chunk =>
                Descendants<TextBlock>(chunk).Any(code => code.TextHighlighters.Count > 0)));
            firstColor = settle.Elapsed.TotalMilliseconds;
        }

        process.Refresh();
        double privateDelta = (process.PrivateMemorySize64 - initialPrivateBytes) / 1048576.0;
        string color = firstColor?.ToString("F1", CultureInfo.InvariantCulture) ?? "plain";
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Mixed stream: highlighting={enabled}, chars={source.Length}, updates={updates}, preview={streamTime:F1} ms, realized={previewRealized}/{previewChunks}, completion to layout={firstLayout:F1} ms, completion to first color={color}, formatted={formattedRealized}/{formattedBlocks}, private change={privateDelta:F1} MiB"));
        await UntilAsync(() => _renderer.HasMeasuredDocumentWidth);
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Mixed stream: final layout, color and full-document width ready by {settle.Elapsed.TotalMilliseconds:F1} ms after completion"));
    }

    private async Task MeasureSettledMemoryAsync(Process process, long initialPrivateBytes)
    {
        // Keep allocator noise at first paint distinguishable from the cost of keeping the viewport open.
        await Task.Delay(500);
        long managedBytes = GC.GetTotalMemory(forceFullCollection: true);
        process.Refresh();
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Settled viewport: private change {(process.PrivateMemorySize64 - initialPrivateBytes) / 1048576.0:F1} MiB, live managed heap {managedBytes / 1048576.0:F1} MiB"));
    }

    private IEnumerable<MarkdownCodeChunk> FirstViewportCode()
    {
        foreach (var chunk in Descendants<MarkdownCodeChunk>(_renderer))
        {
            var origin = chunk.TransformToVisual(_timeline).TransformPoint(default);

            if (chunk.ActualHeight > 0 && origin.Y < _timeline.ActualHeight && origin.Y + chunk.ActualHeight > 0)
            {
                yield return chunk;
            }
        }
    }
}
