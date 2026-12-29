using System.Text.Json;

namespace GaiaDesktop.WinUI.Services.Voice;
// Call-local identity and receipt validation; never retains bridge payloads or credentials.
internal sealed class VoiceRoomControlReceipt
{
    internal sealed record Request(
        int Generation,
        long Revision,
        bool Active,
        bool MicrophoneMuted,
        bool OutputMuted);

    internal enum Outcome
    {
        Stale,
        Applied,
        Invalid
    }

    private readonly global::System.Threading.Lock gate = new();
    private Request? current;
    private long revision;

    internal Request Create(
        int generation,
        bool active,
        bool microphoneMuted,
        bool outputMuted)
    {
        lock (gate)
            return current = new(generation, ++revision, active, microphoneMuted, outputMuted);
    }

    internal bool IsCurrent(Request request)
    {
        lock (gate)
            return ReferenceEquals(current, request);
    }

    internal bool IsCurrent(int generation, long revision)
    {
        lock (gate)
            return current?.Generation == generation && current.Revision == revision;
    }

    internal void Clear()
    {
        lock (gate)
            current = null;
    }

    internal Outcome Accept(JsonElement payload, out Request? request)
    {
        lock (gate)
        {
            request = current;

            if (request == null)
                return Outcome.Stale;

            if (!payload.TryGetProperty("generation", out var gen) || !gen.TryGetInt32(out var generation) || !payload.TryGetProperty("revision", out var rev) || !rev.TryGetInt64(out var receivedRevision))
                return Outcome.Invalid;

            if (generation != request.Generation || receivedRevision < request.Revision)
                return Outcome.Stale;

            if (receivedRevision != request.Revision)
                return Outcome.Invalid;

            bool Matches(string name, bool expected) => payload.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False && value.GetBoolean() == expected;

            return Matches("active", request.Active) && Matches("microphoneMuted", request.MicrophoneMuted) && Matches("outputMuted", request.OutputMuted) && Matches("microphoneEnabled", request.Active && !request.MicrophoneMuted) && Matches("microphoneTrackMuted", !request.Active || request.MicrophoneMuted) && Matches("effectiveOutputMuted", !request.Active || request.OutputMuted) ? Outcome.Applied : Outcome.Invalid;
        }
    }
}
