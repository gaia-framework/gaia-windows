namespace GaiaDesktop.Shared.Models.Chat;

/// <summary>Follow growing results only while the reader is at the end of the conversation.</summary>
public sealed class ChatViewportFollowPolicy
{
    private double _offset = -1;
    private double _extent = -1;
    public bool IsFollowingLatest { get; private set; } = true;

    public void FollowLatest() => IsFollowingLatest = true;

    public void PauseFollowing() => IsFollowingLatest = false;

    public bool Observe(double offset, double scrollableHeight)
    {
        if (!double.IsFinite(offset) || !double.IsFinite(scrollableHeight)) return false;
        offset = Math.Max(0, offset);
        scrollableHeight = Math.Max(0, scrollableHeight);
        var extentChanged = Math.Abs(scrollableHeight - _extent) > 0.5;
        var offsetChanged = Math.Abs(offset - _offset) > 0.5;
        // An image decoding (or composer resizing) changes the extent without reader intent.
        // Repeated layout notifications must not turn that growth into a scroll-away gesture.
        var nearLatest = scrollableHeight - offset <= 32;
        var layoutClamp = scrollableHeight < _extent && nearLatest;
        var movedUp = _offset >= 0 && offset < _offset - 0.5 && !layoutClamp;
        if (offsetChanged && (!extentChanged || movedUp || nearLatest))
            IsFollowingLatest = nearLatest;
        _offset = offset;
        _extent = scrollableHeight;
        return extentChanged && IsFollowingLatest;
    }
}
