#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Imaging;

namespace MarkdownChatWidth;

internal sealed partial class AcceptanceApp
{
    private Window? _referenceWindow;
    private MarkdownRenderer? _referenceRenderer;
    private double _referenceSecondColumn;

    private const string Readme = """
        Here's a README you can adapt.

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
        | npm run lint | Checks formatting |

        ```

        Save the file as README.md.
        """;

    private async Task CheckContentWidthsAsync(string template)
    {
        var scroll = Descendants<ScrollViewer>(_list).First();
        var answer = new MessageContentItem { Type = "text", Text = Readme };
        var message = new ChatMessageViewModel(new ChatMessageDto { Role = "assistant", Content = [answer] });

        if (template == "BotMessageWithImageTemplate") message.Content.Add(new MessageContentItem { Type = "image" });
        _list.Items.Add(message);
        await UntilAsync(() => Descendants<MarkdownRenderer>(_list).Any(r =>
            Descendants<TextBlock>(r).Any(t => t.Text == "Project Name")));
        var renderer = Descendants<MarkdownRenderer>(_list).Single();
        var blocks = (ItemsRepeater)renderer.FindName("Blocks");
        var card = FindAssistantCard(renderer);
        double readmeWidth = await ReferenceCardWidthAsync(Readme, card);

        await CheckScrollAsync(template + " compact README", scroll, card, readmeWidth);

        if (template == "BotMessageWithoutImageTemplate")
        {
            var size = _window.AppWindow.Size;
            _window.AppWindow.Resize(new SizeInt32(size.Width, 1080));
            await UntilAsync(() => _list.ActualHeight > 700);
            await CaptureReadmeAsync();
            _window.AppWindow.Resize(size);
            await UntilAsync(() => _list.ActualHeight < 700);
        }

        await CheckTableColumnsAsync(template + " README", blocks, blocks.ItemsSourceView.Count - 4, _referenceSecondColumn);
        scroll.ChangeView(null, 0, null, true);
        var streaming = typeof(ChatMessageViewModel).GetProperty(nameof(ChatMessageViewModel.IsStreamingText))!;

        foreach (var (label, widest) in new[]
        {
            ("prose", "Release the Windows desktop application after the checks have passed."),
            ("code", "```bash\ngit clone https://example.org/clients/production-windows-workspace.git\n```"),
            ("table", "| Service | Description |\n| --- | --- |\n| Authentication and discovery | OK |\n| API | Validates the selected server and active session |")
        })
        {
            // A narrow top and tail put the sole widest block outside the initial
            // realization window. The table's widest cells are on different rows.
            const int rowsBefore = 2200;
            string narrow = "Ready.\n\n";
            string source = string.Concat(Enumerable.Repeat(narrow, rowsBefore)) + widest + "\n\n" +
                string.Concat(Enumerable.Repeat(narrow, 3100));
            double expected = await ReferenceCardWidthAsync(widest, card);
            double secondColumn = _referenceSecondColumn;
            double rawExpected = await ReferenceCardWidthAsync(widest, card, streaming: true);
            streaming.SetValue(message, true);
            answer.Text = source;
            await UntilAsync(() => blocks.ItemsSource is IEnumerable<string> chunks && string.Concat(chunks) == source);

            int prefixLength = rowsBefore * narrow.Length;
            int widestChunk = 0;

            if (blocks.ItemsSource is not IEnumerable<string> streamChunks)
                throw new InvalidOperationException("The Markdown preview is no longer streaming text chunks.");

            foreach (var length in streamChunks.Select(chunk => chunk.Length))
            {
                if (prefixLength < length) break;
                prefixLength -= length;
                widestChunk++;
            }

            if (blocks.TryGetElement(widestChunk) is not null)
                _failures.Add($"{template} widest {label} stream chunk was already realized at the top.");

            await CheckScrollAsync(template + " streaming hidden " + label, scroll, card, rawExpected);
            streaming.SetValue(message, false);
            await UntilAsync(() => blocks.ItemsSource is not IEnumerable<string> && blocks.ItemsSourceView?.Count > 5000);

            if (blocks.TryGetElement(rowsBefore) is not null)
                _failures.Add($"{template} {label} was already realized at the top.");

            await CheckScrollAsync(template + " completed hidden " + label, scroll, card, expected);

            if (label == "table")
            {
                // The surrounding rows all have the same height. Scroll the outer
                // list near the table before asking the virtualized row to move.
                var tableOffset = scroll.ExtentHeight * rowsBefore / blocks.ItemsSourceView.Count;
                scroll.ChangeView(null, tableOffset - scroll.ViewportHeight / 2, null, true);
                await UntilAsync(() => blocks.TryGetElement(rowsBefore) is not null);
                await CheckTableColumnsAsync(template, blocks, rowsBefore, secondColumn);
                scroll.ChangeView(null, 0, null, true);
                double originalWidth = _list.ActualWidth;
                _window.AppWindow.Resize(new SizeInt32(420, 650));
                await UntilAsync(() => _list.ActualWidth < originalWidth - 100);

                double narrowWidth = await CheckScrollAsync(template + " narrow table", scroll, card,
                    Math.Min(expected, AvailableCardWidth(card)));

                if (narrowWidth >= expected - 10) _failures.Add($"{template} table failed to fit its narrowed host.");
                _window.AppWindow.Resize(new SizeInt32(1180, 650));
                await UntilAsync(() => _list.ActualWidth > originalWidth - 1);

                await CheckScrollAsync(template + " table wide again", scroll, card, expected);
                _list.Items.Clear();
                await UntilAsync(() => !renderer.IsLoaded);

                var history = new ChatMessageViewModel(new ChatMessageDto
                {
                    Role = "assistant", Content = [new() { Type = "text", Text = source }]
                });

                if (template == "BotMessageWithImageTemplate") history.Content.Add(new MessageContentItem { Type = "image" });
                _list.Items.Add(history);
                await UntilAsync(() => Descendants<MarkdownRenderer>(_list).Any(candidate =>
                    ((ItemsRepeater)candidate.FindName("Blocks")).ItemsSourceView?.Count > 5000));
                renderer = Descendants<MarkdownRenderer>(_list).Single();

                await CheckScrollAsync(template + " fresh history hidden table", scroll, FindAssistantCard(renderer), expected);
            }
        }
        _list.Items.Clear();
        await UntilAsync(() => !renderer.IsLoaded);
    }

    private async Task CaptureReadmeAsync()
    {
        _list.Background = new SolidColorBrush(_list.ActualTheme == ElementTheme.Dark
            ? Microsoft.UI.ColorHelper.FromArgb(255, 32, 32, 32)
            : Microsoft.UI.Colors.White);
        _list.UpdateLayout();
        var image = new RenderTargetBitmap();
        await image.RenderAsync(_list);
        _list.ClearValue(Control.BackgroundProperty);
        var pixels = await image.GetPixelsAsync();
        await using var output = File.Create(Path.Combine(AppContext.BaseDirectory, "chat-compact-readme.png"));
        using var stream = output.AsRandomAccessStream();
        var png = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        png.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)image.PixelWidth, (uint)image.PixelHeight, 96, 96, pixels.ToArray());
        await png.FlushAsync();
    }

    private double AvailableCardWidth(Border card)
    {
        // The horizontal insets are symmetrical except for the explicit message
        // margin. Use the native ListViewItem content slot, not a fixed window cap.
        var container = (ListViewItem)_list.ContainerFromIndex(0);

        return Math.Min(card.MaxWidth, container.ActualWidth - container.Padding.Left - container.Padding.Right -
            card.Margin.Left - card.Margin.Right - 2); // Message presenter's column spacing.
    }

    private async Task CheckTableColumnsAsync(string template, ItemsRepeater blocks, int index, double reference)
    {
        blocks.GetOrCreateElement(index).StartBringIntoView();
        await UntilAsync(() => blocks.TryGetElement(index + 2) is Border { ActualWidth: > 0 });

        var starts = new List<double>();

        for (int i = 0; i < 3; i++)
        {
            var host = (Border)blocks.TryGetElement(index + i);
            var cells = Descendants<TextBlock>(host).Where(t => t.Padding.Left > 0).ToArray();

            if (cells.Length != 2) throw new InvalidOperationException("Two native table cells were expected.");
            double first = cells[0].TransformToVisual(blocks).TransformPoint(default).X;
            starts.Add(cells[1].TransformToVisual(blocks).TransformPoint(default).X - first);
        }
        Log($"{template} second column x={starts[0]:F1} DIP, native content reference {reference:F1} DIP");

        if (Math.Abs(starts[0] - reference) > Math.Max(3, reference * 0.04))
            _failures.Add($"{template} second column did not follow the natural first-column width.");

        if (starts.Max() - starts.Min() > 1) _failures.Add($"{template} table columns changed position across rows.");
    }

    private async Task<double> ReferenceCardWidthAsync(string markdown, Border card, bool streaming = false)
    {
        if (_referenceRenderer is null)
        {
            _referenceRenderer = new MarkdownRenderer { RenderNestedMarkdownDocuments = true, IsSyntaxHighlightingEnabled = false };
            _referenceWindow = new Window { Content = _referenceRenderer };
            _referenceWindow.AppWindow.IsShownInSwitchers = false;
            _referenceWindow.AppWindow.MoveAndResize(new RectInt32(-14000, -10000, 1200, 1900));
            _referenceWindow.AppWindow.Show(false);
            await UntilAsync(() => _referenceRenderer.IsLoaded);
        }

        var r = _referenceRenderer;
        var blocks = (ItemsRepeater)r.FindName("Blocks");
        r.Text = string.Empty;
        await UntilAsync(() => blocks.ItemsSource is null);
        r.IsStreaming = streaming;
        r.Text = markdown;
        await UntilAsync(() => blocks.ItemsSourceView?.Count > 0 &&
            (blocks.ItemsSource is IEnumerable<string>) == streaming &&
            blocks.TryGetElement(blocks.ItemsSourceView.Count - 1) is not null);

        // Measure only native presentation elements in this independent reference
        // window. The MarkdownRenderer's desired width and width planning are bypassed.
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
        double contentWidth = 0;
        var columns = new List<double>();
        const double tableColumnSpacing = 6;

        for (int i = 0; i < blocks.ItemsSourceView.Count; i++)
        {
            var row = (FrameworkElement)((Border)blocks.TryGetElement(i)).Child;
            var cells = (row as Panel)?.Children.OfType<TextBlock>().Where(t => t.Padding.Left > 0).ToArray();

            if (cells is { Length: >= 2 })
            {
                for (int column = 0; column < cells.Length; column++)
                {
                    if (columns.Count <= column) columns.Add(0);
                    cells[column].Measure(unbounded);
                    columns[column] = Math.Max(columns[column], cells[column].DesiredSize.Width);
                }
            }
            else
            {
                row.Measure(unbounded);
                contentWidth = Math.Max(contentWidth, row.DesiredSize.Width);
            }
        }
        _referenceSecondColumn = columns.Count >= 2 ? columns[0] + tableColumnSpacing : 0;

        if (columns.Count > 0)
            contentWidth = Math.Max(contentWidth, columns.Sum() + (columns.Count - 1) * tableColumnSpacing);

        return contentWidth + card.Padding.Left + card.Padding.Right + card.BorderThickness.Left + card.BorderThickness.Right;
    }
}
