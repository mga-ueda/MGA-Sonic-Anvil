namespace MgaSonicAnvil.UI;

/// <summary>再生ヘッド後方の軌跡サンプル。エディタ波形と F3 で同じ記録規則を使う。</summary>
internal sealed class SeekPlaybackTrail
{
    private const double MinSecDelta = 0.02;
    private const int SampleMinIntervalMs = 24;
    private const int MaxSamples = 900;
    private const double DiscontinuityBaseSec = 1.25;

    private readonly List<(long Frame, long TickMs)> _samples = [];
    private readonly List<(long Frame, long TickMs)> _reverseSamples = [];
    private readonly List<(long Frame, long TickMs)> _exitSamples = [];
    private readonly Func<int> _sampleRate;
    private readonly Func<long> _frameCount;
    private readonly Func<double> _fadeMs;

    public SeekPlaybackTrail(Func<int> sampleRate, Func<long> frameCount, Func<double> fadeMs)
    {
        _sampleRate = sampleRate;
        _frameCount = frameCount;
        _fadeMs = fadeMs;
    }

    public bool IsActive { get; private set; }

    public IReadOnlyList<(long Frame, long TickMs)> Samples => _samples;

    public IReadOnlyList<(long Frame, long TickMs)> ReverseSamples => _reverseSamples;

    public IReadOnlyList<(long Frame, long TickMs)> ExitSamples => _exitSamples;

    public void SetActive(bool active)
    {
        IsActive = active;
        if (!active)
        {
            _samples.Clear();
            _reverseSamples.Clear();
            _exitSamples.Clear();
        }
    }

    public void ClearExit() => _exitSamples.Clear();

    public void PruneAll()
    {
        var now = Environment.TickCount64;
        PruneByAge(now, _samples);
        PruneByAge(now, _reverseSamples);
        PruneByAge(now, _exitSamples);
    }

    /// <summary>出口ヘッド（前方のみ）。フレームが戻ったらそのリストを捨てる。</summary>
    private void ResetExitIfRewound(long frame)
    {
        if (!IsActive || _exitSamples.Count == 0)
        {
            return;
        }

        if (frame < _exitSamples[^1].Frame)
        {
            _exitSamples.Clear();
        }
    }

    /// <summary>
    /// 逆方向ジャンプ時だけ、前方サンプルを右残光用へ移す（順方向の残し方はいじらない）。
    /// 順方向へ戻るときは逆方向リストを捨てるだけ。
    /// </summary>
    public void ClearOppositeIfDirectionChanged(long frame)
    {
        if (!IsActive)
        {
            return;
        }

        if (_samples.Count > 0 && frame < _samples[^1].Frame)
        {
            _reverseSamples.Clear();
            foreach (var sample in _samples)
            {
                if (sample.Frame > frame)
                {
                    _reverseSamples.Add(sample);
                }
            }

            _samples.Clear();
            return;
        }

        if (_reverseSamples.Count > 0 && frame > _reverseSamples[^1].Frame)
        {
            _reverseSamples.Clear();
        }
    }

    public void Record(long frame)
    {
        if (!IsActive)
        {
            return;
        }

        var active = _reverseSamples.Count > 0 ? _reverseSamples : _samples;
        if (active.Count == 0)
        {
            Append(frame, _samples);
            return;
        }

        var last = active[^1];
        if (FramesToSec(Math.Abs(frame - last.Frame)) >= DiscontinuitySec())
        {
            var from = last.Frame;
            _samples.Clear();
            _reverseSamples.Clear();
            if (frame < from)
            {
                // 逆方向の不連続ジャンプだけ出発点を残す。順方向は従来どおり到着点のみ。
                _reverseSamples.Add((from, Environment.TickCount64));
                Append(frame, _reverseSamples);
            }
            else
            {
                Append(frame, _samples);
            }

            return;
        }

        if (frame < last.Frame)
        {
            if (!ReferenceEquals(active, _reverseSamples))
            {
                // 切替直前の位置を種にして、右側に履歴帯が残るようにする。
                _reverseSamples.Clear();
                _reverseSamples.Add(last);
                _samples.Clear();
            }

            Append(frame, _reverseSamples);
            return;
        }

        if (frame > last.Frame)
        {
            if (!ReferenceEquals(active, _samples))
            {
                _reverseSamples.Clear();
            }

            Append(frame, _samples);
            return;
        }

        Append(frame, active);
    }

    public void RecordExit(long frame)
    {
        if (!IsActive)
        {
            return;
        }

        ResetExitIfRewound(frame);
        if (_exitSamples.Count > 0
            && FramesToSec(Math.Abs(frame - _exitSamples[^1].Frame)) >= DiscontinuitySec())
        {
            _exitSamples.Clear();
        }

        Append(frame, _exitSamples);
    }

    private void Append(long frame, List<(long Frame, long TickMs)> samples)
    {
        var now = Environment.TickCount64;
        if (samples.Count > 0)
        {
            var last = samples[^1];
            var secDelta = FramesToSec(Math.Abs(frame - last.Frame));
            if (now - last.TickMs < SampleMinIntervalMs && secDelta < MinSecDelta)
            {
                return;
            }
        }

        samples.Add((frame, now));
        PruneByAge(now, samples);
        if (samples.Count > MaxSamples)
        {
            samples.RemoveRange(0, samples.Count - MaxSamples);
            PruneByAge(now, samples);
        }
    }

    private void PruneByAge(long now, List<(long Frame, long TickMs)> samples)
    {
        if (samples.Count == 0)
        {
            return;
        }

        var retainMs = Math.Max(SeekPlaybackTrailPaint.SampleRetainMs, _fadeMs());
        var remove = 0;
        while (remove < samples.Count && now - samples[remove].TickMs >= retainMs)
        {
            remove++;
        }

        if (remove > 0)
        {
            samples.RemoveRange(0, remove);
        }
    }

    private double FramesToSec(long frames)
    {
        var rate = _sampleRate();
        return rate <= 0 ? frames / 48000d : frames / (double)rate;
    }

    private double DiscontinuitySec()
    {
        var rate = _sampleRate();
        var durationSec = rate <= 0 ? 0 : _frameCount() / (double)rate;
        return durationSec <= 0 ? DiscontinuityBaseSec : Math.Max(DiscontinuityBaseSec, durationSec * 0.025);
    }
}
