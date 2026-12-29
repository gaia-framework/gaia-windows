using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Models.Image;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class PaintedAreaDialog : ContentDialog, IDisposable
{
    private sealed record Stroke(double Diameter, bool Erase, List<MaskPoint> Points);
    private readonly List<Stroke> _strokes = [];
    private readonly IMediaImageService _media;
    private readonly string _sourceId;
    private readonly string _model;
    private readonly long _maxPixels;
    private readonly PaintedSelection? _initial;
    private readonly CancellationTokenSource _lifetime = new();
    private int _width, _height, _previewWidth, _previewHeight;
    private byte[] _preview = [], _originalPreview = [], _color = [];
    private WriteableBitmap? _overlay;
    private Stroke? _stroke;
    private uint? _pointerId;
    private Point? _panStart;
    private double _panX, _panY;
    private MaskPoint _cursor;
    private bool _dirty, _closed, _saving;
    public PaintedSelection? Selection { get; private set; }

    public PaintedAreaDialog(IMediaImageService media, string sourceId, string model, bool isGpt, long maxPixels, PaintedSelection? initial)
    {
        InitializeComponent();
        _media = media;
        _sourceId = sourceId;
        _model = model;
        _maxPixels = maxPixels;
        _initial = initial;
        Title = initial == null ? "Select area" : "Edit selection";
        Instructions.Text = isGpt ? "Brush over the area to edit. GPT Image may change unpainted areas."
            : "Brush over each area to change, including any reflections.";
        Closed += (_, _) =>
        {
            _closed = true;
            _lifetime.Cancel();
        };
    }

    public void Dispose() => _lifetime.Dispose();

    private async void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs e)
    {
        var token = _lifetime.Token;
        try
        {
            var file = await _media.ReadAsync(_sourceId, token);
            var (photo, width, height) = await SelectionBitmap.ReadSourceAsync(file.Bytes, _maxPixels);
            if (_initial != null && (_initial.Width != width || _initial.Height != height))
                throw new InvalidOperationException("The saved selection does not match this image.");
            token.ThrowIfCancellationRequested();
            _width = width;
            _height = height;
            var factor = Math.Min(1, 720d / Math.Max(width, height));
            _previewWidth = Math.Max(1, (int)Math.Round(width * factor));
            _previewHeight = Math.Max(1, (int)Math.Round(height * factor));
            _originalPreview = _initial == null ? new byte[_previewWidth * _previewHeight]
                : await SelectionBitmap.ReadGrayAsync(_initial.Png, _previewWidth, _previewHeight);
            token.ThrowIfCancellationRequested();
            _preview = _originalPreview.ToArray();
            _color = new byte[_preview.Length * 4];
            Photo.Source = photo;
            Overlay.Source = _overlay = new WriteableBitmap(_previewWidth, _previewHeight);
            SelectionBitmap.Tint(_overlay, _preview, _color);
            _cursor = new(width / 2d, height / 2d);
            FitSurface();
            IsPrimaryButtonEnabled = _initial != null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The dialog closed before the image finished loading.
        }
        catch (Exception error)
        {
            if (!_closed) ShowError(error.Message);
        }
        finally
        {
            ImageProgress.IsActive = false;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void StageResized(object sender, SizeChangedEventArgs args) => FitSurface();

    private void FitSurface()
    {
        if (_width == 0 || Viewport.ActualWidth <= 0 || Viewport.ActualHeight <= 0) return;
        var fit = Math.Min(Viewport.ActualWidth / _width, Viewport.ActualHeight / _height);
        Surface.Width = _width * fit;
        Surface.Height = _height * fit;
    }

    private void StartStroke(object sender, PointerRoutedEventArgs e)
    {
        if (_overlay == null || _saving || _pointerId != null) return;
        var pointer = e.GetCurrentPoint(Surface);
        var isPan = (Pan.IsChecked ?? false) || pointer.Properties.IsRightButtonPressed;
        if (!isPan && !pointer.Properties.IsLeftButtonPressed && !pointer.IsInContact) return;
        if (!Surface.CapturePointer(e.Pointer)) return;
        KeyboardCursor.Visibility = Visibility.Collapsed;
        _pointerId = e.Pointer.PointerId;
        if (isPan)
        {
            _panStart = e.GetCurrentPoint(Viewport).Position;
            _panX = Viewport.HorizontalOffset;
            _panY = Viewport.VerticalOffset;
        }
        else BeginBrush(SourcePoint(pointer.Position));
        e.Handled = true;
    }

    private MaskPoint SourcePoint(Point point) => new(Math.Clamp(point.X / Surface.ActualWidth * _width, 0, _width),
        Math.Clamp(point.Y / Surface.ActualHeight * _height, 0, _height));

    private void BeginBrush(MaskPoint point)
    {
        _stroke = new Stroke(Diameter.Value / (Surface.ActualWidth * Viewport.ZoomFactor) * _width,
            Erase.IsChecked ?? false, [point]);
        _strokes.Add(_stroke);
        _cursor = point;
        Draw(_preview, _previewWidth, _previewHeight, _stroke, point, point);
        RefreshOverlay();
        Undo.IsEnabled = true;
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void MoveStroke(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _pointerId) return;
        if (_panStart is { } start)
        {
            var current = e.GetCurrentPoint(Viewport).Position;
            Viewport.ChangeView(_panX + start.X - current.X, _panY + start.Y - current.Y, null, true);
        }
        else if (_stroke != null)
        {
            foreach (var sample in e.GetIntermediatePoints(Surface).Reverse())
            {
                var point = SourcePoint(sample.Position);
                if (point == _cursor) continue;
                Draw(_preview, _previewWidth, _previewHeight, _stroke, _cursor, point);
                _stroke.Points.Add(point);
                _cursor = point;
            }
            RefreshOverlay();
        }
        e.Handled = true;
    }

    private void EndStroke(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _pointerId) return;
        MoveStroke(sender, e);
        _stroke = null;
        _panStart = null;
        _pointerId = null;
        Surface.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void LostStroke(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _pointerId) return;
        _pointerId = null;
        _stroke = null;
        _panStart = null;
    }

    private void Draw(byte[] target, int width, int height, Stroke stroke, MaskPoint start, MaskPoint end)
    {
        var sx = (double)width / _width;
        var sy = (double)height / _height;
        MaskBrush.Draw(target, width, height, new(start.X * sx, start.Y * sy), new(end.X * sx, end.Y * sy),
            stroke.Diameter * sx, stroke.Erase);
    }

    private void Replay(byte[] target, int width, int height)
    {
        foreach (var stroke in _strokes)
        {
            var last = stroke.Points[0];
            foreach (var point in stroke.Points)
            {
                Draw(target, width, height, stroke, last, point);
                last = point;
            }
        }
    }

    private void RefreshOverlay()
    {
        if (_dirty) return;
        _dirty = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _dirty = false;
            if (_closed || _overlay == null) return;
            SelectionBitmap.Tint(_overlay, _preview, _color);
            IsPrimaryButtonEnabled = _strokes.Count != 0 || _initial != null;
        });
    }

    private void UndoStroke(object sender, RoutedEventArgs e)
    {
        if (_stroke != null || _strokes.Count == 0 || _saving) return;
        _strokes.RemoveAt(_strokes.Count - 1);
        _originalPreview.CopyTo(_preview, 0);
        Replay(_preview, _previewWidth, _previewHeight);
        Undo.IsEnabled = _strokes.Count > 0;
        RefreshOverlay();
    }

    private void SurfaceKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_overlay == null || _saving || _pointerId != null) return;
        var step = _width / Math.Max(1, Surface.ActualWidth * Viewport.ZoomFactor) * 4;
        var next = e.Key switch
        {
            VirtualKey.Left => _cursor with { X = Math.Max(0, _cursor.X - step) },
            VirtualKey.Right => _cursor with { X = Math.Min(_width, _cursor.X + step) },
            VirtualKey.Up => _cursor with { Y = Math.Max(0, _cursor.Y - step) },
            VirtualKey.Down => _cursor with { Y = Math.Min(_height, _cursor.Y + step) },
            _ => _cursor
        };
        if (e.Key == VirtualKey.Space && !(Pan.IsChecked ?? false))
        {
            BeginBrush(_cursor);
            _stroke = null;
        }
        else if (next == _cursor) return;
        _cursor = next;
        Canvas.SetLeft(KeyboardCursor, _cursor.X / _width * Surface.ActualWidth - 6);
        Canvas.SetTop(KeyboardCursor, _cursor.Y / _height * Surface.ActualHeight - 6);
        KeyboardCursor.Visibility = Visibility.Visible;
        e.Handled = true;
    }

    private void ZoomOut(object sender, RoutedEventArgs e) => Viewport.ChangeView(null, null, Math.Max(1, Viewport.ZoomFactor / 1.5f));
    private void ZoomIn(object sender, RoutedEventArgs e) => Viewport.ChangeView(null, null, Math.Min(8, Viewport.ZoomFactor * 1.5f));
    private void FitImage(object sender, RoutedEventArgs e) => Viewport.ChangeView(0, 0, 1);

    private async void ApplySelection(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_saving || _overlay == null) { args.Cancel = true; return; }
        var deferral = args.GetDeferral();
        _saving = true;
        Layout.IsHitTestVisible = false;
        try
        {
            var gray = _initial == null ? new byte[_width * _height] : await SelectionBitmap.ReadGrayAsync(_initial.Png, _width, _height);
            await Task.Run(() => Replay(gray, _width, _height));
            if (!gray.Any(value => value != 0)) throw new InvalidOperationException("Paint an area before using the selection.");
            var png = await SelectionBitmap.EncodeAsync(gray, _width, _height);
            if (!_closed) Selection = new(_sourceId, _model, _width, _height, png);
        }
        catch (Exception error)
        {
            args.Cancel = true;
            ShowError(error.Message);
        }
        finally
        {
            _saving = false;
            Layout.IsHitTestVisible = true;
            deferral.Complete();
        }
    }
}
