using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Gaia.Sdk.Code;

public sealed record CodeDebugFrame(string Name, string Path, int Line, int? Id = null);

public sealed record CodeDebugThread(int Id, string Name);

public sealed record CodeDebugPoint(string Path, int Line, string? Condition = null);

public sealed record CodeDebugVariable(string Name, string Value, int? Reference = null);

/// <summary>Latest debugger state from a managed shell. Terminal output remains separate.</summary>
public sealed record CodeDebugSnapshot(
    string State,
    string Runtime,
    string Path,
    string Output,
    int[] Breakpoints,
    CodeDebugFrame[] Frames,
    CodeDebugVariable[] Variables,
    int? Line = null,
    string? Reason = null)
{
    public bool? BrowserInput { get; init; }

    public int? ViewportWidth { get; init; }

    public int? ViewportHeight { get; init; }

    public CodeDebugPoint[]? Points { get; init; }

    public CodeDebugThread[]? Threads { get; init; }

    public int? ThreadId { get; init; }

    public int? FrameId { get; init; }

    public string? Exception { get; init; }

    public bool? BreakOnExceptions { get; init; }

    public string? Page { get; init; }

    public string? Screenshot { get; init; }

    public CodeDebugVariable[]? Watches { get; init; }

    public CodeDebugVariable[]? Expanded { get; init; }

    [JsonIgnore]
    public bool Active => State is "starting" or "running" or "paused";

    internal bool Valid =>
        State is "starting" or "running" or "paused" or "ended" or "error" &&
        !string.IsNullOrWhiteSpace(Runtime) &&
        Screenshot is not { Length: > 2_000_000 } &&
        (ViewportWidth == null && ViewportHeight == null ||
            CodeDebugRequest.ValidViewport(ViewportWidth, ViewportHeight)) &&
        Points?.Any(p => p is not { Line: > 0, Path: not null }) != true &&
        Threads?.Any(t => t is not { Name: not null }) != true &&
        Expanded?.Any(v => v is not { Value: not null, Name: not null }) != true &&
        Watches?.Any(v => v is not { Value: not null, Name: not null }) != true &&
        !string.IsNullOrWhiteSpace(Path) && Output != null &&
        Breakpoints != null && Breakpoints.All(line => line > 0) &&
        Frames != null && Frames.All(frame => frame is { Name: not null, Path: not null }) &&
        Variables != null && Variables.All(item => item is { Name: not null, Value: not null });
}

/// <summary>One explicit, sequence-bound operation. Never serialize a terminal command as a debugger action.</summary>
public sealed partial record CodeDebugRequest(string Action, string? Runtime = null, string? Path = null, int[]? Lines = null)
{
    private const string DebugOperation = "debug";

    public string? Mode { get; init; }

    public string? BreakpointPath { get; init; }

    public string[]? Conditions { get; init; }

    public int? FrameId { get; init; }

    public int? ThreadId { get; init; }

    public int? Reference { get; init; }

    public string? Expression { get; init; }

    public bool? Enabled { get; init; }

    public int? X { get; init; }

    public int? Y { get; init; }

    [GeneratedRegex(@"\A[A-Za-z_$][A-Za-z0-9_$]*(?:\.[A-Za-z_$][A-Za-z0-9_$]*){0,5}\z", RegexOptions.NonBacktracking)]
    private static partial Regex WatchPath();

    [GeneratedRegex(@"\A[A-Za-z_$][A-Za-z0-9_$]* *(?:==|!=|<=?|>=?) *(?:-?[0-9]+(?:\.[0-9]+)?|true|false|True|False|""[A-Za-z0-9_ .-]*"")\z", RegexOptions.NonBacktracking)]
    private static partial Regex Condition();

    public static bool ValidWatch(string? expression) =>
        expression is { Length: > 0 and <= 120 } && WatchPath().IsMatch(expression);

    public static bool ValidCondition(string? condition) =>
        condition is "" || condition is { Length: <= 120 } && Condition().IsMatch(condition);

    public static bool ValidScript(string runtime, string path) =>
        CodeDebugAdapter.Legacy.Any(adapter => adapter.Id == runtime && adapter.Supports(path));

    public static bool ValidPath(string path) =>
        !string.IsNullOrWhiteSpace(path) && path.Length <= 511 && CodeConnection.Relative(path) &&
        !path.Any(char.IsControl) && !path.Split('/').Any(Reserved);

    private static bool Reserved(string part)
    {
        var name = part.ToLowerInvariant();
        return name is ".git" or ".ssh" or ".env" or ".netrc" or ".npmrc" or "id_rsa" ||
            name.StartsWith(".env.", StringComparison.Ordinal) ||
            System.IO.Path.GetExtension(name) is ".key" or ".pem" or ".p12" or ".pfx";
    }

    public static bool ValidLines(int[]? lines) =>
        lines is { Length: <= 64 } && lines.All(line => line is > 0 and <= 1_000_000) &&
        lines.Distinct().Count() == lines.Length;

    internal object ForShell(CodeShell shell)
    {
        if (!shell.Dap || string.IsNullOrWhiteSpace(shell.Id) || shell.Sequence < 0)
            throw new ArgumentException("Open a debugger-enabled shell first.", nameof(shell));

        var adapter = shell.AvailableAdapters.FirstOrDefault(a => a.Id == (Runtime ?? shell.Debug?.Runtime));
        if (Action == "browserInput")
            return ForBrowser(shell, adapter);

        if (Operation != null || Key != null || Text != null || DeltaX != null || DeltaY != null)
            throw new ArgumentException("Unexpected browser input.");

        if (Width != null || Height != null)
            return LaunchBrowser(shell, adapter);

        if (Action == "start" && Runtime != null && adapter != null && Path != null && adapter.Supports(Path) && ValidLines(Lines))
            return Launch(shell, adapter);

        if (Runtime != null || Mode != null || BreakpointPath != null)
            throw new ArgumentException("Invalid debugger launch profile.");

        if (Action == "breakpoints" && ValidLines(Lines))
            return UpdateBreakpoints(shell, adapter);

        if (Path != null || Lines != null || Conditions != null)
            throw new ArgumentException("Unexpected debugger breakpoint data.");

        return Control(shell, adapter);
    }

    private object LaunchBrowser(CodeShell shell, CodeDebugAdapter? adapter)
    {
        if (Action != "start" || Runtime != "browser" || adapter?.Offers("browserViewport") != true ||
            Path == null || !adapter.Supports(Path) || !ValidLines(Lines) || !ValidViewport(Width, Height) ||
            Mode != "run" || !adapter.Modes.Contains(Mode) || Conditions != null || BreakpointPath != null ||
            X != null || Y != null || ThreadId != null || FrameId != null || Reference != null ||
            Enabled != null || Expression != null)
            throw new ArgumentException("Invalid browser launch viewport.");

        return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Runtime, Path, Lines, Mode, Width, Height };
    }

    private object Launch(CodeShell shell, CodeDebugAdapter adapter)
    {
        if (BreakpointPath != null && (shell.Adapters == null || Mode == null || !adapter.Modes.Contains(Mode) ||
            !ValidPath(BreakpointPath) || Lines!.Length == 0))
            throw new ArgumentException("Invalid initial breakpoint file.");

        if (Conditions != null)
        {
            if (Mode == null || !adapter.Modes.Contains(Mode) || !adapter.Offers("conditional") ||
                Conditions.Length != Lines!.Length || !Conditions.All(ValidCondition))
                throw new ArgumentException("Invalid debugger conditions.");

            if (BreakpointPath != null)
                return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Runtime, Path, Lines, Mode, Conditions, BreakpointPath };

            return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Runtime, Path, Lines, Mode, Conditions };
        }

        if (BreakpointPath != null)
            return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Runtime, Path, Lines, Mode, BreakpointPath };

        if (Mode == null)
            return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Runtime, Path, Lines };

        if (adapter.Modes.Contains(Mode))
            return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Runtime, Path, Lines, Mode };

        throw new ArgumentException("Invalid debugger launch profile.");
    }

    private object UpdateBreakpoints(CodeShell shell, CodeDebugAdapter? adapter)
    {
        if (Conditions == null && Path == null)
            return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Lines };

        if (Path != null && ValidPath(Path) && adapter != null)
        {
            if (Conditions == null)
                return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Path, Lines };

            if (adapter.Offers("conditional") && Conditions.Length == Lines!.Length &&
                Conditions.All(ValidCondition))
                return new { op = DebugOperation, shell.Id, shell.Sequence, Action, Path, Lines, Conditions };
        }

        throw new ArgumentException("Unexpected debugger breakpoint data.");
    }

    private object Control(CodeShell shell, CodeDebugAdapter? adapter)
    {
        return Action switch
        {
            "next" or "stepIn" or "stepOut" or "continue" or "pause" or "stop" or "restart"
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action },
            "thread" when adapter?.Offers("threads") == true && ThreadId > 0
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action, ThreadId },
            "frame" when FrameId >= 0
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action, FrameId },
            "expand" when adapter?.Offers("variables") == true && Reference > 0
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action, Reference },
            "watch" when adapter?.Offers("watches") == true && ValidWatch(Expression)
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action, Expression },
            "exceptions" when adapter?.Offers("exceptions") == true && Enabled != null
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action, Enabled },
            "capture" when adapter?.Offers("browser") == true
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action },
            "click" when adapter?.Offers("browser") == true && InsideViewport(shell.Debug)
                => new { op = DebugOperation, shell.Id, shell.Sequence, Action, X, Y },
            _ => throw new ArgumentException("Invalid or unsupported debugger action.")
        };
    }
}
