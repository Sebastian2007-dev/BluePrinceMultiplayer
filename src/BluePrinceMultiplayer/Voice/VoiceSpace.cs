using System;

namespace BluePrinceMultiplayer.Voice;

/// <summary>Wie die Stimme gerade klingen soll.</summary>
/// <param name="Gain">Lautstärke durch Weg und Wände.</param>
/// <param name="Cutoff">Obere Grenze der Höhen in Hertz.</param>
/// <param name="Side">Richtung in Grad, 0 ist vorn, 90 rechts.</param>
/// <param name="Near">0: überall gleich, wie im eigenen Kopf. 1: ganz aus der Richtung.</param>
/// <param name="Reverb">Lautstärke des Halls.</param>
/// <param name="Decay">Nachhall in Sekunden.</param>
/// <param name="Highs">Wie lange die Höhen im Verhältnis nachklingen.</param>
/// <param name="Delay">Sekunden bis zum Hall.</param>
internal readonly record struct VoiceScene(float Gain, float Cutoff, float Side, float Near, float Reverb, float Decay, float Highs, float Delay)
{
    /// <summary>Direkt am Ohr, ohne Haus.</summary>
    public static readonly VoiceScene Direct = new(1f, 20000f, 0f, 0f, 0f, 0.5f, 0.6f, 0.01f);
    public static readonly VoiceScene Silent = Direct with { Gain = 0f };
}

/// <summary>Setzt eine einkanalige Stimme ins Haus: dumpf durch Wände, aus einer Richtung, mit dem Hall des Raums.</summary>
internal sealed class VoiceSpace
{
    private const float Rate = AudioDevice.Rate;
    private const float EarDelay = 0.00062f * Rate;     // so viel später am abgewandten Ohr
    private const float MaxReverb = 0.7f;               // Sprache muss verständlich bleiben
    private static readonly int[] Lengths = { 1423, 1777, 2111, 2539 }; // teilerfremd, sonst klingt es metallisch

    private float _gain, _cutoff = 20000f, _left = 1f, _right = 1f, _leftDelay, _rightDelay, _leftShade = 1f, _rightShade = 1f, _reverb;
    private float _low1, _low2, _low3, _low4, _leftLow, _rightLow;
    private readonly float[] _ear = new float[128];
    private int _earAt;
    private readonly float[] _before = new float[8192];
    private int _beforeAt;
    private readonly float[][] _lines = { new float[Lengths[0]], new float[Lengths[1]], new float[Lengths[2]], new float[Lengths[3]] };
    private readonly int[] _lineAt = new int[4];
    private readonly float[] _damp = new float[4];
    private bool _started;

    /// <summary>Rechnet die nächsten Zeitpunkte und legt sie verschränkt (links, rechts) ab.</summary>
    public void Process(float[] voice, int count, float volume, VoiceScene scene, float[] into)
    {
        var side = scene.Side * MathF.PI / 180f;
        var pan = MathF.Sin(side) * scene.Near; // -1 links, 1 rechts
        float gain = scene.Gain * volume;
        float left = MathF.Sqrt(1f - 0.75f * Math.Max(0f, pan)), right = MathF.Sqrt(1f - 0.75f * Math.Max(0f, -pan));
        var behind = MathF.Cos(side) < 0f ? 1f + 0.35f * MathF.Cos(side) * scene.Near : 1f; // von hinten fehlen Höhen
        float leftDelay = Math.Max(0f, pan) * EarDelay, rightDelay = Math.Max(0f, -pan) * EarDelay;
        float leftShade = behind * (1f - 0.65f * Math.Max(0f, pan)), rightShade = behind * (1f - 0.65f * Math.Max(0f, -pan));
        var reverb = Math.Min(MaxReverb, scene.Reverb);
        if (!_started)
        {
            _started = true;
            (_gain, _cutoff, _left, _right, _leftDelay, _rightDelay, _leftShade, _rightShade, _reverb) = (gain, scene.Cutoff, left, right, leftDelay, rightDelay, leftShade, rightShade, reverb);
        }

        const float Glide = 0.0006f; // rund 35 ms
        var late = Math.Clamp((int)(scene.Delay * Rate), 1, _before.Length - 1);
        Span<float> keep = stackalloc float[4];
        for (var i = 0; i < 4; i++) keep[i] = MathF.Pow(10f, -3f * Lengths[i] / Rate / Math.Max(0.1f, scene.Decay));
        var damp = Math.Clamp(1f - scene.Highs, 0f, 0.9f) * 0.6f;
        var pass = Pass(_cutoff);

        for (var i = 0; i < count; i++)
        {
            _gain += (gain - _gain) * Glide;
            _left += (left - _left) * Glide;
            _right += (right - _right) * Glide;
            _leftDelay += (leftDelay - _leftDelay) * Glide;
            _rightDelay += (rightDelay - _rightDelay) * Glide;
            _leftShade += (leftShade - _leftShade) * Glide;
            _rightShade += (rightShade - _rightShade) * Glide;
            _reverb += (reverb - _reverb) * Glide;
            if (i % 32 == 0)
            {
                _cutoff *= MathF.Pow(scene.Cutoff / _cutoff, 32f * Glide); // Tonhöhen hört man in Verhältnissen
                pass = Pass(_cutoff);
            }

            var x = voice[i] * _gain;
            if (pass < 0.999f)
            {
                _low1 += (x - _low1) * pass;
                _low2 += (_low1 - _low2) * pass;
                _low3 += (_low2 - _low3) * pass;
                _low4 += (_low3 - _low4) * pass;
                x = _low4;
            }
            else _low1 = _low2 = _low3 = _low4 = x;

            _earAt = (_earAt + 1) & 127;
            _ear[_earAt] = x;
            _leftLow += (Ear(_leftDelay) - _leftLow) * _leftShade;
            _rightLow += (Ear(_rightDelay) - _rightLow) * _rightShade;

            _before[_beforeAt] = x;
            var echo = _before[(_beforeAt - late + _before.Length) % _before.Length];
            _beforeAt = (_beforeAt + 1) % _before.Length;
            float a = Line(0, damp), b = Line(1, damp), c = Line(2, damp), d = Line(3, damp);
            float half = (a + b + c + d) * 0.5f;
            Feed(0, echo + (a - half) * keep[0]);
            Feed(1, echo + (b - half) * keep[1]);
            Feed(2, echo + (c - half) * keep[2]);
            Feed(3, echo + (d - half) * keep[3]);

            into[i * 2] = Soft(_leftLow * _left + (a - c) * 0.5f * _reverb);
            into[i * 2 + 1] = Soft(_rightLow * _right + (b - d) * 0.5f * _reverb);
        }
    }

    // Vier einfache Filter hintereinander dämpfen an ihrer Grenze zusammen 12 dB, deshalb liegt jede höher.
    private static float Pass(float cutoff) => cutoff >= 18000f ? 1f : 1f - MathF.Exp(-2f * MathF.PI * cutoff * 2.3f / Rate);

    private float Ear(float delay)
    {
        var whole = (int)delay;
        var part = delay - whole;
        return _ear[(_earAt - whole) & 127] * (1f - part) + _ear[(_earAt - whole - 1) & 127] * part;
    }

    private float Line(int line, float damp)
    {
        var value = _lines[line][_lineAt[line]];
        return _damp[line] = value + (_damp[line] - value) * damp;
    }

    private void Feed(int line, float value)
    {
        _lines[line][_lineAt[line]] = value + 1e-20f;
        if (++_lineAt[line] == _lines[line].Length) _lineAt[line] = 0;
    }

    /// <summary>Bis 0,7 unverändert, darüber weich begrenzt.</summary>
    private static float Soft(float x)
    {
        var size = MathF.Abs(x);
        return size <= 0.7f ? x : MathF.CopySign(0.7f + 0.3f * MathF.Tanh((size - 0.7f) / 0.3f), x);
    }
}
