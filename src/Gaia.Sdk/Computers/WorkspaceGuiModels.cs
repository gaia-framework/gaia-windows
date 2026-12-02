namespace Gaia.Sdk.Computers;

public record DesktopView(string ViewId, long Generation, string ParentRunId);
public sealed record DesktopWorkspace(string Id, string Status, bool? Durable, bool? Gui, long? Generation, string? ParentRunId);
public sealed record DesktopController(string Kind, bool? CurrentView);
public sealed record PendingDesktopInput(string CommandId, string Action);
public sealed record DesktopControl(long Revision, long Epoch, DesktopController Controller, PendingDesktopInput? PendingInput);
public sealed record DesktopState(string WorkspaceId, string ParentRunId, long Generation, DesktopControl? Control);
public sealed record DesktopCommand(string CommandId, string Action, bool Success, long? ControlRevision);
public sealed record DesktopPoint(int X, int Y);
public sealed record DesktopInput(string Action, object Payload)
{
    public static DesktopInput Click(int x, int y, int button = 1) => new("gui_click", new { x, y, button });
    public static DesktopInput DoubleClick(int x, int y) => new("gui_double_click", new { x, y });
    public static DesktopInput Move(int x, int y) => new("gui_move", new { x, y });
    public static DesktopInput Scroll(int x, int y, int horizontal, int vertical)
        => new("gui_scroll", new { x, y, scroll_x = horizontal, scroll_y = vertical });
    public static DesktopInput Type(string text) => new("gui_type", new { text });
    public static DesktopInput Keypress(params string[] keys) => new("gui_keypress", new { keys });

    public static DesktopInput Drag(IReadOnlyList<DesktopPoint> path, bool interactive = false, IReadOnlyList<DesktopPoint>? buttonEdges = null)
        => new("gui_drag", new { path, interactive = interactive ? true : (bool?)null, buttonEdges });
}

public sealed record DesktopScreenshot(string Image, string MimeType);
public sealed record DesktopUsage(long ObservedAt, long CpuMillis, long CpuLimitMillis, long MemoryBytes, long MemoryLimitBytes);
public sealed record DesktopPerformance(bool Supports60, bool? InteractiveDrag, bool? OrderedPointer, bool? HoverGesture, DesktopUsage? Usage);

public abstract record DesktopResultRequest(string ViewId, long Generation, string ParentRunId)
    : DesktopView(ViewId, Generation, ParentRunId)
{
    public abstract string Source { get; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CancelIfUndelivered { get; init; }
}

public sealed record OriginalDesktopInput(string ViewId, long Generation, string ParentRunId, long Epoch, Guid OperationId,
    DesktopInput Input, long? AdmissionRevision = null) : DesktopResultRequest(ViewId, Generation, ParentRunId)
{
    public override string Source => "operation";
}

public sealed record PendingDesktopResult(string ViewId, long Generation, string ParentRunId, long ExpectedRevision)
    : DesktopResultRequest(ViewId, Generation, ParentRunId)
{
    public override string Source => "pending";
}
