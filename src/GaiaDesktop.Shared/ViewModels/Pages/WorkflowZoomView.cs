using System.Numerics;

namespace GaiaDesktop.Shared.ViewModels.Pages;

/// <summary>Canvas scale and the world point currently at the viewport center.</summary>
public readonly record struct WorkflowZoomView(double Scale, WorkflowPoint Center)
{
    public WorkflowZoomView ZoomAt(double target, WorkflowPoint offset)
    {
        // Keep the world point under the pointer fixed, including between uncommitted wheel ticks.
        var difference = 1 / Scale - 1 / target;
        return new WorkflowZoomView(target, new WorkflowPoint(
            Center.X + offset.X * difference,
            Center.Y + offset.Y * difference));
    }

    public Matrix4x4 PreviewFrom(WorkflowZoomView rendered, WorkflowPoint viewportCenter, double nativeZoom)
    {
        var ratio = Scale / rendered.Scale;
        var matrix = Matrix4x4.CreateScale((float)ratio, (float)ratio, 1);
        matrix.M41 = (float)(viewportCenter.X * (1 - ratio) + (rendered.Center.X - Center.X) * Scale / nativeZoom);
        matrix.M42 = (float)(viewportCenter.Y * (1 - ratio) + (rendered.Center.Y - Center.Y) * Scale / nativeZoom);

        return matrix;
    }
}
