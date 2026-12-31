using System.Diagnostics;
using GaiaDesktop.WinUI.Controls;
using Microsoft.UI.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MarkdownAcceptance;

public partial class App
{
    private async Task CheckHighlightingAsync()
    {
        const string sample = """
            # Build examples

            ```typescript
            interface Build { version: number }
            const build: Build = { version: 42 };
            ```

            ```javascript
            export function greet(name) {
                return `Hello, ${name}!`;
            }
            ```

            ```bash
            # Publish the build
            git clone https://example.org/project.git
            npm install
            output="dist"
            printf '%s\n' "$output"
            ```
            """;

        var scroll = Descendants<ScrollViewer>(_timeline).First();
        scroll.ChangeView(null, 0, null, true);
        _renderer.IsSyntaxHighlightingEnabled = true;

        _renderer.IsStreaming = true;
        _renderer.Text = sample;
        await UntilAsync(() => Blocks.ItemsSource is IEnumerable<string> chunks && string.Concat(chunks) == sample);
        Require(!CodeBodies().Any() && Texts().All(text => text.TextHighlighters.Count == 0),
            "A streaming preview started syntax highlighting.");

        _renderer.IsStreaming = false;
        await UntilAsync(() => CodeBodies().Count() == 3);

        if (ThemeSettings.CreateForWindowId(_window.AppWindow.Id).HighContrast)
        {
            await Task.Delay(150);
            Require(CodeBodies().All(body => body.TextHighlighters.Count == 0),
                "Contrast mode must use native system text colors.");
            Require(CodeBodies().Any(body => body.Text.Contains("git clone ", StringComparison.Ordinal) &&
                    body.Text.Contains("npm install", StringComparison.Ordinal)),
                "The system-contrast preview lost the shell commands.");
            await CaptureViewportAsync("markdown-syntax-contrast.png");

            Log("PASS native high-contrast syntax fallback");
            return;
        }

        var originalTheme = _timeline.RequestedTheme;

        _timeline.RequestedTheme = ElementTheme.Dark;
        await UntilAsync(() => CodeBodies().Count(body => body.ActualTheme == ElementTheme.Dark && body.TextHighlighters.Count >= 2) == 3);

        var shell = VerifySyntaxColors();
        var darkComment = ColorAt(shell, 1);

        await CaptureViewportAsync("markdown-syntax-dark.png");

        _timeline.RequestedTheme = ElementTheme.Light;
        await UntilAsync(() => shell.ActualTheme == ElementTheme.Light && ColorAt(shell, 1) is Color light && light != darkComment);
        await CaptureViewportAsync("markdown-syntax-light.png");
        Color lightComment = ColorAt(shell, 1)!.Value;

        _renderer.IsSyntaxHighlightingEnabled = false;
        await UntilAsync(() => CodeBodies().Count() == 3 && CodeBodies().All(body => body.TextHighlighters.Count == 0));
        _renderer.IsSyntaxHighlightingEnabled = true;

        // Line 64 ends inside a block comment. The next visual chunk must pick
        // up the same grammar scope despite CRLF normalization and virtualization.
        string fence = "```javascript\r\n" + string.Concat(Enumerable.Repeat("const value = 42;\r\n", 63)) +
            "/* first half\r\nsecond half */\r\nconst last = 7;\r\n```";
        var watch = Stopwatch.StartNew();
        _renderer.Text = fence;
        await UntilAsync(() =>
        {
            scroll.ChangeView(null, scroll.ScrollableHeight, null, true);

            return CodeBodies().Any(body => body.Text.StartsWith("second half", StringComparison.Ordinal) && ColorAt(body, 0) == lightComment);
        });
        var tail = CodeBodies().Single(body => body.Text.StartsWith("second half", StringComparison.Ordinal));
        Require(ColorAt(tail, tail.Text.IndexOf("7", StringComparison.Ordinal)) is Color number && number != lightComment,
            "The comment scope did not end correctly on the next native chunk.");
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"PASS CRLF multiline JavaScript: {watch.Elapsed.TotalMilliseconds:F1} ms assignment through colored continuation viewport"));

        scroll.ChangeView(null, 0, null, true);
        _renderer.Text = "```unknown-grammar\nconst untouched = 42;\n```";
        await UntilAsync(() => CodeBodies().Any(body => body.Text == "const untouched = 42;"));
        Require(((IReadOnlyList<MarkdownDisplayBlock>)Blocks.ItemsSource).All(block => block.Syntax is null),
            "An unknown grammar requested tokenization.");
        _renderer.Text = "```javascript\n" + string.Concat(Enumerable.Repeat("const tooLarge = 42;\n", 4000)) + "```";
        await UntilAsync(() => CodeBodies().Any(body => body.Text.Contains("tooLarge", StringComparison.Ordinal)));
        Require(((IReadOnlyList<MarkdownDisplayBlock>)Blocks.ItemsSource).All(block => block.Syntax is null) &&
                CodeBodies().All(body => body.TextHighlighters.Count == 0), "Oversized fences must keep fast plain text.");

        scroll.ChangeView(null, 0, null, true);
        _renderer.Text = string.Concat(Enumerable.Range(0, 60).Select(i => $"```js\nconst item{i} = 1;\n```\n\n"));
        await UntilAsync(() => CodeBodies().Any(body => body.Text == "const item0 = 1;" && body.TextHighlighters.Count > 0));

        var cached = CodeBodies().Where(body =>
            body.TransformToVisual(scroll).TransformPoint(default).Y >= scroll.ActualHeight + body.ActualHeight)
            .ToArray();
        Require(cached.Length > 0 && cached.All(body => body.TextHighlighters.Count == 0),
            "Syntax highlighting ran in the repeater's offscreen cache.");
        scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
        await UntilAsync(() =>
        {
            scroll.ChangeView(null, scroll.ScrollableHeight, null, true);

            return CodeBodies().Any(body => body.Text == "const item59 = 1;" && body.TextHighlighters.Count > 0);
        });

        Log("PASS offscreen code stayed plain until it entered the viewport");

        _renderer.Text = "```js\nconst obsolete = 123;\n```";
        await UntilAsync(() => CodeBodies().Any(body => body.Text == "const obsolete = 123;"));

        var obsoleteBody = CodeBodies().Single(body => body.Text == "const obsolete = 123;");
        _renderer.Text = "# Current answer";
        await UntilAsync(() => !obsoleteBody.IsLoaded && Texts().Any(text => text.Text == "Current answer"));
        await Task.Delay(100);
        Require(obsoleteBody.TextHighlighters.Count == 0, "A recycled code view kept stale syntax color.");

        _timeline.RequestedTheme = originalTheme;

        Log("PASS native JavaScript, TypeScript and Bash syntax colors, light/dark recolor, accessible selection, bounded highlighters, DP toggle and plain fallbacks");
    }

    private TextBlock VerifySyntaxColors()
    {
        var shell = CodeBodies().Single(body => body.Text.StartsWith("# Publish", StringComparison.Ordinal));
        var ts = CodeBodies().Single(body => body.Text.StartsWith("interface", StringComparison.Ordinal));
        var js = CodeBodies().Single(body => body.Text.StartsWith("export", StringComparison.Ordinal));
        Require(ColorAt(ts, ts.Text.IndexOf("42", StringComparison.Ordinal)) is not null &&
                ColorAt(js, js.Text.IndexOf("function", StringComparison.Ordinal)) is not null,
            "Missing native number or keyword color in TypeScript or JavaScript.");
        Require(ColorAt(shell, 1) is Color && ColorAt(shell, shell.Text.IndexOf("dist", StringComparison.Ordinal)) is Color,
            "Missing comment or string color in Bash.");

        foreach (string command in new[] { "git", "npm" })
        {
            int start = shell.Text.IndexOf(command + " ", StringComparison.Ordinal);
            Require(start >= 0 && ColorAt(shell, start) is Color first && ColorAt(shell, start + command.Length - 1) == first,
                $"The shell command name {command} is missing native syntax coloring.");
        }

        foreach (var body in CodeBodies())
        {
            Require(body.IsTextSelectionEnabled && body.TextHighlighters.Count <= 10,
                "The code body lost selection or created a highlighter per token.");
            var ranges = body.TextHighlighters.SelectMany(color => color.Ranges).OrderBy(range => range.StartIndex);
            int end = 0;

            foreach (var range in ranges)
            {
                Require(range.Length > 0 && range.StartIndex >= end && range.StartIndex + range.Length <= body.Text.Length,
                    "Invalid or overlapping syntax color ranges.");
                end = range.StartIndex + range.Length;
            }
        }

        return shell;
    }

    private IEnumerable<TextBlock> CodeBodies() => Texts().Where(text => text.FontFamily?.Source == "Consolas");

    private static Color? ColorAt(TextBlock text, int offset)
    {
        var match = text.TextHighlighters.FirstOrDefault(highlighter =>
            highlighter.Ranges.Any(range => offset >= range.StartIndex && offset < range.StartIndex + range.Length));

        return match is null ? null : ((SolidColorBrush)match.Foreground).Color;
    }
}
