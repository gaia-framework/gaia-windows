using System.Numerics;
using GaiaDesktop.Shared.ViewModels.Pages;
using Xunit;

namespace GaiaDesktop.Tests.Workflows;

public sealed class WorkflowZoomTests
{
    [Theory]
    [InlineData(1.0, 1.25, 0, 0)]
    [InlineData(0.65, 1.35, -312, 208)]
    [InlineData(1.5, 0.9, 270, -185)]
    public void PreviewAndNativeZoomKeepPointerAtSameWorldPoint(
        double start, double target, double x, double y)
    {
        var baseline = new WorkflowZoomView(start, new WorkflowPoint(2300, 23600));
        var cursor = new WorkflowPoint(x, y);
        var next = baseline.ZoomAt(target, cursor);
        var viewport = new WorkflowPoint(16000, 31000);
        var transform = next.PreviewFrom(baseline, viewport, start);
        var pointer = new Vector2((float)(viewport.X + x / start), (float)(viewport.Y + y / start));

        Assert.InRange(Vector2.Distance(pointer, Vector2.Transform(pointer, transform)), 0, 0.01);
        Assert.Equal(baseline.Center.X + x / start, next.Center.X + x / target, 8);
        Assert.Equal(baseline.Center.Y + y / start, next.Center.Y + y / target, 8);
    }

    [Fact]
    public void EightWheelTicksKeepTheBottomBranchUnderTheCursorAcrossMinimumNativeZoom()
    {
        var fit = new WorkflowZoomView(0.027, new WorkflowPoint(1300, 13000));
        var cursor = new WorkflowPoint(12, 290);
        var view = fit;

        for (var index = 0; index < 8; index++)
            view = view.ZoomAt(view.Scale * 1.25, cursor);

        Assert.Equal(0.16093254, view.Scale, 7);
        Assert.Equal(fit.Center.Y + cursor.Y / fit.Scale, view.Center.Y + cursor.Y / view.Scale, 7);

        const double native = 0.1;
        var middle = new WorkflowPoint(11000, 9700);
        var pointer = new Vector2((float)(middle.X + cursor.X / native), (float)(middle.Y + cursor.Y / native));
        var projected = Vector2.Transform(pointer, view.PreviewFrom(fit, middle, native));

        Assert.InRange(Vector2.Distance(pointer, projected), 0, 0.01);
    }

    [Fact]
    public void OpposingWheelTurnsRestoreTheOriginalView()
    {
        var baseline = new WorkflowZoomView(1, new WorkflowPoint(2100, 19000));
        var cursor = new WorkflowPoint(-245, 125);
        var view = baseline;

        for (var index = 0; index < 100; index++)
            view = view.ZoomAt(1.25, cursor).ZoomAt(1, cursor);

        Assert.Equal(baseline.Center.X, view.Center.X, 8);
        Assert.Equal(baseline.Center.Y, view.Center.Y, 8);
        Assert.Equal(Matrix4x4.Identity, view.PreviewFrom(baseline, new WorkflowPoint(10000, 20000), 1));
    }
}
