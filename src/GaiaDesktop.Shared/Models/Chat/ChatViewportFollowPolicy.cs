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
        const double followTolerance = 32;
        var nearLatest = scrollableHeight - offset <= followTolerance;
        // When the virtualized document settles, the scroll extent and its
        // anchored offset can shrink together. A previous ChangeView can also
        // land below the new end after additional text arrived. Neither is a
        // reader scrolling away from the latest reply.
        var movingAway = _offset >= 0 && offset < _offset - (extentChanged ? followTolerance : 0.5)
            && scrollableHeight - offset > _extent - _offset + 0.5;
        if (offsetChanged && (movingAway || nearLatest))
            IsFollowingLatest = nearLatest;
        _offset = offset;
        _extent = scrollableHeight;
        return extentChanged && IsFollowingLatest;
    }
}
