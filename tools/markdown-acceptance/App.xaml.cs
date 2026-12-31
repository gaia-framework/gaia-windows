using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using GaiaDesktop.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Graphics;

namespace MarkdownAcceptance;

public partial class App : Application
{
    private readonly string _report = Path.Combine(AppContext.BaseDirectory, "markdown-acceptance.txt");
    private MarkdownRenderer _renderer = null!;
    private ListView _timeline = null!;
    private Window _window = null!;
    private ItemsRepeater Blocks => (ItemsRepeater)_renderer.FindName("Blocks");

    public App()
    {
        UnhandledException += (_, e) => Log(e.Exception.ToString());
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            await File.WriteAllTextAsync(_report, string.Empty);
            _renderer = new MarkdownRenderer();
            _timeline = new ListView { SelectionMode = ListViewSelectionMode.None };
            _window = new Window { Content = _timeline, Title = "GAIA Markdown acceptance" };
            _window.AppWindow.Resize(new SizeInt32(800, 600));
            _window.AppWindow.IsShownInSwitchers = false;
            _window.AppWindow.Move(new PointInt32(-16000, -16000));
            _timeline.Items.Add(new ListViewItem { Content = _renderer, HorizontalContentAlignment = HorizontalAlignment.Stretch });
            _window.Activate();
            await UntilAsync(() => _renderer.IsLoaded);

            var arguments = Environment.GetCommandLineArgs();
            bool streamBenchmarkOn = arguments.Contains("--syntax-stream-benchmark-on");

            if (streamBenchmarkOn || arguments.Contains("--syntax-stream-benchmark-off"))
            {
                await MeasureSyntaxStreamAsync(streamBenchmarkOn);

                Log("PASS");
                return;
            }

            bool benchmarkOn = arguments.Contains("--syntax-benchmark-on");

            if (benchmarkOn || arguments.Contains("--syntax-benchmark-off"))
            {
                await MeasureSyntaxRenderingAsync(benchmarkOn);

                Log("PASS");
                return;
            }

            await CheckListAlignmentAsync();
            await CheckFormattingAsync();
            await CaptureViewportAsync();

            await CheckKeyboardNavigationAsync();
            await CheckTableWidthSelectionAsync();
            await CheckCodeCopyAsync();
            await CheckNestedReadmeAsync();
            await CheckHighlightingAsync();

            string paragraph = "A paragraph of ordinary output with a **bold phrase** and the rest of the sentence.\n\n";
            await MeasureAsync("400 paragraphs", string.Concat(Enumerable.Repeat(paragraph, 400)));
            await MeasureAsync("1600 paragraphs", string.Concat(Enumerable.Repeat(paragraph, 1600)));
            await MeasureAsync("4000-line C# fence", "```csharp\n" + string.Concat(Enumerable.Repeat("    Console.WriteLine(value);\n", 4000)) + "```\n");
            await MeasureAsync("500 × 6 table", "| First | Second | Third | Fourth | Fifth | Sixth |\n|---|---|---|---|---|---|\n" +
                string.Concat(Enumerable.Repeat("| alpha | beta | gamma | delta | epsilon | zeta |\n", 500)));
            string readmeSection = "## Setup\n\nRun this command:\n\n```bash\nnpm install\n```\n\n";
            await MeasureAsync("1000-section nested README", "```markdown\n" +
                string.Concat(Enumerable.Repeat(readmeSection, 1000)) + "```\n");
            await MeasureAsync("GAIA README", await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "GaiaReadme.md")));

            string mixed = "# Review\n\nA **bold** line, an [external link](https://example.org/) and some `inline code`.\n\n> A quotation.\n\n- first\n- second\n\n";
            await MeasureAsync("1 MiB mixed document", string.Concat(Enumerable.Repeat(mixed, 1048576 / mixed.Length + 1)));

            await CheckStreamingAsync(paragraph);
            await CheckLargeStreamAsync(paragraph);
            await CheckRepeatedLoadsAsync();

            Log("PASS");
        }
        catch (Exception exception)
        {
            Log(exception.ToString());
            Environment.ExitCode = 1;
        }
        finally
        {
            _window?.Close();
            Exit();
        }
    }

    private async Task CheckKeyboardNavigationAsync()
    {
        _renderer.Text = "```sh\ngit status\n```\n\n[Read the guide](https://example.org/guide)";
        await UntilAsync(() => Texts().SelectMany(text => text.Inlines.OfType<Hyperlink>())
            .SelectMany(link => link.Inlines.OfType<Run>()).Any(run => run.Text == "Read the guide"));
        var copy = Descendants<MarkdownCodeCopyButton>(_renderer).Single();
        var link = Texts().SelectMany(text => text.Inlines.OfType<Hyperlink>()).Single();
        var item = (ListViewItem)_timeline.Items[0];
        var options = new FindNextElementOptions { SearchRoot = _timeline };

        async Task MoveAsync(FocusNavigationDirection direction, DependencyObject expected)
        {
            await FocusManager.TryMoveFocusAsync(direction, options);
            Require(ReferenceEquals(FocusManager.GetFocusedElement(_renderer.XamlRoot), expected),
                $"Keyboard focus failed to move {direction} to {expected.GetType().Name}.");
        }

        Require(copy.Focus(FocusState.Keyboard), "Cannot place keyboard focus on Copy code.");
        await MoveAsync(FocusNavigationDirection.Next, link);
        await MoveAsync(FocusNavigationDirection.Next, item);
        await MoveAsync(FocusNavigationDirection.Previous, link);
        await MoveAsync(FocusNavigationDirection.Previous, copy);

        Log("PASS keyboard focus across code and link rows, exit and reverse traversal");
    }

    private async Task CheckFormattingAsync()
    {
        _renderer.Text = """
            # Release notes

            Run **`git status` before publishing** and review the [release guide][docs].

            > Confirm the *release branch* before building the Windows package.

            - [x] Build the Windows client
            - [ ] Review the package

            ```csharp
            Console.WriteLine(42);
            ```

            | Configuration | Architecture |
            |---|---|
            | Release | x64 |

            Attachments: ![build chart](https://example.org/chart.png) and [local notes](file:///C:/data.txt).

            [docs]: https://example.org/guide
            """;
        await UntilAsync(() => Texts().Any(t => t.Text.Contains("git status", StringComparison.Ordinal)));

        var text = Texts().ToList();
        Require(AutomationProperties.GetHeadingLevel(text.Single(t => t.Text == "Release notes")) == AutomationHeadingLevel.Level1,
            "Heading was not exposed to assistive technology.");
        var nested = text.SelectMany(t => t.Inlines.OfType<Run>()).Single(r => r.Text == "git status");
        Require(nested.FontFamily.Source == "Consolas" && nested.FontWeight.Weight >= 600, "Lost nested inline formatting.");
        Require(text.Any(t => t.Text.Contains("Console.WriteLine(42);")), "Missing code fence.");

        var links = text.SelectMany(t => t.Inlines.OfType<Hyperlink>()).ToList();
        Require(links.Count == 1 && !Descendants<Image>(_renderer).Any(), "Unexpected navigation or image element.");

        Uri? invoked = null;
        _renderer.LinkInvoked += (_, e) => invoked = e.Uri;
        var linkText = text.Single(t => t.Inlines.Contains(links[0]));
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(linkText).GetChildren()
            .Single(child => child.GetAutomationControlType() == AutomationControlType.Hyperlink);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await UntilAsync(() => invoked?.AbsoluteUri == "https://example.org/guide");
        _renderer.IsTextSelectionEnabled = false;
        Require(Texts().All(t => !t.IsTextSelectionEnabled), "Selection DP was ignored.");
        _renderer.IsTextSelectionEnabled = true;

        Log("PASS native nested emphasis/code, reference link invocation, fence, image alt text and selection toggle");
    }

    private async Task CheckTableWidthSelectionAsync()
    {
        _renderer.Text = "| Command name | Description |\n| --- | --- |\n| npm start | Selected cell |";
        await UntilAsync(() => _renderer.HasMeasuredDocumentWidth && Texts().Any(t => t.Text == "Selected cell"));

        var cell = Texts().Single(t => t.Text == "Selected cell");
        double originalX = cell.TransformToVisual(_renderer).TransformPoint(default).X;
        cell.SelectAll();

        try
        {
            _renderer.FontSize = 22;
            await UntilAsync(() => _renderer.HasMeasuredDocumentWidth &&
                cell.TransformToVisual(_renderer).TransformPoint(default).X > originalX + 10);
            Require(cell.IsLoaded && cell.SelectedText == "Selected cell", "Table sizing interrupted the active text selection.");
        }
        finally
        {
            _renderer.ClearValue(Control.FontSizeProperty);
        }

        Log("PASS table columns reflowed for larger text and preserved the selected native cell");
    }

    private async Task CheckCodeCopyAsync()
    {
        _renderer.Text = "Inline `only`";
        await UntilAsync(() => Texts().Any(text => text.Text == "Inline only"));
        Require(!Descendants<MarkdownCodeCopyButton>(_renderer).Any(), "Inline code acquired a block toolbar.");

        _renderer.Text = "```bash\npwd\n```\n\n```typescript\nconst answer = 42;\n```";
        await UntilAsync(() => Descendants<MarkdownCodeCopyButton>(_renderer).Count() == 2);

        var copiedBlocks = new List<string>();

        foreach (var button in Descendants<MarkdownCodeCopyButton>(_renderer))
        {
            button.WriteText = copiedBlocks.Add;
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        }

        await UntilAsync(() => copiedBlocks.Count == 2);
        Require(copiedBlocks.Order().SequenceEqual(new[] { "const answer = 42;\n", "pwd\n" }),
            "A Copy button was bound to the wrong code block.");

        foreach (var (info, label) in new[] { ("bash", "bash"), ("typescript", "typescript"), ("", "Plain text") })
        {
            // Exceed the 16,384-character exact-layout threshold even for the shortest label.
            string body = string.Concat(Enumerable.Range(0, 1000).Select(i => $"    {label} line {i}  \r\n"));
            _renderer.Text = $"```{info}\r\n{body}```";
            await UntilAsync(() => Texts().Any(text => text.Text.Contains($"{label} line 0", StringComparison.Ordinal)) &&
                Texts().Any(text => text.Text == label) &&
                Descendants<MarkdownCodeCopyButton>(_renderer).Any());
            Require(Realized() < Blocks.ItemsSourceView.Count, "Long fence unexpectedly realized every chunk.");

            var button = Descendants<MarkdownCodeCopyButton>(_renderer).Single();
            Require(button.IsTabStop && AutomationProperties.GetAutomationId(button) == "CopyMarkdownCode",
                "Code copy is missing keyboard or automation access.");
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
            Require(peer.GetName() == "Copy code", "Code copy has no accessible action name.");

            var invoke = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);
            button.WriteText = _ => throw new InvalidOperationException("Test clipboard is busy.");
            invoke.Invoke();
            await UntilAsync(() => Texts().Any(text => text.Text == "Copy failed"));

            string? copied = null;
            button.WriteText = value => copied = value;
            invoke.Invoke();
            await UntilAsync(() => Texts().Any(text => text.Text == "Copied"));
            Require(copied == body, "Copy lost offscreen code, whitespace or original line endings.");
        }

        await UntilAsync(() => !Texts().Any(text => text.Text == "Copied"));

        Log("PASS native code toolbar for Bash, TypeScript and plain text, accessible invocation, failed copy, retry, full offscreen code and feedback reset");
    }

    private async Task CheckNestedReadmeAsync()
    {
        const string source = """
            Here’s a README you can adapt.

            ```markdown
            # Project Name

            A short description of what this project does.

            ## Features

            - Fast setup
            - Works offline

            ## Installation

            1. Clone the repository:

               ```bash
               git clone https://example.org/project.git
               ```

            2. Install dependencies:

               ```bash
               npm install
               ```

            ## Scripts

            | Command | Description |
            | --- | --- |
            | npm test | Runs the tests |

            ```

            Save the file as README.md.
            """;

        _renderer.RenderNestedMarkdownDocuments = true;

        _renderer.IsStreaming = true;
        _renderer.Text = source[..source.IndexOf("npm install", StringComparison.Ordinal)];
        await UntilAsync(() => Blocks.ItemsSource is IEnumerable<string> chunks && string.Concat(chunks) == _renderer.Text);
        _renderer.Text = source;
        await UntilAsync(() => Blocks.ItemsSource is IEnumerable<string> chunks && string.Concat(chunks) == source);

        _renderer.IsStreaming = false;
        await UntilAsync(() => Texts().Any(t => t.Text == "Project Name"));
        Require(_renderer.Text == source, "Formatting changed the original assistant reply.");

        var model = (IReadOnlyList<MarkdownDisplayBlock>)Blocks.ItemsSource;
        Require(model.Count(b => b.CodeHeader?.Language == "bash") == 2 && model.Count(b => b.CodeHeader is not null) == 2,
            "Expected independent Bash examples in the README.");
        Require(model[^1].Runs.Single().Text == "Save the file as README.md.", "Lost the closing assistant prose.");

        var buttons = Descendants<MarkdownCodeCopyButton>(_renderer).ToList();
        Require(buttons.Count >= 1, "The README has no realized Copy button.");
        string? copied = null;
        buttons[0].WriteText = value => copied = value;
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(buttons[0]);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await UntilAsync(() => copied is not null);
        Require(copied!.TrimEnd('\r', '\n') == "git clone https://example.org/project.git",
            "The first code block copied Markdown wrapper text.");

        double Gap(int index) => ((FrameworkElement)((Border)Blocks.TryGetElement(index)).Child).Margin.Top;
        Require(Gap(0) == 0 && Gap(1) > Gap(2) && Gap(2) > Gap(5),
            "Expected a flush opening, a section break, and tighter spacing within the list.");
        await UntilAsync(() => !Texts().Any(t => t.Text == "Copied"));

        // Match a narrow chat window for the visual regression capture.
        SizeInt32 originalSize = _window.AppWindow.Size;
        double originalWidth = _timeline.ActualWidth;
        _window.AppWindow.Resize(new SizeInt32(560, 760));
        await UntilAsync(() => _timeline.ActualWidth < originalWidth);
        await CaptureViewportAsync("markdown-readme-preview.png");
        _window.AppWindow.Resize(originalSize);
        await UntilAsync(() => Math.Abs(_timeline.ActualWidth - originalWidth) < 1);

        _renderer.RenderNestedMarkdownDocuments = false;
        await UntilAsync(() => Texts().Any(t => t.Text == "markdown"));
        _renderer.RenderNestedMarkdownDocuments = true;
        _renderer.Text = "```markdown\n# Copy this source\n\n- Keep the bullets\n```";
        await UntilAsync(() => Texts().Any(t => t.Text.Contains("# Copy this source", StringComparison.Ordinal)));
        Require(Descendants<MarkdownCodeCopyButton>(_renderer).Count() == 1,
            "A source-only Markdown sample lost its Copy action.");

        Log("PASS nested README streaming, headings, semantic gaps, per-command Copy, trailing prose, strict mode and standalone source");
    }

    private async Task CaptureViewportAsync(string filename = "markdown-viewport.png")
    {
        _timeline.UpdateLayout();

        // An offscreen capture needs an opaque canvas to reproduce the window backdrop.
        _timeline.Background = new SolidColorBrush(_timeline.ActualTheme == ElementTheme.Dark
            ? Microsoft.UI.ColorHelper.FromArgb(255, 32, 32, 32)
            : Microsoft.UI.Colors.White);
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(_timeline);
        _timeline.ClearValue(Control.BackgroundProperty);
        var pixels = await bitmap.GetPixelsAsync();
        string path = Path.Combine(AppContext.BaseDirectory, filename);
        await using var output = File.Create(path);
        using var stream = output.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels.ToArray());
        await encoder.FlushAsync();
    }

    private async Task MeasureAsync(string name, string source)
    {
        var scroll = Descendants<ScrollViewer>(_timeline).First();
        scroll.ChangeView(null, 0, null, true);
        _renderer.Text = string.Empty;
        await UntilAsync(() => Blocks.ItemsSource is null);

        var watch = Stopwatch.StartNew();
        _renderer.Text = source;
        await UntilAsync(() => Blocks.ItemsSourceView?.Count > 0 && Realized() > 0);

        double first = watch.Elapsed.TotalMilliseconds;
        int count = Blocks.ItemsSourceView.Count;
        int visible = Realized();

        if (name == "1000-section nested README")
        {
            Require(count == 3000, "Wrapped README lost headings, instructions or command samples.");
        }

        if (name == "500 × 6 table")
        {
            Require(Texts().Any(t => t.Text == "alpha" && AutomationProperties.GetHelpText(t) == "First"),
                "A table cell lost its column header.");
        }

        if (count >= 100)
            Require(visible < count / 2, $"Unbounded first viewport for {name}: {visible}/{count}.");
        watch.Restart();

        // StackLayout refines heterogeneous size estimates as additional rows are realized.
        await UntilAsync(() =>
        {
            if (Blocks.TryGetElement(count - 1) is not null)
                return true;
            scroll.ChangeView(null, scroll.ScrollableHeight, null, true);

            return false;
        });
        double scrollMs = watch.Elapsed.TotalMilliseconds;
        bool renderNestedMarkdown = _renderer.RenderNestedMarkdownDocuments;
        var parse = await Task.Run(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var stopwatch = Stopwatch.StartNew();
            MarkdownBlockParser.Parse(source, CancellationToken.None, renderNestedMarkdown);

            return (Time: stopwatch.Elapsed.TotalMilliseconds, Bytes: GC.GetAllocatedBytesForCurrentThread() - before);
        });
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name}: {source.Length} UTF-16 chars, {count} blocks, {visible} initially realized, {first:F1} ms assignment to first layout, {scrollMs:F1} ms to last block, {parse.Time:F1} ms standalone parse and projection, {parse.Bytes} allocated bytes on parser thread"));
    }

    private async Task CheckStreamingAsync(string paragraph)
    {
        _timeline.SelectedItem = null;
        var scroll = Descendants<ScrollViewer>(_timeline).First();
        scroll.ChangeView(null, 0, null, true);
        _renderer.Text = string.Empty;
        await UntilAsync(() => Blocks.ItemsSource is null);

        _renderer.IsStreaming = true;
        string full = string.Concat(Enumerable.Repeat(paragraph, 400));
        var watch = Stopwatch.StartNew();

        for (int i = 1; i <= 16; i++)
        {
            _renderer.Text = full[..(full.Length * i / 16)];
            await Task.Delay(8);
        }
        await UntilAsync(() => Blocks.ItemsSource is IEnumerable<string> chunks && string.Concat(chunks) == full);

        double stream = watch.Elapsed.TotalMilliseconds;

        _renderer.IsStreaming = false;
        watch.Restart();
        await UntilAsync(() => Blocks.ItemsSourceView?.Count == 400 && Realized() > 0);
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"16 live updates: {stream:F1} ms including pacing and coalescing; completion to formatted viewport {watch.Elapsed.TotalMilliseconds:F1} ms"));

        _renderer.Text = full + full;
        await Task.Yield();
        _renderer.Text = "# Replacement";
        await UntilAsync(() => Texts().Any(t => t.Text == "Replacement"));

        var row = _timeline.Items[0];
        _timeline.Items.Clear();
        await UntilAsync(() => !_renderer.IsLoaded);
        _renderer.Text = "# Recycled";
        _timeline.Items.Add(row);
        await UntilAsync(() => Texts().Any(t => t.Text == "Recycled"));
        _renderer.Text = string.Empty;
        await UntilAsync(() => Blocks.ItemsSource is null);

        Log("PASS exact streamed text, final formatting, replacement, unload, reuse and clear");
    }

    private async Task CheckLargeStreamAsync(string paragraph)
    {
        const int paragraphs = 12500;
        const int updates = 256;
        string source = string.Concat(Enumerable.Repeat(paragraph, paragraphs));

        _renderer.IsStreaming = true;
        var watch = Stopwatch.StartNew();
        var assign = new Stopwatch();

        for (int i = 1; i <= updates; i++)
        {
            string snapshot = source[..(source.Length * i / updates)];
            assign.Start();
            _renderer.Text = snapshot;
            assign.Stop();

            if (i % 4 == 0)
                await Task.Delay(4);
        }

        await UntilAsync(() => Blocks.ItemsSource is IEnumerable<string> chunks && string.Concat(chunks) == source);

        double elapsed = watch.Elapsed.TotalMilliseconds;
        int previewBlocks = Blocks.ItemsSourceView.Count;
        int previewRealized = Realized();
        Require(previewRealized > 0 && previewRealized < previewBlocks / 2, "Large live preview was not virtualized.");

        var raw = ((IEnumerable<string>)Blocks.ItemsSource).First();
        var first = (Border)Blocks.TryGetElement(0);
        Require(((TextBlock)first.Child).Text == MarkdownStreamPreview.DisplayText(raw, true), "Unexpected boundary newline.");
        watch.Restart();

        _renderer.IsStreaming = false;
        await UntilAsync(() => Blocks.ItemsSourceView?.Count == paragraphs && Realized() > 0);
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{source.Length} chars in {updates} updates: {elapsed:F1} ms including pacing, {assign.Elapsed.TotalMilliseconds:F1} ms in Text setters, {previewRealized}/{previewBlocks} preview chunks realized, {watch.Elapsed.TotalMilliseconds:F1} ms to final viewport"));
    }

    private async Task CheckRepeatedLoadsAsync()
    {
        const int cycles = 24;
        string table = "| Name | Value |\n|---|---|\n" +
            string.Concat(Enumerable.Repeat("| Engine | Native |\n", 500));
        using var process = Process.GetCurrentProcess();
        var checkpoints = new List<long>();
        var watch = Stopwatch.StartNew();

        for (int i = 0; i < cycles; i++)
        {
            _renderer.Text = table;
            await UntilAsync(() => Blocks.ItemsSourceView?.Count == 501 && Realized() > 0);
            Require(Realized() < 100, "Table realized unbounded rows on reloading.");
            _renderer.Text = string.Empty;
            await UntilAsync(() => Blocks.ItemsSource is null && Realized() == 0);

            if ((i + 1) % 8 == 0)
            {
                await Task.Run(() =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                });
                process.Refresh();
                checkpoints.Add(process.PrivateMemorySize64 / (1024 * 1024));
            }
        }

        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cycles} table load/clear cycles in {watch.Elapsed.TotalMilliseconds:F1} ms; private MiB after cycles 8/16/24: {string.Join("/", checkpoints)}"));
    }

    private IEnumerable<TextBlock> Texts() => Descendants<TextBlock>(_renderer);

    private int Realized()
    {
        int count = VisualTreeHelper.GetChildrenCount(Blocks);

        return Enumerable.Range(0, count).Count(i => VisualTreeHelper.GetChild(Blocks, i) is UIElement element && Blocks.GetElementIndex(element) >= 0);
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();

        while (true)
        {
            _timeline.UpdateLayout();

            if (condition())
                return;

            if (watch.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException($"UI did not settle. Blocks={Blocks.ItemsSourceView?.Count}, realized={Realized()}; visible text: {string.Join(" | ", Texts().Take(5).Select(t => t.Text))}");
            await Task.Delay(1);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);

            if (child is T match)
                yield return match;

            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }

    private void Log(string line) => File.AppendAllText(_report, line + Environment.NewLine);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
