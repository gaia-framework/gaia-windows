namespace Gaia.Sdk.Code;

/// <summary>Guidance for one attempt. Applied means saved to model input, not that the task succeeded.</summary>
public sealed record CodeSteeringNote(string Id, string Prompt, string Status, DateTimeOffset At);

public sealed partial class CodeSessionsClient
{
    /// <summary>
    /// Offer user guidance at the next model request. Retry an uncertain response with the same
    /// request ID and attempt. This does not start another turn or change permissions.
    /// </summary>
    public Task<CodeSession> SteerAsync(CodeCapabilities capabilities, CodeSession session, Guid requestId,
        string prompt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prompt.Length, 4000, nameof(prompt));
        if (requestId == Guid.Empty)
            throw new ArgumentException("A request ID is required.", nameof(requestId));

        if (!capabilities.CanSteer(session))
            throw new InvalidOperationException("This task cannot receive guidance right now.");

        var body = new { requestId, attempt = session.Attempt, prompt };
        return ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/steer", body, session.Id, cancellationToken);
    }
}
