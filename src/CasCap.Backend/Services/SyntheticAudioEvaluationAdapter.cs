namespace CasCap.Services;

/// <summary>Offline one-second PCM tone fixtures with scripted transcripts, not a speech-recognition benchmark.</summary>
internal sealed class SyntheticAudioEvaluationAdapter
{
    /// <summary>Each turn has separately charged synthesis, input and transcription stages.</summary>
    internal const int Operations = 3;

    /// <summary>Fixed duration per operation in milliseconds. Responses use text only.</summary>
    internal const int Duration = 1000;

    private const int SamplesPerMillisecond = 8;

    /// <summary>Prepare and consume only a bounded in-memory synthetic signal; discard it after this turn.</summary>
    internal async Task<string?> TranscribeAsync(string expected, string? transcript, OperationalEvaluationObservation.Timeline timeline,
        OperationalEvaluationDispatch dispatch, EvaluationBudget budget)
    {
        var pcm = await dispatch.AudioAsync<short[]>(budget, Duration, () =>
        {
            var samples = new short[SamplesPerMillisecond * Duration];
            var frequency = expected.Length * 100;
            var voiced = timeline.Silence ? 0 : Math.Min(timeline.InputEnd ?? Duration, timeline.Boundary ?? Duration);
            for (var i = 0; i < voiced * SamplesPerMillisecond; i++)
                samples[i] = (short)(4096 * Math.Sin(Math.Tau * frequency * i / samples.Length));
            return (samples, samples.Length / SamplesPerMillisecond);
        });
        var received = await dispatch.AudioAsync<bool>(budget, Duration, () =>
            (pcm.AsSpan().ContainsAnyExcept((short)0), pcm.Length / SamplesPerMillisecond));
        return await dispatch.AudioAsync<string?>(budget, Duration, () =>
            (received ? transcript : null, pcm.Length / SamplesPerMillisecond));
    }
}
