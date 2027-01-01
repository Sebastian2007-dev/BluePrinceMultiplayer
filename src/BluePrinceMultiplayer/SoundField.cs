using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using UnityEngine.Audio;
using UnityStandardAssets.Characters.FirstPerson;

namespace BluePrinceMultiplayer;

/// <summary>
/// Lässt Töne der Mitspieler so klingen, wie sie durch das Haus kämen: aus der richtigen Tür, hinter Wänden dumpf und
/// leise, mit dem Hall des Raums. Darüber laufen ihre Schritte und einmalige Töne dessen, was sie bedienen.
/// </summary>
internal sealed class SoundField
{
    private const float TraceInterval = 0.12f, Glide = 9f; // Werte gleiten, sonst knackt es
    private const float Spread = 4f;      // so weit weg steht die Quelle höchstens in Richtung des Tons, die Entfernung steckt in der Lautstärke
    private const float StepVolume = 0.5f, RunVolume = 0.75f;
    private const float EarReverb = 0.25f; // Anteil des Raums, in dem man selbst steht
    private const float OwnReach = 3.5f, PeerReach = 3f, ClaimSeconds = 10f;
    private const int Voices = 10, Ahead = 5;

    /// <summary>Eine Quelle mit eigenen Filtern.</summary>
    public sealed class Voice
    {
        internal GameObject Object;
        internal AudioSource Bright, Dull; // dieselbe Stelle im selben Ton
        internal AudioReverbFilter Reverb;
        internal Vector3 At;
        internal AudioSource Instead; // vertritt diese stumme Quelle des Spiels
        internal float Volume, NextTrace, Until;
        internal SoundPath Path;
        internal float Gain, Cutoff;
        internal Vector3 From;
        internal Acoustics Room, Sounds;
        internal bool Fresh;
    }

    /// <summary>Eine Quelle des Spiels, die gerade dem Mitspieler gehört.</summary>
    private sealed class Stand
    {
        public AudioSource Source;
        public bool Mute, Playing;
        public int At;
        public Voice Voice;
    }

    private static SoundField _active;
    private readonly MelonLogger.Instance _log;
    private readonly RoomSync _rooms;
    private readonly PlayerSync _players;
    private readonly SoundMap _map = new();
    private readonly SoundBaker _baker = new();
    private readonly List<Stand> _stands = new();
    private readonly List<Voice> _voices = new();
    private readonly Dictionary<int, (string Name, bool Found)> _names = new();
    private AudioMixerGroup _mixer;
    private FirstPersonController _walker;
    private bool _inEstate;
    private readonly List<(Vector3 At, float Until)> _claims = new();

    /// <summary>Schritte eines Mitspielers.</summary>
    private sealed class Walk
    {
        public int Last = -1;
        public AudioCollectionAsset Ground;
        public readonly List<AudioClip> Clips = new(), Next = new();
        public AudioClip LastClip;
        public float Volume = 1f, NextVolume = 1f;
    }

    private readonly Walk[] _walks = new Walk[Net.Router.Slots]; // je Platz
    private readonly System.Random _random = new();

    public SoundField(RoomSync rooms, PlayerSync players, HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _active = this;
        _rooms = rooms;
        _players = players;
        _log = log;
        _map.HasRoom = tile => NameOf(tile) != null;
        try
        {
            harmony.Patch(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.PlayClipAtPoint), new[] { typeof(AudioClip), typeof(Vector3), typeof(float) }),
                new HarmonyMethod(typeof(SoundField), nameof(OnPlayClip)));
            harmony.Patch(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip), typeof(float) }),
                new HarmonyMethod(typeof(SoundField), nameof(OnOneShot)));
        }
        catch (Exception e) { _log.Unusual($"Raumklang: einmalige Töne bleiben, wie sie sind ({e.Message})."); }
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _voices.Clear(); // mit der Szene verschwunden
        _stands.Clear();
        _baker.Clear();
        _names.Clear();
        _map.Forget();
        _walker = null;
        Array.Clear(_walks, 0, _walks.Length);
        _mixer = null;
        _claims.Clear();
    }

    private static bool IsOn => ModSettings.RoomAcoustics;

    /// <summary>Der Mitspieler bedient dort etwas: Einmalige Töne von dieser Stelle gehören für kurze Zeit ihm.</summary>
    public void Claim(Vector3 position)
    {
        var now = Time.realtimeSinceStartup;
        _claims.RemoveAll(claim => now > claim.Until || claim.At == position);
        _claims.Add((position, now + ClaimSeconds));
    }

    private static bool OnPlayClip(AudioClip clip, Vector3 position, float volume)
    {
#if DEV
        if (WorldSync.Trace != null) _active?._log.Detail($"PlayClipAtPoint {clip?.name} {position.ToString("0.0")} {volume}");
#endif
        try { return _active?.Take(clip, position, volume) != true; }
        catch (Exception e) { _active?._log.Unusual($"Raumklang: {e.Message}"); return true; }
    }

    private bool Take(AudioClip clip, Vector3 position, float volume)
    {
        if (!_inEstate || !IsOn || clip == null || _claims.Count == 0 || _players.Local.Camera is not { } ear) return false;
        var now = Time.realtimeSinceStartup;
        if (!_claims.Exists(claim => now < claim.Until && Vector3.Distance(position, claim.At) < PeerReach) || Vector3.Distance(position, ear.transform.position) < OwnReach) return false;
        var voice = Play(clip, position, volume);
#if DEV
        _log.Detail($"Vertritt einmalig {clip.name}: Pegel {voice?.Gain:0.000}, Grenze {voice?.Cutoff:0}");
#endif
        return voice != null;
    }

    private static void OnOneShot(AudioSource __instance, AudioClip __0, float __1)
    {
        try
        {
#if DEV
            if (WorldSync.Trace != null) _active?._log.Detail($"PlayOneShot {__0?.name} an {__instance?.name}");
#endif
            if (_active == null || _active._stands.Count == 0 || __instance == null) return;
            foreach (var stand in _active._stands)
                if (stand.Source != null && stand.Source.Pointer == __instance.Pointer)
                {
                    // Die Quelle selbst läuft stumm mit, denn Abläufe des Spiels warten auf ihr Ende.
                    stand.Source.mute = stand.Mute || _active.Play(__0, __instance.transform.position, __instance.volume * __1, __instance.pitch) != null;
                    return;
                }
        }
        catch (Exception e) { _active?._log.Unusual($"Raumklang: {e.Message}"); }
    }

    /// <summary>Diese Quellen des Spiels klingen ab jetzt durch das Haus.</summary>
    public void Take(AudioSource source)
    {
        if (!_inEstate || !IsOn) return;
        foreach (var known in _stands) if (known.Source != null && known.Source.Pointer == source.Pointer) return;
        _stands.Add(new Stand { Source = source, Mute = source.mute, Playing = source.isPlaying });
    }

    /// <summary>Alle Quellen gehören wieder dem Spiel. Was noch klingt, klingt aus.</summary>
    public void Release()
    {
        foreach (var stand in _stands) if (stand.Source != null) stand.Source.mute = stand.Mute;
        _stands.Clear();
    }

    private void Follow()
    {
        foreach (var stand in _stands)
        {
            if (stand.Source == null) continue;
            var playing = stand.Source.isPlaying && stand.Source.clip != null;
            var at = playing ? stand.Source.timeSamples : 0;
            if (playing && (!stand.Playing || at < stand.At) && at < stand.Source.clip.samples)
            {
                stand.Voice = Play(stand.Source.clip, stand.Source.transform.position, stand.Source.volume, stand.Source.pitch);
                if (stand.Voice != null) stand.Voice.Instead = stand.Source;
                stand.Source.mute = stand.Mute || stand.Voice != null;
#if DEV
                _log.Detail($"Vertritt {stand.Source.name}: {stand.Source.clip.name}, {(stand.Voice == null ? "geht nicht" : $"Pegel {stand.Voice.Gain:0.000}, Grenze {stand.Voice.Cutoff:0}")}");
#endif
            }
            else if (!playing && stand.Playing && stand.Voice is { } voice && voice.Instead == stand.Source && Time.realtimeSinceStartup < voice.Until - 0.3f) Stop(voice); // vorzeitig beendet
            stand.Playing = playing;
            stand.At = at;
        }
    }

    private static void Stop(Voice voice)
    {
        voice.Instead = null;
        voice.Until = 0f;
        if (voice.Object == null) return;
        voice.Bright.Stop();
        voice.Dull.Stop();
    }

    /// <summary>Spielt einen Ton an einer Stelle im Haus. Null, wenn sich dieser Ton nicht umrechnen lässt.</summary>
    public Voice Play(AudioClip clip, Vector3 at, float volume, float pitch = 1f)
    {
        if (!_inEstate || pitch <= 0f || _baker.Get(clip) is not { } pair) return null;
        var voice = Borrow();
        voice.At = at;
        voice.Instead = null;
        voice.Volume = volume;
        voice.Until = Time.realtimeSinceStartup + pair.Length / pitch;
        voice.Bright.clip = pair.Bright;
        voice.Dull.clip = pair.Dull;
        voice.Bright.pitch = voice.Dull.pitch = pitch;
        voice.Fresh = true;
        Tune(voice, 0f);
        if (voice.Path.Gain <= 0f) { voice.Until = 0f; return voice; } // zu weit weg
        // Auf denselben Zeitpunkt gelegt, sonst löschen sich die beiden Fassungen stellenweise aus
        var start = AudioSettings.dspTime;
        voice.Bright.PlayScheduled(start);
        voice.Dull.PlayScheduled(start);
        return voice;
    }

    private Voice Borrow()
    {
        var now = Time.realtimeSinceStartup;
        for (var i = _voices.Count - 1; i >= 0; i--) if (_voices[i].Object == null) _voices.RemoveAt(i);
        Voice oldest = null;
        foreach (var voice in _voices)
        {
            if (now > voice.Until && !voice.Bright.isPlaying) return voice;
            if (oldest == null || voice.Until < oldest.Until) oldest = voice;
        }
        if (_voices.Count >= Voices) { Stop(oldest); return oldest; }
        return Create();
    }

    private Voice Create()
    {
        var fresh = new Voice { Object = new GameObject("BPMP Ton") };
        fresh.Bright = Source(fresh.Object);
        fresh.Dull = Source(fresh.Object);
        fresh.Reverb = fresh.Object.AddComponent<AudioReverbFilter>();
        fresh.Reverb.reverbPreset = AudioReverbPreset.User;
        fresh.Reverb.dryLevel = 0f;
        fresh.Reverb.room = 0f;
        fresh.Reverb.diffusion = 100f;
        fresh.Reverb.density = 100f;
        fresh.Reverb.hfReference = 5000f;
        fresh.Reverb.lfReference = 250f;
        fresh.Reverb.roomLF = 0f;
        fresh.Reverb.roomHF = -300f;
        _voices.Add(fresh);
        return fresh;
    }

    private AudioSource Source(GameObject on)
    {
        var source = on.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.spread = 25f;
        source.rolloffMode = AudioRolloffMode.Linear; // die Entfernung rechnet der Raumklang selbst
        source.minDistance = 500f;
        source.maxDistance = 600f;
        source.reverbZoneMix = 0f;
        source.outputAudioMixerGroup = Mixer();
        return source;
    }

    private readonly (SoundPath Path, Acoustics Room, float Next, float Used)[] _speech = new (SoundPath, Acoustics, float, float)[Net.Router.Slots]; // je Platz

    /// <summary>Wie die Stimme dieses Mitspielers von dieser Stelle aus ankommt. Falsch, solange der Spieler keine Ohren hat.</summary>
    public bool Hear(int slot, Vector3 mouth, out SoundPath path, out Acoustics room, out Transform ear)
    {
        ref var speech = ref _speech[slot];
        path = speech.Path;
        room = speech.Room;
        ear = _inEstate && _players.Local.Camera is { } camera && camera != null ? camera.transform : null;
        if (ear == null) return false;
        var now = Time.realtimeSinceStartup;
        if (now >= speech.Next || now - speech.Used > 1f)
        {
            speech.Next = now + TraceInterval;
            var apart = Vector3.Distance(mouth, ear.position);
            if (IsOn) _map.Refresh(now, SoundMap.TileAt(ear.position));
            path = speech.Path = IsOn ? _map.Trace(mouth, ear.position) : new(SoundMap.Plain(apart), SoundMap.OpenAir, mouth, apart);
            room = speech.Room = Acoustics.Mix(AcousticsAt(mouth), AcousticsAt(ear.position), EarReverb);
        }
        speech.Used = now;
        return true;
    }

    private FirstPersonController Walker() => _walker != null ? _walker : _walker = _players.Player == null ? null : _players.Player.GetComponent<FirstPersonController>();

    /// <summary>Dieselbe Lautstärkegruppe wie die eigenen Schritte, damit die Regler des Spiels auch hier gelten.</summary>
    private AudioMixerGroup Mixer()
    {
        if (_mixer == null && Walker()?.m_AudioSource is { } own) _mixer = own.outputAudioMixerGroup;
        return _mixer;
    }

    public void Update(float deltaTime)
    {
        if (!_inEstate || _players.Local.Camera is not { } ear) return;
        var now = Time.realtimeSinceStartup;
        if (IsOn && (_claims.Count > 0 || _players.AnyAvatar)) _map.Refresh(now, SoundMap.TileAt(ear.transform.position));
        _baker.Update();
        if (_voices.Count < Ahead && _players.AnyAvatar) Create(); // eine je Bild, damit später nichts stockt
        Follow();
        foreach (var voice in _voices)
        {
            if (voice.Object == null || !voice.Bright.isPlaying) continue;
            if (voice.Instead != null)
            {
                voice.At = voice.Instead.transform.position;
                voice.Volume = voice.Instead.volume;
            }
            Tune(voice, deltaTime);
        }
    }

    private void Tune(Voice voice, float deltaTime)
    {
        var ear = _players.Local.Camera.transform.position;
        var now = Time.realtimeSinceStartup;
        if (voice.Fresh || now >= voice.NextTrace)
        {
            voice.NextTrace = now + TraceInterval;
            var apart = Vector3.Distance(voice.At, ear);
            voice.Path = IsOn ? _map.Trace(voice.At, ear) : new(Mathf.Clamp01(1f - apart / 14f), SoundMap.OpenAir, voice.At, apart);
            voice.Room = Acoustics.Mix(AcousticsAt(voice.At), AcousticsAt(ear), EarReverb);
        }
        var t = voice.Fresh ? 1f : 1f - Mathf.Exp(-Glide * deltaTime);
        if (voice.Fresh) voice.Cutoff = voice.Path.Cutoff;
        voice.Gain = Mathf.Lerp(voice.Gain, voice.Path.Gain, t);
        voice.Cutoff *= Mathf.Pow(voice.Path.Cutoff / voice.Cutoff, t); // Tonhöhen hört man in Verhältnissen
        voice.From = Vector3.Lerp(voice.From, voice.Path.From, t);
        voice.Sounds = voice.Fresh ? voice.Room : Acoustics.Mix(voice.Sounds, voice.Room, t * 0.35f);
        voice.Fresh = false;

        var way = voice.From - ear;
        voice.Object.transform.position = ear + way.normalized * Mathf.Min(Spread, Mathf.Max(0.3f, way.magnitude));
        var clear = Mathf.InverseLerp(Mathf.Log(SoundBaker.DullCutoff), Mathf.Log(SoundMap.OpenAir), Mathf.Log(Mathf.Max(100f, voice.Cutoff)));
        clear *= clear; // die dumpfe Fassung bestimmt den Klang, solange nur wenig Höhen durchkommen
        voice.Bright.volume = Mathf.Clamp01(voice.Volume * voice.Gain * clear);
        voice.Dull.volume = Mathf.Clamp01(voice.Volume * voice.Gain * (1f - clear));
        voice.Reverb.enabled = IsOn;
#if DEV
        if (_noReverb) voice.Reverb.enabled = false;
#endif
        if (!IsOn) return;
        // Je weiter weg, desto mehr Hall im Verhältnis zum Ton. Daran hört man die Entfernung.
        var far = Mathf.Clamp01(voice.Path.Length / 20f);
        voice.Reverb.decayTime = voice.Sounds.Decay;
        voice.Reverb.decayHFRatio = voice.Sounds.Highs;
        voice.Reverb.reverbLevel = Mathf.Min(0f, voice.Sounds.Reverb + 900f * far);
        voice.Reverb.reflectionsLevel = voice.Sounds.Reflections;
        voice.Reverb.reverbDelay = voice.Sounds.Delay;
    }

    private Acoustics AcousticsAt(Vector3 position)
    {
        var tile = SoundMap.TileAt(position);
        var name = tile == 0 ? null : NameOf(tile);
        return Acoustics.Of(name, position, name == null && Physics.Raycast(position, Vector3.up, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore));
    }

    private int _known = -1;

    private string NameOf(int tile)
    {
        var list = GridManager.Instance?.InstantiatedRoomList;
        var count = list?.Count ?? 0;
        if (count != _known)
        {
            _known = count;
            _names.Clear();
            for (var i = 0; i < count; i++)
                if (list[i] != null && RoomSync.TileAt(list[i].transform.position) is var at and > 0) _names[at] = (list[i].name, true);
        }
        return _names.TryGetValue(tile, out var known) ? known.Name : null;
    }

    // ---- Schritte

    /// <summary>step läuft je Doppelschritt von 0 bis 1, bei 0 setzt der linke Fuß auf und bei 0,5 der rechte.</summary>
    public void Walks(int slot, Vector3 feet, float step, float pace, bool quiet)
    {
        var half = step < 0.5f ? 0 : 1;
        var walk = _walks[slot] ??= new Walk();
        if (half == walk.Last) return;
        walk.Last = half;
        if (quiet || pace < 0.35f || !_inEstate) return;
        var volume = pace > 1f ? Mathf.Lerp(StepVolume, RunVolume, pace - 1f) : StepVolume * Mathf.Lerp(0.5f, 1f, pace);
        var clip = StepClip(walk, feet, out var loud);
#if DEV
        var watch = System.Diagnostics.Stopwatch.StartNew();
#endif
        var voice = clip == null ? null : Play(clip, feet + Vector3.up * 0.1f, volume * loud * (0.9f + 0.2f * (float)_random.NextDouble()), 0.96f + 0.08f * (float)_random.NextDouble());
#if DEV
        ++StepsPlayed;
        _log.Detail($"Schritt {StepsPlayed}: {clip?.name}, Boden {loud:0.00}, Tempo {pace:0.00}, Pegel {voice?.Gain:0.000}, Grenze {voice?.Cutoff:0}, {watch.Elapsed.TotalMilliseconds:0.00} ms");
#endif
    }

    /// <summary>Jeder Boden des Spiels kennt seine Schritte: Teppich, Holz, Fliesen, Stein, Gras.</summary>
    private AudioClip StepClip(Walk walk, Vector3 feet, out float volume)
    {
        volume = 1f;
        StepSurface ground = null;
        var nearest = float.MaxValue;
        foreach (var hit in Physics.RaycastAll(feet + Vector3.up * 0.6f, Vector3.down, 1.4f, Physics.AllLayers, QueryTriggerInteraction.Collide))
            if (hit.distance < nearest && hit.transform.GetComponent<StepSurface>() is { } surface && surface.FootstepSound != null) { ground = surface; nearest = hit.distance; }
        if (ground != null && walk.Ground?.Pointer != ground.FootstepSound.Pointer)
        {
            walk.Ground = ground.FootstepSound;
            walk.Next.Clear();
            foreach (var clip in walk.Ground.Sounds) { walk.Next.Add(clip); _baker.Prepare(clip); }
            walk.NextVolume = ground.Volume;
        }
        // Bis die Töne des neuen Bodens fertig sind, klingt es noch wie auf dem alten. Ohne eigenen Boden auch.
        if (walk.Next.Count > 0 && walk.Next.Exists(_baker.IsReady)) { walk.Clips.Clear(); walk.Clips.AddRange(walk.Next); walk.Next.Clear(); walk.Volume = walk.NextVolume; }
        volume = walk.Volume;
        var ready = walk.Clips.FindAll(clip => _baker.IsReady(clip) && (clip != walk.LastClip || walk.Clips.Count == 1));
        if (ready.Count == 0) foreach (var clip in walk.Clips) _baker.Prepare(clip); // der Vorrat wurde geleert
        return ready.Count == 0 ? null : walk.LastClip = ready[_random.Next(ready.Count)];
    }

#if DEV
    private AudioClip _noise;
    private float _reportAt, _reportEnd;
    private Voice _test;
    private readonly List<(AudioSource Source, bool Mute)> _silenced = new();

    /// <summary>Spielt Rauschen an einer Stelle und misst, was am Ohr ankommt.</summary>
    public void Test(Vector3 at, int without = 0)
    {
        if (_noise == null)
        {
            var data = new float[48000 * 2];
            for (var i = 0; i < data.Length; i++) data[i] = (float)(_random.NextDouble() * 2 - 1) * Hiss;
            _noise = AudioClip.Create("Rauschen", data.Length, 1, 48000, false);
            _noise.SetData(data, 0);
            _log.Detail($"Rauschen {_noise.loadType} {_noise.loadState}");
            _noise.hideFlags = HideFlags.DontUnloadUnusedAsset;
        }
        if (_silenced.Count == 0)
            foreach (var source in UnityEngine.Object.FindObjectsOfType<AudioSource>())
                if (source.gameObject.name != "BPMP Ton") { _silenced.Add((source, source.mute)); source.mute = true; }
        _map.Refresh(float.MaxValue, RoomSync.TileAt(_players.Local.Camera.transform.position));
        DevCommands.Volume = Whisper;
        Measure(new float[1024], 0, false); // der erste Aufruf schaltet das Messen ein
        _test = Play(_noise, at, 1f);
        _noReverb = (without & 2) != 0;
        _test.Bright.outputAudioMixerGroup = _test.Dull.outputAudioMixerGroup = (without & 1) != 0 ? null : Mixer();
        _reportAt = Time.realtimeSinceStartup + 0.7f;
        _reportEnd = _reportAt + 0.4f;
    }

    public void TestUpdate()
    {
        if (_test == null || Time.realtimeSinceStartup < _reportAt) return;
        try { Report(); } catch (Exception e) { _log.Detail($"Messung: {e.Message}"); }
        _test = null;
        foreach (var (source, mute) in _silenced) if (source != null) source.mute = mute;
        _silenced.Clear();
        DevCommands.Volume = 0f;
    }

    private bool _noReverb;
    private const float Hiss = 0.004f, Whisper = 0.15f; // zusammen unhörbar, aber noch messbar

    private void Report()
    {
        float left = Level(0), right = Level(1);
        var spectrum = new float[1024];
        Measure(spectrum, left > right ? 0 : 1, true);
        float low = 0f, high = 0f;
        for (var i = 1; i < 1024; i++) if (i * 24000f / 1024f < 1000f) low += spectrum[i] * spectrum[i]; else high += spectrum[i] * spectrum[i];
        var camera = _players.Local.Camera.transform;
        var side = Vector3.SignedAngle(camera.forward, _test.From - camera.position, Vector3.up);
        _log.Detail($"Ton {_test.At.ToString("0.0")}: Pegel {_test.Gain:0.000}, Grenze {_test.Cutoff:0} Hz, aus {_test.From.ToString("0.0")} ({side:0}°), Weg {_test.Path.Length:0.0} m, Hall {_test.Sounds.Decay:0.0} s, am Ohr L {left:0.0000} R {right:0.0000}, Höhenanteil {high / Mathf.Max(1e-30f, low):0.000}, läuft {_test.Bright.isPlaying} bei {_test.Bright.timeSamples}, laut {_test.Bright.volume:0.00}/{_test.Dull.volume:0.00}, gesamt {AudioListener.volume} {AudioListener.pause}, Gruppe {_test.Bright.outputAudioMixerGroup?.name}");
        for (var tile = 1; tile <= 45; tile++) if (NameOf(tile) is { } name) _log.Detail($"{name}: {_map.Describe(tile)}");
    }

    // Das Spiel selbst misst nie, darum fehlen ihm die Aufrufe. In Unity sind sie noch da.
    private struct Span { public IntPtr Start; public int Length; }
    private delegate void OutputCall(ref Span samples, int channel);
    private delegate void SpectrumCall(ref Span samples, int channel, int window);

    private static void Measure(float[] into, int channel, bool spectrum)
    {
        var held = System.Runtime.InteropServices.GCHandle.Alloc(into, System.Runtime.InteropServices.GCHandleType.Pinned);
        var span = new Span { Start = held.AddrOfPinnedObject(), Length = into.Length };
        try
        {
            if (spectrum) Il2CppInterop.Runtime.IL2CPP.ResolveICall<SpectrumCall>("UnityEngine.AudioListener::GetSpectrumDataHelper_Injected")(ref span, channel, 3);
            else Il2CppInterop.Runtime.IL2CPP.ResolveICall<OutputCall>("UnityEngine.AudioListener::GetOutputDataHelper_Injected")(ref span, channel);
        }
        finally { held.Free(); }
    }

    private static float Level(int channel)
    {
        var data = new float[4096];
        Measure(data, channel, false);
        var sum = 0f;
        foreach (var value in data) sum += value * value;
        return Mathf.Sqrt(sum / data.Length) / Whisper / Hiss * 0.5f;
    }

    /// <summary>Spielt Quellen des Spiels in der Nähe einer Stelle, als hätte der Mitspieler dort etwas bedient.</summary>
    public void TestSources(Vector3 at, Action<Transform> localize)
    {
        var done = 0;
        AudioClip clip = null, packed = null;
        foreach (var thing in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<AudioClip>()))
        {
            var one = thing.Cast<AudioClip>();
            if (one.length is < 1f or > 3f || one.name.Contains("BPMP") || one.name.EndsWith(" hell") || one.name.EndsWith(" dumpf")) continue;
            if (one.loadType == AudioClipLoadType.DecompressOnLoad && one.loadState == AudioDataLoadState.Loaded) clip ??= one;
            else if (one.loadType == AudioClipLoadType.CompressedInMemory && one.loadState == AudioDataLoadState.Loaded) packed ??= one;
        }
        foreach (var source in UnityEngine.Object.FindObjectsOfType<AudioSource>())
        {
            if (source.loop || Vector3.Distance(source.transform.position, at) > 7f || source.gameObject.name == "BPMP Ton") continue;
            if (done == 0) localize(source.transform);
            var used = done == 2 ? packed : clip;
            _log.Detail($"Quelle {source.name}: {used?.name}, {used?.length:0.0} s, {used?.loadType}, laut {source.volume:0.00}");
            if (done is 0 or 2) { source.clip = used; source.Play(); }
            else if (done == 1) source.PlayOneShot(used, 0.5f);
            else AudioSource.PlayClipAtPoint(used, source.transform.position, 0.5f);
            if (++done == 4) break;
        }
        _log.Detail($"Quellen {done}");
    }

    public void LogStands()
    {
        foreach (var stand in _stands)
            if (stand.Source != null && (stand.Voice != null || stand.Source.isPlaying))
                _log.Detail($"Vertretung {stand.Source.name}: {stand.Source.clip?.name}, läuft {stand.Source.isPlaying}, stumm {stand.Source.mute}, Pegel {stand.Voice?.Gain:0.000}, Grenze {stand.Voice?.Cutoff:0}");
        _log.Detail($"Vertretungen {_stands.Count}, Stimmen {_voices.Count}");
    }

    public int StepsPlayed;
#endif
}
