namespace Gaia.Sdk.Code;

public sealed partial record CodeDebugRequest
{
    public string? Operation { get; init; }

    public string? Key { get; init; }

    public string? Text { get; init; }

    public int? DeltaX { get; init; }

    public int? DeltaY { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    public static bool ValidViewport(int? width, int? height) =>
        width is >= 160 and <= 4096 && height is >= 160 and <= 4096 && width * height <= 8_388_608;

    private bool InsideViewport(CodeDebugSnapshot? snapshot) =>
        X >= 0 && X < (snapshot?.ViewportWidth ?? 1280) &&
        Y >= 0 && Y < (snapshot?.ViewportHeight ?? 720);

    public static bool ValidBrowserKey(string? key) => key is "Enter" or "Tab" or "Shift+Tab" or "Escape" or
        "Backspace" or "Delete" or "ArrowUp" or "ArrowDown" or "ArrowLeft" or "ArrowRight" or "Home" or "End" or
        "PageUp" or "PageDown" or "Space";

    public static bool ValidBrowserText(string? value) =>
        value is { Length: > 0 and <= 1024 } && !value.Any(char.IsControl);

    private bool ValidScroll(CodeDebugSnapshot? snapshot) =>
        Text == null && Key == null && InsideViewport(snapshot) &&
        DeltaX is >= -1200 and <= 1200 && DeltaY is >= -1200 and <= 1200 &&
        (DeltaX != 0 || DeltaY != 0);

    private object ForBrowser(CodeShell shell, CodeDebugAdapter? adapter)
    {
        if (shell.Debug is not { State: "running", Runtime: "browser", BrowserInput: not false } ||
            adapter?.Offers("browserInput") != true || !adapter.Offers("browser") ||
            Runtime != null || Path != null || Lines != null || Conditions != null || BreakpointPath != null ||
            Mode != null || ThreadId != null || FrameId != null || Reference != null ||
            Enabled != null || Expression != null)
            throw new ArgumentException("This shell cannot accept browser input.");

        const string op = "debug";
        var pointer = X != null || Y != null || DeltaX != null || DeltaY != null;
        if (Width != null || Height != null)
        {
            if (Operation != "resize" || !adapter.Offers("browserViewport") || pointer || Text != null || Key != null ||
                !ValidViewport(shell.Debug.ViewportWidth, shell.Debug.ViewportHeight) || !ValidViewport(Width, Height))
                throw new ArgumentException("Invalid browser resize request.");

            return new { op, shell.Id, shell.Sequence, Action, Operation, Width, Height };
        }

        return Operation switch
        {
            "text" when !pointer && Key == null && ValidBrowserText(Text)
                => new { op, shell.Id, shell.Sequence, Action, Operation, Text },
            "key" when !pointer && Text == null && ValidBrowserKey(Key)
                => new { op, shell.Id, shell.Sequence, Action, Operation, Key },
            "scroll" when ValidScroll(shell.Debug)
                => new { op, shell.Id, shell.Sequence, Action, Operation, X, Y, DeltaX, DeltaY },
            "back" or "forward" or "reload" when !pointer && Text == null && Key == null
                => new { op, shell.Id, shell.Sequence, Action, Operation },
            _ => throw new ArgumentException("Invalid browser input.")
        };
    }
}
