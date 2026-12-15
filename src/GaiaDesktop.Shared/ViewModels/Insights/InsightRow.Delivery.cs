namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed record InsightDeliveryStep(string Label, string Detail);

public sealed record InsightOutcome(string Id, string Label);

public sealed partial record InsightRow
{
    private static readonly InsightOutcome[] Outcomes =
    [
        new("useful", "Useful"),
        new("bad_timing", "Bad timing"),
        new("prefer_push", "Prefer push"),
        new("prefer_voice", "Prefer voice"),
        new("accurate", "Accurate"),
        new("incorrect", "Incorrect"),
        new("already_done", "Already done"),
        new("missed", "Missed something")
    ];

    public bool LearnOutcomes { get; init; }

    public string PlanningNote => Data.PlanningNote?.Trim() ?? "";

    public bool HasDelivery => Data.Delivery != null;

    public bool CanAcknowledge => Active && Data.Delivery?.Acknowledged == false;

    public bool CanProtect => Active && Data.Delivery is { CanProtect: true, Protected: false };

    public bool CanUnprotect => Active && Data.Delivery?.Protected == true;

    public bool CanRate => Active && LearnOutcomes && HasDelivery;

    public string DeliveryStatus => Data.Delivery is { } delivery
        ? string.Join(" · ", StatusParts(delivery)) : "";

    public IReadOnlyList<InsightDeliveryStep> Timeline => Data.Delivery?.Events.OrderByDescending(step => step.At)
        .Select(step => new InsightDeliveryStep($"{DeliveryLabel(step.Stage)} · {step.At.ToLocalTime():g}", step.Detail))
        .ToList() ?? [];

    public bool HasTimeline => Data.Delivery?.Events.Count > 0;

    public string FeedbackLabel => Outcomes.FirstOrDefault(item => item.Id == Data.Delivery?.Outcome) is { } value
        ? $"Feedback · {value.Label}" : "Give feedback";

    public IReadOnlyList<InsightOutcome> OutcomeChoices => Data.Delivery?.Outcome == null
        ? Outcomes : [.. Outcomes, new("clear_outcome", "Remove feedback")];

    public bool CanRespond(string action) => action switch
    {
        "acknowledge" => CanAcknowledge,
        "protect" => CanProtect,
        "unprotect" => CanUnprotect,
        _ => CanRate && OutcomeChoices.Any(item => item.Id == action)
    };

    private static string DeliveryLabel(string stage) => stage switch
    {
        "verified" => "Source checked",
        "created" => "In-app alert created",
        "accepted" => "Push accepted by provider",
        "received" => "Received by a device",
        "failed" => "Push failed",
        "unavailable" => "No active push device",
        "suppressed" => "Push withheld",
        "voice_offered" => "Offered in a call",
        _ => Humanize(stage)
    };

    private static IEnumerable<string> StatusParts(Gaia.Sdk.Insights.InsightDelivery delivery)
    {
        yield return DeliveryLabel(delivery.Stage);
        yield return delivery.Attempts switch
        {
            0 => "No alerts sent",
            1 => "1 attempt",
            _ => $"{delivery.Attempts} attempts"
        };

        if (delivery.Protected && delivery.Stage != "protected")
            yield return "Protected";
        if (delivery.Acknowledged && delivery.Stage != "acknowledged")
            yield return "Acknowledged";
    }
}
