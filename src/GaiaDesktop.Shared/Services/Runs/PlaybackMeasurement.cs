using System.Diagnostics;
using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Shared.Services.Runs;

/// <summary>First native PCM queue to first observed playout progress, at the existing reporting cadence.</summary>
internal sealed class PlaybackMeasurement
{
    private const string PlaybackType = "voice_playback";

    private readonly RunExperienceService _service;
    private readonly RunExperienceService.Scope _owner;
    private readonly Task<Gaia.Sdk.Runs.RunExperienceConfig> _configuration;
    private long _initial;
    private long _queued;
    private int _considered;

    public PlaybackMeasurement(RunExperienceService service)
    {
        _service = service;
        _owner = service.Current;
        _configuration = service.GetConfigAsync(_owner);
    }

    public void FirstChunk(IAudioSessionService audio)
    {
        if (Volatile.Read(ref _considered) != 0 || Interlocked.Exchange(ref _considered, 1) != 0 ||
            !_configuration.IsCompletedSuccessfully || _configuration.Result.SampleRate is not (> 0 and <= 1) ||
            Random.Shared.NextDouble() >= _configuration.Result.SampleRate)
            return;

        _service.Started(_owner, PlaybackType);
        try
        {
            var position = audio.GetPlaybackPosition();
            if (position.QueuedSamples != 0)
            {
                _service.Discarded(_owner, PlaybackType);
                return;
            }

            _initial = position.PlayedSamples;
            if (Interlocked.CompareExchange(ref _queued, Stopwatch.GetTimestamp(), 0) != 0)
                _service.Discarded(_owner, PlaybackType);
        }
        catch (Exception)
        {
            // An unavailable playback counter must never interrupt playback.
            _service.Discarded(_owner, PlaybackType);
        }
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _queued, -1) > 0)
            _service.Discarded(_owner, PlaybackType);
    }

    public void Observe(AudioPlaybackPosition position)
    {
        var start = Volatile.Read(ref _queued);
        if (start <= 0 || position.PlayedSamples <= _initial || Interlocked.CompareExchange(ref _queued, -1, start) != start)
            return;

        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (elapsed is >= 0 and <= 3_600_000)
            _service.Record(_owner, new(PlaybackType, (int)Math.Round(elapsed)));
        else
            _service.Discarded(_owner, PlaybackType);
    }
}
