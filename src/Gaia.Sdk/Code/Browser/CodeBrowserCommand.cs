namespace Gaia.Sdk.Code;

/// <summary>Submit once against the current owner and version. Do not replay input on a newer frame.</summary>
public sealed record CodeBrowserCommand(string Op, string? Address = null, string? TabId = null,
    string? Key = null, string? Text = null, int? X = null, int? Y = null, int? DeltaX = null, int? DeltaY = null,
    int? Width = null, int? Height = null)
{
    internal object ForSession(CodeBrowserSession current)
    {
        current.Checked();
        if (!current.Allows(Op))
            throw new InvalidOperationException("This browser operation is unavailable.");

        bool inside = X >= 0 && X < current.Width && Y >= 0 && Y < current.Height;
        return Op switch
        {
            "read" or "takeover" or "release" or "back" or "forward" or "reload" =>
                new { Op, current.Id, current.Version },
            "click" when inside => new { Op, current.Id, current.Version, X, Y },
            "scroll" when inside && DeltaX is >= -1200 and <= 1200 && DeltaY is >= -1200 and <= 1200 &&
                (DeltaX != 0 || DeltaY != 0) =>
                new { Op, current.Id, current.Version, X, Y, DeltaX, DeltaY },
            "text" when CodeDebugRequest.ValidBrowserText(Text) => new { Op, current.Id, current.Version, Text },
            "key" when CodeDebugRequest.ValidBrowserKey(Key) => new { Op, current.Id, current.Version, Key },
            "navigate" or "newTab" when !string.IsNullOrWhiteSpace(Address) =>
                new { Op, current.Id, current.Version, Address },
            "resize" when CodeDebugRequest.ValidViewport(Width, Height) => new { Op, current.Id, current.Version, Width, Height },
            "selectTab" or "closeTab" when current.Tabs.Any(tab => tab.Id == TabId) =>
                new { Op, current.Id, current.Version, TabId },
            _ => throw new ArgumentException("Invalid browser command.")
        };
    }
}
