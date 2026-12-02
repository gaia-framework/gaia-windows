using System;
using System.Globalization;
using System.Text.Json;

namespace GaiaDesktop.WinUI.Services.Voice;
// Optional local observations. Invalid/stale diagnostics never change call controls or readiness.
internal sealed class VoiceMicrophoneDiagnostics
{
    internal sealed record Snapshot(
        int Generation,
        long Revision,
        bool Active,
        bool Muted,
        bool Enabled,
        bool TrackMuted,
        bool Published,
        bool TrackLive,
        double? CaptureSeconds,
        double? CaptureEnergy,
        double? CaptureLevel,
        double? SentBytes,
        double? SentPackets)
    {
        private static string Number(double? value) => value?.ToString("G17", CultureInfo.InvariantCulture) ?? "unavailable";
        internal string LogMessage => $"Live RTC microphone observation: generation={Generation}; revision={Revision}; active={Active}; microphoneMuted={Muted}; microphoneEnabled={Enabled}; microphoneTrackMuted={TrackMuted}; microphonePublished={Published}; microphoneTrackLive={TrackLive}; captureSeconds={Number(CaptureSeconds)}; captureEnergy={Number(CaptureEnergy)}; captureLevel={Number(CaptureLevel)}; sentBytes={Number(SentBytes)}; sentPackets={Number(SentPackets)}";
    }

    private Snapshot? previous;
    private long lastLoggedAt;
    private int logged;

    internal void Observe(
        JsonElement payload,
        int generation,
        VoiceRoomControlReceipt controls,
        long now,
        Action<string> log)
    {
        try
        {
            if (TryRead(payload, generation, controls, out var observation) && observation != null && ShouldLog(observation, now))
                log(observation.LogMessage);
        }
        catch
        { /* Optional diagnostics cannot change call controls, readiness or capture. */
        }
    }

    internal bool ShouldLog(Snapshot value, long now)
    {
        if (logged >= 180 || now < 0)
            return false;

        var changed = previous == null || previous.Generation != value.Generation || previous.Revision != value.Revision || previous.Enabled != value.Enabled || previous.TrackMuted != value.TrackMuted || previous.Published != value.Published || previous.TrackLive != value.TrackLive;

        if (!changed && now - lastLoggedAt < 5_000)
            return false;

        previous = value;
        lastLoggedAt = now;
        logged++;

        return true;
    }

    internal static bool TryRead(
        JsonElement payload,
        int generation,
        VoiceRoomControlReceipt controls,
        out Snapshot? value)
    {
        value = null;

        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("generation", out var gen) || gen.ValueKind != JsonValueKind.Number || !gen.TryGetInt32(out var observedGeneration) || !payload.TryGetProperty("mediaGeneration", out var media) || media.ValueKind != JsonValueKind.Number || !media.TryGetInt32(out var mediaGeneration) || !payload.TryGetProperty("revision", out var rev) || rev.ValueKind != JsonValueKind.Number || !rev.TryGetInt64(out var revision) || observedGeneration != generation || mediaGeneration != generation || !controls.IsCurrent(generation, revision))
            return false;

        bool Boolean(string name, out bool result)
        {
            result = false;

            if (!payload.TryGetProperty(name, out var field) || field.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return false;

            result = field.GetBoolean();

            return true;
        }

        bool Numeric(string name, double maximum, out double? result)
        {
            result = null;

            if (!payload.TryGetProperty(name, out var field))
                return true;

            if (field.ValueKind != JsonValueKind.Number || !field.TryGetDouble(out var number) || !double.IsFinite(number) || number < 0 || number > maximum)
                return false;

            result = number;

            return true;
        }

        const double MaximumCounter = 9_007_199_254_740_991;

        if (!Boolean("active", out var active) || !Boolean("microphoneMuted", out var muted) || !Boolean("microphoneEnabled", out var enabled) || !Boolean("microphoneTrackMuted", out var trackMuted) || !Boolean("microphonePublished", out var published) || !Boolean("microphoneTrackLive", out var trackLive) || !Numeric("captureSeconds", MaximumCounter, out var seconds) || !Numeric("captureEnergy", MaximumCounter, out var energy) || !Numeric("captureLevel", 1, out var level) || !Numeric("sentBytes", MaximumCounter, out var bytes) || !Numeric("sentPackets", MaximumCounter, out var packets))
            return false;

        value = new(generation, revision, active, muted, enabled, trackMuted, published, trackLive, seconds, energy, level, bytes, packets);

        return true;
    }
}
