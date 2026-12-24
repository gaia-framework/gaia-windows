namespace GaiaDesktop.Shared.ViewModels.Subagents;

public static class TeamLabels
{
    internal static bool IsClosed(string status) => status is "complete" or "partial" or "failed" or "cancelled";

    public static string State(string value) => value switch
    {
        "waiting" => "Waiting for prerequisites",
        "review" => "Needs review",
        "sealed" => "Finishing",
        "partial" => "Partially complete",
        "waiting_for_approval" => "Needs approval",
        "waiting_for_subagents" => "Waiting for workers",
        _ => Sentence(value)
    };

    internal static string Fallback(string reason) => reason switch
    {
        "provider_rate_limited" => "Provider rate limit reached",
        "provider_timeout" => "Provider timed out",
        "provider_unavailable" => "Provider unavailable",
        "provider_model_unavailable" => "Model unavailable",
        _ => "Provider failure"
    };

    internal static string MessageKind(string kind) => kind switch
    {
        "info" => "Information",
        "review" => "Review request",
        "assistance" => "Assistance request",
        _ => Sentence(kind)
    };

    internal static string Activity(string kind) => kind switch
    {
        "plan" or "planned" => "Created the plan",
        "edit" or "edited" => "Updated the plan",
        "assigned" => "Assigned the task",
        "review" => "Ready for review",
        "accept" => "Accepted the result",
        "revise" => "Requested a revision",
        "block" => "Blocked the task",
        "abandon" => "Abandoned the task",
        "send" => "Sent a message",
        "inbox" => "Received messages",
        "ack" => "Acknowledged a message",
        "publish" => "Published an artifact",
        "sealed" => "Closed the plan to changes",
        "complete" => "Completed the plan",
        "partial" => "Completed part of the plan",
        "cancelled" => "Cancelled the plan",
        "failed" => "Plan failed",
        _ => Sentence(kind)
    };

    internal static string Actor(string actor) => actor switch
    {
        "owner" or "user" => "You",
        "worker" => "Worker",
        "system" => "System",
        "lead" => "Lead",
        _ => actor
    };

    private static string Sentence(string value) => string.IsNullOrEmpty(value) ? "" :
        char.ToUpperInvariant(value[0]) + value[1..].Replace('_', ' ');
}
