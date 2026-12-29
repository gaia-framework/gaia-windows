using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Controls;

/// <summary>Displays Markdown as selectable, virtualized WinUI content in the enclosing scroll viewport.</summary>
public sealed partial class MarkdownRenderer : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MarkdownRenderer), new PropertyMetadata(string.Empty, OnSourceChanged));

    public static readonly DependencyProperty IsStreamingProperty = DependencyProperty.Register(
        nameof(IsStreaming), typeof(bool), typeof(MarkdownRenderer), new PropertyMetadata(false, OnSourceChanged));

    public static readonly DependencyProperty RenderNestedMarkdownDocumentsProperty = DependencyProperty.Register(
        nameof(RenderNestedMarkdownDocuments), typeof(bool), typeof(MarkdownRenderer), new PropertyMetadata(false, OnSourceChanged));

    public static readonly DependencyProperty IsSyntaxHighlightingEnabledProperty = DependencyProperty.Register(
        nameof(IsSyntaxHighlightingEnabled), typeof(bool), typeof(MarkdownRenderer), new PropertyMetadata(true, OnPresentationChanged));

    public static readonly DependencyProperty IsTextSelectionEnabledProperty = DependencyProperty.Register(
        nameof(IsTextSelectionEnabled), typeof(bool), typeof(MarkdownRenderer), new PropertyMetadata(true, OnPresentationChanged));

    private readonly MarkdownStreamPreview _preview = new();
    private DispatcherQueueTimer? _streamTimer;
    private CancellationTokenSource? _parse;
    private bool _queued;
    private bool _loaded;

    public MarkdownRenderer()
    {
        InitializeComponent();
        Blocks.ElementClearing += static (_, args) => ((Border)args.Element).Child = null;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string Text
    {
        get => (string?)GetValue(TextProperty) ?? string.Empty;
        set => SetValue(TextProperty, value);
    }

    /// <summary>Coalesces incoming snapshots as plain text until the final Markdown is available.</summary>
    public bool IsStreaming
    {
        get => (bool)GetValue(IsStreamingProperty);
        set => SetValue(IsStreamingProperty, value);
    }

    /// <summary>Formats recognizable fenced Markdown documents containing their own fenced examples in assistant output.</summary>
    public bool RenderNestedMarkdownDocuments
    {
        get => (bool)GetValue(RenderNestedMarkdownDocumentsProperty);
        set => SetValue(RenderNestedMarkdownDocumentsProperty, value);
    }

    /// <summary>Highlights recognized languages in completed, visible code blocks.</summary>
    public bool IsSyntaxHighlightingEnabled
    {
        get => (bool)GetValue(IsSyntaxHighlightingEnabledProperty);
        set => SetValue(IsSyntaxHighlightingEnabledProperty, value);
    }

    public bool IsTextSelectionEnabled
    {
        get => (bool)GetValue(IsTextSelectionEnabledProperty);
        set => SetValue(IsTextSelectionEnabledProperty, value);
    }

    /// <summary>The host decides how to open a link. Displaying content never initiates navigation.</summary>
    public event EventHandler<MarkdownLinkInvokedEventArgs>? LinkInvoked;

    private static void OnSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((MarkdownRenderer)sender).QueueUpdate();

    private static void OnPresentationChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => ((MarkdownRenderer)sender).RefreshRealizedBlocks();

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _loaded = true;
        QueueUpdate();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _loaded = false;
        _parse?.Cancel();
        ResetContentWidth();
        if (_streamTimer is not null)
        {
            _streamTimer.Stop();
            _streamTimer.Tick -= OnStreamTimerTick;
            _streamTimer = null;
        }

        Blocks.ItemsSource = null;
        _preview.Clear();
    }

    private void QueueUpdate()
    {
        if (!_loaded)
            return;

        _parse?.Cancel();
        // Read the projected WinRT string only when a preview frame is due.
        if (IsStreaming && ReferenceEquals(Blocks.ItemsSource, _preview.Chunks))
        {
            if (_streamTimer is null)
            {
                _streamTimer = DispatcherQueue.CreateTimer();
                _streamTimer.Interval = TimeSpan.FromMilliseconds(50);
                _streamTimer.IsRepeating = false;
                _streamTimer.Tick += OnStreamTimerTick;
            }

            if (!_streamTimer.IsRunning)
                _streamTimer.Start();
            return;
        }

        _streamTimer?.Stop();
        if (!_queued)
            _queued = DispatcherQueue.TryEnqueue(() =>
            {
                _queued = false;
                ApplyLatest();
            });
    }

    private void OnStreamTimerTick(DispatcherQueueTimer sender, object args) => ApplyLatest();

    private void ApplyLatest()
    {
        if (!_loaded)
            return;

        var source = Text;
        if (source.Length == 0)
        {
            ClearPreview();
        }
        else if (IsStreaming)
        {
            UpdateStream(source);
        }
        else
        {
            // Recycled items can acquire another snapshot while an obsolete parse
            // finishes. Only the preview of this exact snapshot belongs on screen.
            if (!ReferenceEquals(Blocks.ItemsSource, _preview.Chunks) || source != _preview.Snapshot)
            {
                ClearPreview();
            }

            if (_parse is null)
            {
                _ = FormatAsync(source);
            }
        }
    }

    private void ClearPreview()
    {
        ResetContentWidth();
        Blocks.ItemsSource = null;
        _preview.Clear();
    }

    private async Task FormatAsync(string source)
    {
        using var pending = new CancellationTokenSource();
        _parse = pending;
        try
        {
            bool renderNestedMarkdown = RenderNestedMarkdownDocuments;
            var document = await Task.Run(() => MarkdownBlockParser.Parse(source, pending.Token, renderNestedMarkdown), pending.Token);
            if (!pending.IsCancellationRequested)
            {
                ResetContentWidth();
                SelectLayout(source.Length, document.Count, reset: true);
                Blocks.ItemsSource = document;
                _preview.Clear();
                InvalidateMeasure();
            }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
            // A newer markdown update owns the rendered document.
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (!pending.IsCancellationRequested)
                UpdateStream(source);
        }
        finally
        {
            _parse = null;
            // At most one background parse per control. A synchronous Markdig parse may
            // finish after cancellation; only the most recent snapshot can reach the UI.
            if (pending.IsCancellationRequested && _loaded)
                QueueUpdate();
        }
    }

    private void UpdateStream(string source)
    {
        bool newStream = !ReferenceEquals(Blocks.ItemsSource, _preview.Chunks);
        int revision = _preview.Revision;
        int firstChanged = _preview.Update(source);
        SelectLayout(source.Length, _preview.Chunks.Count, newStream || revision != _preview.Revision);
        if (newStream || revision != _preview.Revision)
            ResetContentWidth();
        if (newStream)
        {
            Blocks.ItemsSource = _preview.Chunks;
        }
        else
        {
            // A formerly terminal chunk may now supply a boundary newline. Update
            // its realized view even when its raw value stayed exactly the same.
            RefreshRealizedBlocks(firstChanged);
        }

        if (_preview.Chunks.Count > 1)
            QueueContentWidth();
    }

    private void SelectLayout(int length, int count, bool reset)
    {
        // The conversation already virtualizes messages. For bounded replies,
        // measure the blocks exactly so two nested viewport estimators cannot
        // keep invalidating each other when the stream changes height.
        if (MarkdownLayoutPolicy.MeasureAll(length, count))
        {
            if (Blocks.Layout is not MarkdownColumnLayout) Blocks.Layout = new MarkdownColumnLayout();
        }
        else if (reset || Blocks.Layout is not VirtualMarkdownColumnLayout)
            Blocks.Layout = new VirtualMarkdownColumnLayout();
    }

    private void OnElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
        => Present((Border)args.Element, args.Index);

    private void RefreshRealizedBlocks(int firstChanged = 0, bool tablesOnly = false)
    {
        if (!_loaded || Blocks.ItemsSourceView is null || firstChanged >= Blocks.ItemsSourceView.Count)
        {
            return;
        }

        int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(Blocks);
        for (int i = 0; i < count; i++)
        {
            if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(Blocks, i) is Border host)
            {
                int index = Blocks.GetElementIndex(host);
                if (index < firstChanged || index >= Blocks.ItemsSourceView.Count)
                    continue;

                if (!tablesOnly)
                {
                    Present(host, index);
                }
                else if (Blocks.ItemsSourceView.GetAt(index) is MarkdownTableRowBlock table)
                {
                    MarkdownBlockPresenter.UpdateTableWidth(host.Child as FrameworkElement, table, _intrinsicWidth);
                }
            }
        }
    }

    private void Present(Border host, int index)
    {
        var items = Blocks.ItemsSourceView;
        var item = items.GetAt(index);
        if (item is string chunk)
        {
            string text = MarkdownStreamPreview.DisplayText(chunk, index + 1 < items.Count);
            if (host.Child is not TextBlock preview)
            {
                preview = new TextBlock { TextWrapping = TextWrapping.Wrap };
                host.Child = preview;
            }

            if (preview.Text != text)
            {
                preview.Text = text;
            }
            preview.IsTextSelectionEnabled = IsTextSelectionEnabled;
        }
        else
        {
            var previous = index > 0 ? items.GetAt(index - 1) as MarkdownDisplayBlock : null;
            host.Child = MarkdownBlockPresenter.Create((MarkdownDisplayBlock)item, previous, IsTextSelectionEnabled, IsSyntaxHighlightingEnabled,
                uri => LinkInvoked?.Invoke(this, new MarkdownLinkInvokedEventArgs(uri)), _intrinsicWidth);
        }
    }
}
