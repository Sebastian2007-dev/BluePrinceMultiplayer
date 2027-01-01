using System;

namespace BluePrinceMultiplayer.Voice;

/// <summary>
/// Spricht jemand? Stimme ist deutlich lauter als das Zimmer und hat eine Tonhöhe. Klicken und Tippen hat keine.
/// </summary>
internal sealed class SpeechDetector
{
    private const float Above = 3.2f;          // Vielfaches des Zimmers, rund 10 dB
    private const float Quietest = 0.0025f;    // leiser ist nie Sprache, rund -52 dB
    private const float Voiced = 0.5f;
    private const int Needed = 3, Hold = 30;   // Blöcke von 10 ms
    private const int Step = 6, Half = 120;    // 8 kHz reichen für die Tonhöhe, verglichen werden 30 ms

    private readonly float[] _past = new float[Half * 2];
    private float _room = 0.002f;
    private int _voiced, _hold;

    public bool IsSpeech => _hold > 0;
    public float Level { get; private set; }

    public void Push(float[] block)
    {
        var sum = 0f;
        foreach (var value in block) sum += value * value;
        Level = MathF.Sqrt(sum / block.Length);

        var fresh = block.Length / Step;
        Array.Copy(_past, fresh, _past, 0, _past.Length - fresh);
        for (var i = 0; i < fresh; i++)
        {
            var mean = 0f;
            for (var k = 0; k < Step; k++) mean += block[i * Step + k];
            _past[_past.Length - fresh + i] = mean / Step;
        }

        var loud = Level > Quietest && Level > _room * Above;
        // Das Zimmer: sinkt schnell, steigt langsam, während gesprochen wird fast gar nicht
        _room += (Level - _room) * (Level < _room ? 0.1f : loud ? 0.0005f : 0.01f);
        _room = Math.Clamp(_room, 0.0002f, 0.05f);

        _voiced = loud && Pitch() > Voiced ? _voiced + 1 : Math.Max(0, _voiced - 1);
        if (_voiced >= Needed || _hold > 0 && loud) { _hold = Hold; _voiced = Math.Min(_voiced, Needed * 2); }
        else if (_hold > 0) _hold--;
    }

    /// <summary>Wie sehr sich der Ton mit 70 bis 400 Hz wiederholt, 1 ist ganz.</summary>
    private float Pitch()
    {
        var best = 0f;
        for (var lag = 20; lag <= 114; lag++)
        {
            float both = 0f, now = 1e-9f, then = 1e-9f;
            for (var i = Half; i < _past.Length; i++)
            {
                float a = _past[i], b = _past[i - lag];
                both += a * b;
                now += a * a;
                then += b * b;
            }
            best = Math.Max(best, both / MathF.Sqrt(now * then));
        }
        return best;
    }
}
