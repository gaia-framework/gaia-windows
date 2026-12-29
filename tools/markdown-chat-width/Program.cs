#nullable enable

using System.Diagnostics;
using System.Reflection;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.Factories.ViewModels;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Companion;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Common.Selectors;
using GaiaDesktop.WinUI.Controls;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MarkdownChatWidth;

internal static class Program
{
    [STAThread]
    public static int Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(initialization =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new AcceptanceApp();
        });

        return Environment.ExitCode;
    }
}

internal sealed partial class AcceptanceApp : GaiaDesktop.WinUI.App
{
    private const string BlocksName = "Blocks";

    private static readonly string Report = Path.Combine(AppContext.BaseDirectory, "chat-width.txt");
    private readonly List<string> _failures = [];
    private Window _window = null!;
    private ListView _list = null!;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        File.WriteAllText(Report, string.Empty);

        try
        {
            // ChatPage resolves its view model and services on construction. All data
            // in this fixture is local; the actual page templates and controls are used.
            ServiceHost = new HostBuilder().ConfigureServices((_, services) =>
            {
                var contracts = new[] { typeof(ChatPageViewModel), typeof(CompanionViewModel) }
                    .SelectMany(model => model.GetConstructors().Single().GetParameters())
                    .Where(parameter => parameter.ParameterType.IsInterface && !parameter.HasDefaultValue)
                    .Select(parameter => parameter.ParameterType)
                    .Distinct();
                foreach (var contract in contracts)
                {
                    object service = contract == typeof(IChatMessageViewModelFactory)
                        ? new ChatMessageViewModelFactory()
                        : DispatchProxy.Create(contract, typeof(OfflineService));
                    services.AddSingleton(contract, service);
                }
                services.AddSingleton<CompanionViewModel>();
                services.AddTransient<ChatPageViewModel>();
            }).Build();
            var page = new ChatPage();
            var timeline = (ListView)page.FindName("ChatListView");
            _list = new ListView { ItemTemplate = timeline.ItemTemplate, ItemContainerStyle = timeline.ItemContainerStyle,
                Margin = timeline.Margin, SelectionMode = ListViewSelectionMode.None };
            _window = new Window { Content = _list };
            _window.AppWindow.IsShownInSwitchers = false;
            _window.AppWindow.MoveAndResize(new RectInt32(-12000, -12000, 1180, 650));
            _window.AppWindow.Show(false);
            var selector = (BotMessageDataTemplateSelector)page.Resources["BotMessageDataTemplateSelector"];

            foreach (string template in new[] { "BotMessageWithImageTemplate", "BotMessageWithoutImageTemplate" })
            {
                // Production normally keeps the media-capable template mounted from the first delta.
                selector.BotMessageWithImageTemplate = (DataTemplate)page.Resources[template];

                await CheckTemplateAsync(template);
                await CheckContentWidthsAsync(template);
            }

            if (_failures.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, _failures));

            Log("PASS");
        }
        catch (Exception ex)
        {
            Log(ex.ToString());
            Environment.ExitCode = 1;
        }
        finally
        {
            _referenceWindow?.Close();
            _window?.Close();
            Exit();
        }
    }

    private async Task CheckTemplateAsync(string template)
    {
        string wide = string.Join(' ', Enumerable.Repeat("The Windows client must wrap this long sentence at the available reading width.", 8));
        string body = string.Concat(Enumerable.Repeat(wide + "\n\n", 20)) +
            string.Concat(Enumerable.Repeat("**One step.**\n\n", 200)) +
            string.Concat(Enumerable.Repeat("Done.\n\n", 140));
        var answer = new MessageContentItem { Type = "text", Text = "Ready." };
        var message = new ChatMessageViewModel(new ChatMessageDto { Role = "assistant", Content = [answer] });
        _list.Items.Add(message);
        await UntilAsync(() => Descendants<MarkdownRenderer>(_list).Any(r => r.Text == "Ready." &&
            Descendants<TextBlock>(r).Any(t => t.Text == "Ready.")));
        var renderer = Descendants<MarkdownRenderer>(_list).Single();
        var bubble = FindAssistantCard(renderer);
        double shortWidth = bubble.ActualWidth;

        if (shortWidth > 200) _failures.Add($"{template} short answer expanded to {shortWidth}.");
        var scroll = Descendants<ScrollViewer>(_list).First();
        var blocks = (ItemsRepeater)renderer.FindName(BlocksName);

        foreach (var (rules, count) in new[] { ("---", 1), ("---\n\n***", 2) })
        {
            answer.Text = rules;
            await UntilAsync(() => blocks.ItemsSourceView?.Count == count &&
                blocks.TryGetElement(count - 1) is Border { Child: Border { Height: 1, ActualWidth: > 0 } });
            double expected = await ReferenceCardWidthAsync(rules, bubble);

            await CheckScrollAsync($"{template} {count} thematic break(s)", scroll, bubble, expected);

            var rule = (Border)((Border)blocks.TryGetElement(0)).Child;

            if (rule.ActualWidth < 32)
                _failures.Add($"{template} thematic break collapsed to {rule.ActualWidth} DIP.");
        }

        if (template == "BotMessageWithImageTemplate") message.Content.Add(new MessageContentItem { Type = "image" });
        var streaming = typeof(ChatMessageViewModel).GetProperty(nameof(ChatMessageViewModel.IsStreamingText))!;
        streaming.SetValue(message, true);
        answer.Text = body;
        await UntilAsync(() => blocks.ItemsSource is IEnumerable<string> && blocks.ItemsSourceView.Count > 2);

        await CheckScrollAsync(template + " streaming", scroll, bubble);
        streaming.SetValue(message, false);
        await UntilAsync(() => blocks.ItemsSource is not IEnumerable<string> && blocks.ItemsSourceView.Count >= 350);

        await CheckScrollAsync(template + " completed", scroll, bubble);
        _list.Items.Clear();
        await UntilAsync(() => !renderer.IsLoaded);

        var saved = new ChatMessageViewModel(new ChatMessageDto { Role = "assistant", Content = [new() { Type = "text", Text = body }] });

        if (template == "BotMessageWithImageTemplate") saved.Content.Add(new MessageContentItem { Type = "image" });
        _list.Items.Add(saved);
        await UntilAsync(() => Descendants<MarkdownRenderer>(_list).Any(r => ((ItemsRepeater)r.FindName(BlocksName)).ItemsSourceView?.Count >= 350));
        renderer = Descendants<MarkdownRenderer>(_list).Single();
        bubble = FindAssistantCard(renderer);

        await CheckScrollAsync(template + " history wide", scroll, bubble);

        double wideParagraphHeight = Descendants<TextBlock>(renderer).First(t => t.Text == wide).ActualHeight;
        double originalWidth = _list.ActualWidth;
        _window.AppWindow.Resize(new SizeInt32(560, 650));
        await UntilAsync(() => _list.ActualWidth < originalWidth - 100);

        double narrow = await CheckScrollAsync(template + " history narrow", scroll, bubble);
        double narrowParagraphHeight = Descendants<TextBlock>(renderer).First(t => t.Text == wide).ActualHeight;

        if (narrowParagraphHeight <= wideParagraphHeight) _failures.Add($"{template} paragraph failed to reflow.");
        Log($"{template} paragraph height wide/narrow {wideParagraphHeight:F1}/{narrowParagraphHeight:F1} DIP");

        if (narrow >= 560 || narrow <= 350) _failures.Add($"{template} failed narrow viewport reflow: {narrow}.");
        _window.AppWindow.Resize(new SizeInt32(1180, 650));
        await UntilAsync(() => _list.ActualWidth > originalWidth - 1);

        double wideAgain = await CheckScrollAsync(template + " history wide again", scroll, bubble);

        if (wideAgain < narrow + 200) _failures.Add($"{template} did not expand after resize.");

        // This compact document has independently realized heading, table, list and
        // code rows despite fitting in one short stream snapshot.
        _window.AppWindow.Resize(new SizeInt32(1180, 160));
        await UntilAsync(() => _list.ActualHeight < 185);

        var item = saved.Content[0];
        item.Text = "# Four quick steps\n\n| Task | State |\n| --- | --- |\n| Verify | Done |\n\n- Build\n- Test\n\n```sh\npwd\n```";
        await UntilAsync(() => ((ItemsRepeater)renderer.FindName(BlocksName)).ItemsSourceView?.Count == 6);

        double shortReference = await ReferenceCardWidthAsync(item.Text, bubble);

        await CheckScrollAsync(template + " short multi-block, shallow viewport", scroll, bubble, shortReference);
        item.Text = "All set.";
        await UntilAsync(() => Descendants<TextBlock>(renderer).Any(t => t.Text == "All set."));

        if (bubble.ActualWidth > 200) _failures.Add($"{template} single-row replacement retained the structured reply's width.");
        _window.AppWindow.Resize(new SizeInt32(1180, 650));
        Log($"{template} short reply {shortWidth:F1} DIP");
        _list.Items.Clear();
        await UntilAsync(() => !renderer.IsLoaded);
    }

    private async Task<double> CheckScrollAsync(string scenario, ScrollViewer scroll, Border bubble, double? expectedWidth = null)
    {
        // The first full-width frame may arrive asynchronously after data binding.
        // Compare scroll positions after that frame, while still asserting a wrong
        // or missing width when it never arrives.
        double target = expectedWidth ?? AvailableCardWidth(bubble);
        double tolerance = expectedWidth.HasValue ? Math.Max(4, target * 0.04) : 1;
        var initial = Stopwatch.StartNew();

        while (Math.Abs(bubble.ActualWidth - target) > tolerance && initial.Elapsed < TimeSpan.FromSeconds(1))
        {
            _list.UpdateLayout();
            await Task.Delay(16);
        }

        var widths = await MeasureScrollWidthsAsync(scenario, scroll, bubble);
        var renderer = Descendants<MarkdownRenderer>(bubble).Single();
        var blocks = (ItemsRepeater)renderer.FindName(BlocksName);
        int realized = Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(blocks))
            .Count(i => VisualTreeHelper.GetChild(blocks, i) is UIElement row && blocks.GetElementIndex(row) >= 0);
        Log($"{scenario} top/middle/end/top {string.Join("/", widths)} DIP, {realized}/{blocks.ItemsSourceView.Count} rows");

        if (expectedWidth is { } nativeWidth)
        {
            Log($"{scenario} native content reference {nativeWidth:F1} DIP; difference {widths[0] - nativeWidth:F1} DIP");

            if (widths.Any(w => Math.Abs(w - nativeWidth) > tolerance))
                _failures.Add($"{scenario} did not fit its content (reference {nativeWidth:F1}, actual {widths[0]:F1}).");
        }

        if (widths.Max() - widths.Min() > 1 || (expectedWidth is null && Math.Abs(widths[0] - AvailableCardWidth(bubble)) > 4))
            _failures.Add($"{scenario} did not hold the reading width.");

        if (blocks.ItemsSourceView.Count > 50 && realized >= 0.5 * blocks.ItemsSourceView.Count)
            _failures.Add($"{scenario} lost virtualization.");

        return widths[0];
    }

    private async Task<List<double>> MeasureScrollWidthsAsync(string scenario, ScrollViewer scroll, Border bubble)
    {
        var widths = new List<double>();

        foreach (double portion in new[] { 0d, 0.65, 1, 0 })
        {
            for (int i = 0; i < 4; i++)
            {
                scroll.ChangeView(null, portion * scroll.ScrollableHeight, null, true);
                await Task.Delay(45);
                _list.UpdateLayout();
            }

            double left = bubble.TransformToVisual(_list).TransformPoint(default).X;

            if (left < -1 || left + bubble.ActualWidth > _list.ActualWidth + 1)
                _failures.Add($"{scenario} extended outside the viewport at {portion}.");

            if (portion > 0 && scroll.ScrollableHeight > scroll.ViewportHeight && scroll.VerticalOffset <= 1)
                _failures.Add($"{scenario} did not leave the top of the document.");
            widths.Add(bubble.ActualWidth);
        }

        return widths;
    }

    private static Border FindAssistantCard(MarkdownRenderer renderer)
    {
        DependencyObject? node = renderer;

        while (node is not null && node is not ItemsControl { Name: "AssistantContentItems" })
            node = VisualTreeHelper.GetParent(node);

        while (node is not null && node is not Border)
            node = VisualTreeHelper.GetParent(node);

        return node as Border ?? throw new InvalidOperationException("The assistant content has no enclosing card.");
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        var time = Stopwatch.StartNew();

        while (!condition())
        {
            if (time.Elapsed > TimeSpan.FromSeconds(12)) throw new TimeoutException("Template did not reach the expected layout.");
            _list.UpdateLayout();
            await Task.Delay(10);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is T match) yield return match;

            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Log(string text) => File.AppendAllText(Report, text + Environment.NewLine);
}

public class OfflineService : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var type = targetMethod!.ReturnType;

        if (type == typeof(string)) return string.Empty;

        if (type == typeof(Task)) return Task.CompletedTask;

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var result = type.GetGenericArguments()[0];

            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(result)
                .Invoke(null, [result.IsValueType ? Activator.CreateInstance(result) : null]);
        }

        return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
    }
}
