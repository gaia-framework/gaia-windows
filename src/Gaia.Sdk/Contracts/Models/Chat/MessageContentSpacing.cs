using Gaia.Sdk.Contracts.Dto.Chat;

namespace Gaia.Sdk.Contracts.Models.Chat;

/// <summary>View-only spacing between visible content; canonical items retain their identity and order.</summary>
public sealed record MessageContentSpacing(
    double ChatBefore = 0,
    double ChatIntermediateAfter = 12,
    bool ChatVisible = true,
    double LiveBefore = 0,
    double LiveAfter = 12,
    bool LiveVisible = true,
    bool LiveFollowsProgress = false,
    bool LivePrecedesProgress = false)
{
    public static bool HasParentProgress(MessageContentItem item) =>
        item.IsSubagentProgressUpdate && !string.IsNullOrWhiteSpace(item.Text);

    public static void ApplyChat(IEnumerable<MessageContentItem> content)
    {
        var hasProgress = content.Any(item => item.IsSubagentProgressUpdate);
        MessageContentItem? previous = null;

        foreach (var item in content)
        {
            var visible = !hasProgress
                || item.Type == "tool_invocation"
                || item.Type is "text" or "intermediate_text" or "reasoning_text"
                    && !string.IsNullOrWhiteSpace(item.Text);
            var before = visible && previous != null && (HasParentProgress(previous) || HasParentProgress(item))
                ? Math.Max(0, 12 - ChatBottom(previous)) : 0;

            item.ContentSpacing = item.ContentSpacing with
            {
                ChatBefore = before,
                ChatIntermediateAfter = item.IsSubagentProgressUpdate ? 0 : 12,
                ChatVisible = visible,
            };

            if (visible)
            {
                previous = item;
            }
        }
    }

    public static void ApplyLive(IEnumerable<MessageContentItem> content)
    {
        var hasProgress = content.Any(item => item.IsSubagentProgressUpdate);
        MessageContentItem? previous = null;

        foreach (var item in content)
        {
            var visible = !hasProgress
                || !string.IsNullOrWhiteSpace(item.Text)
                || item.Type == "tool_invocation"
                || item.HasSavedImage
                || item.Type is "audio" or "video" or "document" or "file"
                    && !string.IsNullOrWhiteSpace(item.MediaId);

            item.ContentSpacing = item.ContentSpacing with
            {
                LiveBefore = visible && previous != null && HasParentProgress(previous) ? 12 : 0,
                LiveAfter = HasParentProgress(item) ? 0 : 12,
                LiveVisible = visible,
                LiveFollowsProgress = visible && previous != null && HasParentProgress(previous),
                LivePrecedesProgress = false,
            };

            if (visible && HasParentProgress(item) && previous != null)
            {
                previous.ContentSpacing = previous.ContentSpacing with { LivePrecedesProgress = true };
            }

            if (visible)
            {
                previous = item;
            }
        }
    }

    private static double ChatBottom(MessageContentItem item) => HasParentProgress(item) ? 0 : item.Type switch
    {
        "tool_invocation" => 6,
        "reasoning_text" => 10,
        "intermediate_text" => 12,
        _ => 0,
    };
}
