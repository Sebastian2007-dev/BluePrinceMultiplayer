#if DEV
using System;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Phase-0-Test für Remote-Avatare ohne Mitspieler: Die Figur steht vor dem Spieler und führt nacheinander alle
/// Bewegungen vor. Positionen bekommt sie wie später aus dem Netzwerk nur einige Male pro Sekunde.
/// </summary>
internal sealed class AvatarDemo
{
    private const float Distance = 4f;
    private const string DemoItem = "GEAR WRENCH"; // liegt beim Greifen in der Hand
    private const float ActSeconds = 1.6f; // so oft wiederholt sich eine kurze Handlung
    private const float StepSeconds = 7f;
    private const float SendInterval = 1f / 15f;
    private const float CircleRadius = 1.5f;
    private const float SizeStep = 0.05f;
    private const float MinEyeHeight = 0.5f; // während der Kamerafahrt am Tagesanfang fehlt der Boden

    private enum Step { Stand, Walk, Run, Backwards, Left, Right, Turn, Circle, Hidden, Draft, Grab, Map, Hammer, PowerHammer, Jackhammer, Craft, Dig }

    private static readonly string[] Titles =
    {
        "Standing", "Walking in place", "Running in place", "Walking backwards in place",
        "Sidestep left", "Sidestep right", "Turning in place", "Walking in a circle", "Invisible (performance comparison)",
        "Drafting", "Picking something up", "Reading the blueprint", "Hammer", "Power hammer", "Jackhammer", "Crafting", "Digging",
    };

    private readonly MelonLogger.Instance _log;
    private readonly LocalPlayer _player = new();
    private RemoteAvatar _avatar;
    private Step _step;
    private Vector3 _center;
    private float _yaw;
    private float _stepStart, _nextSend;
    private float _angle;
    private int _frames;
    private float _nextAct;
    private float _size = 1f;

    /// <summary>Name über der Figur.</summary>
    public System.Func<string> OwnName { private get; set; }

    public AvatarDemo(MelonLogger.Instance log) => _log = log;

    public void Toggle()
    {
        if (_avatar != null)
        {
            Stop();
            _log.Detail("Vorführung beendet.");
            return;
        }

        if (!_player.Refresh())
        {
            _log.Unusual("Vorführung: Spielerfigur nicht aktiv. Das geht nur im Anwesen.");
            return;
        }

        if (_player.EyeHeight < MinEyeHeight)
        {
            _log.Unusual("Vorführung: noch kein Boden unter dem Spieler. Bitte nach der Kamerafahrt am Tagesanfang noch einmal F7 drücken.");
            return;
        }

        try
        {
            var ground = _player.GroundName;
            var forward = Quaternion.Euler(0f, _player.Yaw, 0f) * Vector3.forward;
            _center = _player.Ground(_player.Feet + forward * Distance);
            _yaw = _player.Yaw + 180f;
            _log.Detail($"Vorführung gestartet. Augenhöhe {_player.EyeHeight:0.00}, Boden '{ground}', Figur {_center.y - _player.Feet.y:0.00} über deinem Boden.");
            _avatar = new RemoteAvatar(OwnName(), _log) { Size = _size };
            Enter(Step.Stand);
        }
        catch (Exception e)
        {
            Stop();
            _log.Fault($"Vorführung: {e}");
        }
    }

    public void Next()
    {
        if (_avatar != null) Enter((Step)(((int)_step + 1) % Titles.Length));
    }

#if DEV
    private bool _hold;

    /// <summary>Eine Bewegung aus einem festen Winkel zeigen, 0 = von vorn. Bleibt stehen, bis der nächste Befehl kommt.</summary>
    public void Show(int step, float angle)
    {
        if (_avatar == null) return;
        _hold = true;
        _yaw = _player.Yaw + 180f + angle;
        Enter((Step)step);
    }
#else
    private const bool _hold = false;
#endif

    public void Resize(int direction)
    {
        if (_avatar == null) return;
        _size = Mathf.Clamp(_size + direction * SizeStep, 0.4f, 2.5f);
        _avatar.Size = _size;
        _log.Detail($"Größe: {_size * 100f:0} %");
    }

    private void Enter(Step step)
    {
        var now = Time.realtimeSinceStartup;
        if (_frames > 0) _log.Detail($"{Titles[(int)_step]}: {_frames / (now - _stepStart):0} Bilder/s");
        _step = step;
        _stepStart = now;
        _frames = 0;
        _nextSend = 0f;
        _angle = 0f;
        _avatar.Invisible = step == Step.Hidden;
        _nextAct = 0f;
        if (step < Step.Draft) _avatar.Do(Motions.Act.None);
        _avatar.Treadmill = step switch
        {
            Step.Walk => Vector3.forward * _avatar.WalkSpeed,
            Step.Run => Vector3.forward * _avatar.RunSpeed,
            Step.Backwards => Vector3.back * _avatar.WalkSpeed,
            Step.Left => Vector3.left * _avatar.WalkSpeed,
            Step.Right => Vector3.right * _avatar.WalkSpeed,
            _ => Vector3.zero,
        };
    }

    public void LateUpdate()
    {
        if (_avatar == null) return;
        if (!_avatar.IsAlive)
        {
            Stop();
            return;
        }

        try
        {
            if (!_player.Refresh()) return;
            var now = Time.realtimeSinceStartup;
            if (!_hold && now - _stepStart > StepSeconds) Next();
            if (now >= _nextSend)
            {
                _nextSend = now + SendInterval;
                Send(now);
            }
            if (_step >= Step.Draft && now >= _nextAct)
            {
                _nextAct = now + (_step is Step.Grab or Step.Hammer or Step.Dig ? ActSeconds : float.MaxValue);
                var item = _step == Step.Grab ? Prop.Find(DemoItem) : null;
                _avatar.Do((Motions.Act)(_step - Step.Draft + (int)Motions.Act.Draft), item == null ? null : Prop.FromItem(item.transform));
            }
            _avatar.Update(now, Time.unscaledDeltaTime, _player.Camera.transform.position);
            _frames++;
        }
        catch (Exception e)
        {
            _log.Fault($"Vorführung: {e}");
            Stop();
        }
    }

    private void Send(float now)
    {
        var position = _center;
        var yaw = _yaw;
        var time = now - _stepStart;
        if (_step == Step.Turn) yaw += time / StepSeconds * 360f;
        if (_step == Step.Circle)
        {
            _angle += _avatar.WalkSpeed * SendInterval / CircleRadius * Mathf.Rad2Deg;
            // Der Kreis beginnt in der Mitte der Vorführung und führt am Spieler vorbei.
            var middle = _center - Quaternion.Euler(0f, _yaw - 90f, 0f) * Vector3.forward * CircleRadius;
            position = _player.Ground(middle + Quaternion.Euler(0f, _yaw - 90f + _angle, 0f) * Vector3.forward * CircleRadius);
            yaw += _angle;
        }
        _avatar.Push(now, position, yaw);
    }

    public void Draw()
    {
        if (_avatar == null || _player.Camera == null) return;
        _avatar.DrawName(_player.Camera, $"{Titles[(int)_step]}  |  Size {_size * 100f:0} %\nF6 next   Page Up/Down size   F7 close", true, Hud.White);
    }

    public void Stop()
    {
        _avatar?.Destroy();
        _avatar = null;
        _frames = 0;
    }
}
#endif
