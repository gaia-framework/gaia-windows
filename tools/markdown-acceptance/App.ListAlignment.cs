using GaiaDesktop.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Windows.Foundation;
using Windows.Graphics;

namespace MarkdownAcceptance;

public partial class App
{
    private async Task CheckListAlignmentAsync()
    {
        const string source = """
            1. **Clone the repository and choose the branch you want to test before installing the dependencies and starting the application.**

               ```bash
               git clone https://example.org/project.git
               ```

            ---

            9. **Install the dependencies.**

               ```bash
               npm install
               ```

            10. **Run the application.**

                ```bash
                npm start
                ```

                1. **Validate the nested configuration.**

                   ```bash
                   npm test
                   ```
            """;

        SizeInt32 originalSize = _window.AppWindow.Size;
        double originalWidth = _timeline.ActualWidth;
        _window.AppWindow.Resize(new SizeInt32(510, 960));
        await UntilAsync(() => _timeline.ActualWidth < originalWidth);
        _renderer.Text = source;
        await UntilAsync(() => Descendants<MarkdownCodeChunk>(_renderer).Count() == 4);

        var cases = new[]
        {
            (Marker: "1.", Instruction: "Clone the repository", Command: "git clone"),
            (Marker: "9.", Instruction: "Install the dependencies", Command: "npm install"),
            (Marker: "10.", Instruction: "Run the application", Command: "npm start"),
            (Marker: "nested 1.", Instruction: "Validate the nested", Command: "npm test")
        };
        var positions = new List<(double First, double Last, double Code)>();

        foreach (var example in cases)
        {
            var text = Texts().Single(t => t.Text.Contains(example.Instruction, StringComparison.Ordinal));
            var run = text.Inlines.OfType<Run>().Single(r => r.Text.StartsWith(example.Instruction, StringComparison.Ordinal));
            var first = run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var last = first;

            for (int i = 1; i < run.Text.Length; i++)
            {
                var next = run.ContentStart.GetPositionAtOffset(i, LogicalDirection.Forward)
                    .GetCharacterRect(LogicalDirection.Forward);

                if (next.Y > last.Y)
                    last = next;
            }

            Require(text.IsTextSelectionEnabled, $"Selection was lost for {example.Marker}");

            if (example.Marker == "1.")
                Require(last.Y > first.Y, "The long instruction must wrap to exercise its hanging indent.");

            var code = Descendants<MarkdownCodeChunk>(_renderer).Single(chunk =>
                Descendants<TextBlock>(chunk).Any(t => t.Text.StartsWith(example.Command, StringComparison.Ordinal)));
            var transform = text.TransformToVisual(_renderer);
            double firstX = transform.TransformPoint(new Point(first.X, first.Y)).X;
            double lastX = transform.TransformPoint(new Point(last.X, last.Y)).X;
            double codeX = code.TransformToVisual(_renderer).TransformPoint(new Point()).X;
            positions.Add((firstX, lastX, codeX));
            Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"List {example.Marker}: first instruction x={firstX:F2}, wrapped line x={lastX:F2}, code box x={codeX:F2} DIP"));
        }

        await CaptureViewportAsync("markdown-list-alignment.png");
        Require(positions.All(p => Math.Abs(p.First - p.Code) < 0.5 && Math.Abs(p.Last - p.Code) < 0.5),
            "Code fences and wrapped lines must start at the instruction text.");
        Require(Math.Abs(positions[1].First - positions[2].First) < 0.5 && positions[3].First > positions[2].First,
            "List siblings must share a text column and nested instructions must indent.");

        var ordinal = Texts().Single(t => t.Text == "10.");
        var ordinalPeer = FrameworkElementAutomationPeer.CreatePeerForElement(ordinal);
        Require(ordinalPeer.GetName() == "10." && ordinalPeer.IsControlElement() && ordinal.IsTextSelectionEnabled,
            "The list marker lost its accessible name or native text selection.");
        _renderer.IsTextSelectionEnabled = false;
        Require(Texts().All(t => !t.IsTextSelectionEnabled), "The selection setting was ignored within a list.");
        _renderer.IsTextSelectionEnabled = true;

        var scroll = Descendants<ScrollViewer>(_timeline).First();
        string lines = string.Concat(Enumerable.Range(0, 180).Select(i => $"   echo line {i}\n"));
        _renderer.Text = "1. **Run the long script.**\n\n   ```bash\n" + lines + "   ```";
        await UntilAsync(() => Texts().Any(t => t.Text.Contains("Run the long script", StringComparison.Ordinal)));

        double openingX = Descendants<MarkdownCodeChunk>(_renderer).First().TransformToVisual(_renderer).TransformPoint(new Point()).X;
        await UntilAsync(() =>
        {
            scroll.ChangeView(null, scroll.ScrollableHeight, null, true);

            return Texts().Any(t => t.Text.Contains("echo line 179", StringComparison.Ordinal));
        });
        var ending = Descendants<MarkdownCodeChunk>(_renderer).Single(chunk =>
            Descendants<TextBlock>(chunk).Any(t => t.Text.Contains("echo line 179", StringComparison.Ordinal)));
        double endingX = ending.TransformToVisual(_renderer).TransformPoint(new Point()).X;
        Require(Math.Abs(endingX - openingX) < 0.5, "The virtualized final code chunk moved out of the list's body column.");
        scroll.ChangeView(null, 0, null, true);
        _window.AppWindow.Resize(originalSize);
        await UntilAsync(() => Math.Abs(_timeline.ActualWidth - originalWidth) < 1);
        Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"PASS native list hanging indents, marker widths, nesting, selection and code continuations ({openingX:F2}/{endingX:F2} DIP)"));
    }
}
