using System.Diagnostics;
using Microsoft.UI.Xaml;
using Windows.Foundation;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class MarkdownRenderer
{
    private MarkdownWidthFont? _widthFont;
    private MarkdownIntrinsicWidth? _intrinsicWidth;
    private CancellationTokenSource? _widthRequest;
    private StreamFit _streamFit;
    private double _availableWidth = double.PositiveInfinity;
    private double _measuredLimit;
    private double? _initialWidth;
    private bool _widthQueued;

    internal bool HasMeasuredDocumentWidth => _intrinsicWidth is not null;

    protected override Size MeasureOverride(Size availableSize)
    {
        _availableWidth = availableSize.Width;
        bool fitDocument = Blocks?.ItemsSourceView?.Count > 1 ||
                           Blocks?.ItemsSource is IReadOnlyList<MarkdownDisplayBlock> { Count: 1 } rows && rows[0].Kind == MarkdownBlockKind.TableRow;
        if (_loaded && fitDocument && _availableWidth > 0)
        {
            CheckContentWidth();
        }

        double? preferred = _intrinsicWidth?.Width ?? _initialWidth;
        if (ReferenceEquals(Blocks?.ItemsSource, _preview.Chunks) && _streamFit.MeasuredLength > 0)
            preferred = _streamFit.Width;
        if (preferred is not { } width)
        {
            var initial = base.MeasureOverride(availableSize);
            // Show the first native layout immediately and keep it stable while the
            // worker finds the widest offscreen content. Scrolling cannot revise it.
            if (fitDocument && initial.Width > 0 && Blocks?.ItemsSource is IReadOnlyList<MarkdownDisplayBlock>)
                _initialWidth = initial.Width;
            return initial;
        }

        double fitted = Math.Min(availableSize.Width, width);
        var measured = base.MeasureOverride(new Size(fitted, availableSize.Height));
        return new Size(fitted, measured.Height);
    }

    private void CheckContentWidth()
    {
        var font = MarkdownWidthFont.Capture(this);
        if (_widthFont != font)
        {
            ResetContentWidth();
            _widthFont = font;
            QueueContentWidth();
        }
        else if (_measuredLimit == 0 || (_availableWidth > _measuredLimit &&
                 (_intrinsicWidth?.Width >= _measuredLimit || _streamFit.Width >= _measuredLimit)))
        {
            // A narrower measurement can prove a document fits, or only that it hit the limit.
            QueueContentWidth();
        }
    }

    private void ResetContentWidth()
    {
        _widthRequest?.Cancel();
        _widthRequest = null;
        _intrinsicWidth = null;
        _initialWidth = null;
        _streamFit = default;
        _measuredLimit = 0;
    }

    private void QueueContentWidth()
    {
        if (_widthQueued || _widthRequest is not null || !_loaded)
            return;

        _widthQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _widthQueued = false;
            if (_loaded && _widthRequest is null && _widthFont is { } font && _availableWidth > 0)
                _ = UpdateContentWidthAsync(font, _availableWidth);
        });
    }

    private async Task UpdateContentWidthAsync(MarkdownWidthFont font, double limit)
    {
        using var request = new CancellationTokenSource();
        _widthRequest = request;
        bool measuredPreview = false;
        try
        {
            if (Blocks.ItemsSource is IReadOnlyList<MarkdownDisplayBlock> document)
            {
                if (_intrinsicWidth is not null && (_measuredLimit >= limit || _intrinsicWidth.Width < _measuredLimit))
                    return;

                var width = await Task.Run(() => MeasureDocument(document, font, limit, request.Token), request.Token);
                if (request.IsCancellationRequested || !ReferenceEquals(Blocks.ItemsSource, document))
                    return;

                _intrinsicWidth = width;
                _measuredLimit = limit;
                RefreshRealizedBlocks(tablesOnly: true);
            }
            else if (ReferenceEquals(Blocks.ItemsSource, _preview.Chunks) && _preview.Chunks.Count > 1)
            {
                measuredPreview = await UpdatePreviewWidthAsync(font, limit, request.Token);
                if (!measuredPreview)
                    return;
            }
            else
            {
                return;
            }

            InvalidateMeasure();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The next layout pass owns the width measurement.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
        }
        finally
        {
            FinishWidthRequest(request, measuredPreview);
        }
    }

    private void FinishWidthRequest(CancellationTokenSource request, bool measuredPreview)
    {
        if (!ReferenceEquals(_widthRequest, request)) return;

        _widthRequest = null;
        // Finish newer snapshots that arrived while measuring an earlier suffix.
        if (measuredPreview && _streamFit.MeasuredLength < _preview.Snapshot.Length &&
            _streamFit.CompletedWidth < _availableWidth)
            QueueContentWidth();
    }

    private async Task<bool> UpdatePreviewWidthAsync(MarkdownWidthFont font, double limit, CancellationToken token)
    {
        var previous = _streamFit;
        if (previous.Revision != _preview.Revision || (limit > _measuredLimit && previous.Width >= _measuredLimit))
            previous = default;
        if (previous.MeasuredLength == _preview.Snapshot.Length ||
            (previous.CompletedChunks > 0 && previous.CompletedWidth >= limit))
            return false;

        // Completed chunks never change during an append. The open tail may grow or split.
        var suffix = new string[_preview.Chunks.Count - previous.CompletedChunks];
        for (int index = 0; index < suffix.Length; index++)
            suffix[index] = _preview.Chunks[previous.CompletedChunks + index];
        int revision = _preview.Revision;
        int length = _preview.Snapshot.Length;
        var fit = await Task.Run(() => MeasureStream(suffix, previous, revision, length, font, limit, token), token);
        if (token.IsCancellationRequested || !ReferenceEquals(Blocks.ItemsSource, _preview.Chunks) ||
            revision != _preview.Revision)
            return false;

        _streamFit = fit;
        _measuredLimit = limit;
        return true;
    }

    private static MarkdownIntrinsicWidth? MeasureDocument(IReadOnlyList<MarkdownDisplayBlock> blocks,
        MarkdownWidthFont font, double limit, CancellationToken token)
    {
        // A single non-table row already has an accurate intrinsic width from native layout.
        if (blocks.Count == 0 || (blocks.Count == 1 && blocks[0].Kind != MarkdownBlockKind.TableRow))
            return null;

        try
        {
            return MarkdownWidthCalculator.Measure(blocks, font, limit, token);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            // Native layout still renders the formatted document if font measurement is unavailable.
            Debug.WriteLine(exception);
            return null;
        }
    }

    private static StreamFit MeasureStream(string[] suffix, StreamFit previous, int revision, int length,
        MarkdownWidthFont font, double limit, CancellationToken token)
    {
        int completed = previous.CompletedChunks;
        double completedWidth = previous.CompletedWidth;
        using var metrics = new MarkdownTextWidth(font);
        for (int index = 0; index < suffix.Length - 1 && completedWidth < limit; index++)
        {
            token.ThrowIfCancellationRequested();
            completedWidth = Math.Max(completedWidth, MarkdownWidthCalculator.MeasurePlainText(suffix[index].AsMemory(), font, limit, token, metrics));
            completed++;
        }

        double width = completedWidth >= limit ? completedWidth : Math.Max(completedWidth,
            MarkdownWidthCalculator.MeasurePlainText(suffix[^1].AsMemory(), font, limit, token, metrics));
        return new StreamFit(revision, length, completed, completedWidth, width);
    }

    private readonly record struct StreamFit(int Revision, int MeasuredLength, int CompletedChunks, double CompletedWidth, double Width);
}
