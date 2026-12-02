using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.ViewModels;

public static class RunStatusAnchors
{
    /// <summary>Choose one visible segment per Run without combining or removing messages.</summary>
    public static IReadOnlyDictionary<ChatMessageViewModel, RunDto> Find(
        IEnumerable<ChatMessageViewModel> messages, IEnumerable<RunDto> runs)
    {
        var all = messages.ToList();
        var byRun = runs.ToDictionary(run => run.Id);
        var byResult = runs.Where(run => !string.IsNullOrEmpty(run.ResultMessageId))
            .GroupBy(run => run.ResultMessageId!).ToDictionary(group => group.Key, group => group.First());

        RunDto? Resolve(ChatMessageViewModel message)
        {
            var id = message is ToolApprovalMessageViewModel approval ? approval.RunId : message.SourceRunId;
            return id != null && byRun.TryGetValue(id, out var run) ? run
                : byResult.GetValueOrDefault(message.Id);
        }

        bool VoiceOwned(ChatMessageViewModel message) => message.Voice != null || !string.IsNullOrWhiteSpace(message.RealtimeSessionId);

        var voiceRuns = all.Where(VoiceOwned).Select(Resolve).OfType<RunDto>().Select(run => run.Id).ToHashSet();
        var anchored = new HashSet<string>();
        var result = new Dictionary<ChatMessageViewModel, RunDto>();

        foreach (var message in all)
        {
            if (!message.IsTimelineVisible || message.Role is not ("assistant" or "tool") || VoiceOwned(message))
            {
                continue;
            }

            var run = Resolve(message);

            if (run != null && !voiceRuns.Contains(run.Id) && anchored.Add(run.Id))
            {
                result.Add(message, run);
            }
        }

        return result;
    }
}
