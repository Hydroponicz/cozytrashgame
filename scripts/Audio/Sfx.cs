using System;
using System.Collections.Generic;
using Godot;

namespace CozyTrash;

public enum Sound
{
    TongClack,   // jaws snapping shut on nothing
    TongGrip,    // jaws closing on an item
    CanCrunch,
    CanClink,
    GlassClink,
    SoftTok,
    PlasticBonk,
    Rustle,
    BagPop,
    Whoosh,
    Coins,
    Purchase,
    Denied,
    Step,
    Chirp,
}

/// <summary>
/// Placeholder sound effects, synthesised at startup so the game has juicy audio
/// before real assets exist. To use a real file instead, put it at
/// res://assets/audio/&lt;sound_name_in_snake_case&gt;.(ogg|wav|mp3), e.g. can_clink.ogg.
/// </summary>
public partial class Sfx : Node
{
    const int Rate = 44100;
    public static Sfx Instance { get; private set; }

    readonly Dictionary<Sound, AudioStream> _streams = new();
    readonly List<AudioStreamPlayer> _players2D = new();
    readonly List<AudioStreamPlayer3D> _players3D = new();
    readonly Random _rand = new(7);
    int _next2D, _next3D;
    AudioStreamPlayer _ambience;
    double _chirpTimer = 4;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        foreach (Sound s in Enum.GetValues(typeof(Sound)))
            _streams[s] = LoadOverride(s) ?? Synth(s);

        for (int i = 0; i < 10; i++)
        {
            var p = new AudioStreamPlayer();
            AddChild(p);
            _players2D.Add(p);
        }
        for (int i = 0; i < 16; i++)
        {
            var p = new AudioStreamPlayer3D { UnitSize = 4f, MaxDistance = 40f };
            AddChild(p);
            _players3D.Add(p);
        }

        _ambience = new AudioStreamPlayer
        {
            Stream = LoadAmbienceOverride() ?? MakeWav(CityHum(6f, 0.6f), true),
            VolumeDb = -14f,
        };
        AddChild(_ambience);
        _ambience.Play();
    }

    public override void _Process(double delta)
    {
        // Distant birds, because cozy.
        _chirpTimer -= delta;
        if (_chirpTimer <= 0)
        {
            _chirpTimer = 5 + _rand.NextDouble() * 10;
            var cam = GetViewport()?.GetCamera3D();
            if (cam != null)
            {
                var off = new Vector3((float)_rand.NextDouble() * 2 - 1, 0.5f, (float)_rand.NextDouble() * 2 - 1).Normalized() * 14f;
                PlayAt(Sound.Chirp, cam.GlobalPosition + off + Vector3.Up * 6, -10f, 0.15f);
            }
        }
    }

    // -------------------------------------------------------------- playback

    public static void Play(Sound s, float volumeDb = 0f, float pitchJitter = 0.06f, float pitch = 1f)
    {
        var self = Instance;
        if (self == null) return;
        var p = self._players2D[self._next2D];
        self._next2D = (self._next2D + 1) % self._players2D.Count;
        p.Stream = self._streams[s];
        p.VolumeDb = volumeDb;
        p.PitchScale = pitch * (1f + ((float)self._rand.NextDouble() * 2f - 1f) * pitchJitter);
        p.Play();
    }

    public static void PlayAt(Sound s, Vector3 position, float volumeDb = 0f, float pitchJitter = 0.08f, float pitch = 1f)
    {
        var self = Instance;
        if (self == null) return;
        var p = self._players3D[self._next3D];
        self._next3D = (self._next3D + 1) % self._players3D.Count;
        p.Stream = self._streams[s];
        p.GlobalPosition = position;
        p.VolumeDb = volumeDb;
        p.PitchScale = pitch * (1f + ((float)self._rand.NextDouble() * 2f - 1f) * pitchJitter);
        p.Play();
    }

    public static Sound ImpactFor(ImpactSound s) => s switch
    {
        ImpactSound.Metal => Sound.CanClink,
        ImpactSound.Glass => Sound.GlassClink,
        ImpactSound.Plastic => Sound.PlasticBonk,
        ImpactSound.Rustle => Sound.Rustle,
        _ => Sound.SoftTok,
    };

    // -------------------------------------------------------------- overrides

    static AudioStream LoadOverride(Sound s)
    {
        string name = ToSnake(s.ToString());
        foreach (var ext in new[] { "ogg", "wav", "mp3" })
        {
            string path = $"res://assets/audio/{name}.{ext}";
            if (ResourceLoader.Exists(path)) return GD.Load<AudioStream>(path);
        }
        return null;
    }

    static AudioStream LoadAmbienceOverride()
    {
        foreach (var ext in new[] { "ogg", "wav", "mp3" })
        {
            string path = $"res://assets/audio/ambience.{ext}";
            if (ResourceLoader.Exists(path)) return GD.Load<AudioStream>(path);
        }
        return null;
    }

    static string ToSnake(string s)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsUpper(s[i]) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(s[i]));
        }
        return sb.ToString();
    }

    // -------------------------------------------------------------- synthesis

    AudioStream Synth(Sound s) => MakeWav(s switch
    {
        Sound.TongClack => Clack(2600f, 0.07f, 1.0f),
        Sound.TongGrip => Clack(1500f, 0.09f, 0.6f),
        Sound.CanCrunch => Crunch(0.18f),
        Sound.CanClink => Bell(new[] { 1850f, 4400f, 6900f }, new[] { 1f, 0.5f, 0.25f }, 0.35f, 22f),
        Sound.GlassClink => Bell(new[] { 2950f, 6300f, 9400f }, new[] { 0.9f, 0.45f, 0.2f }, 0.45f, 14f),
        Sound.SoftTok => Tok(380f, 0.09f),
        Sound.PlasticBonk => Bonk(640f, 0.16f),
        Sound.Rustle => Rustle(0.3f),
        Sound.BagPop => BagPop(),
        Sound.Whoosh => Whoosh(0.28f),
        Sound.Coins => Coins(),
        Sound.Purchase => Arpeggio(new[] { 523f, 659f, 784f, 1047f }, 0.085f),
        Sound.Denied => Arpeggio(new[] { 330f, 262f }, 0.12f),
        Sound.Step => Tok(140f, 0.07f, 0.5f),
        Sound.Chirp => Chirp(),
        _ => new float[100],
    }, false);

    static AudioStreamWav MakeWav(float[] s, bool loop)
    {
        var bytes = new byte[s.Length * 2];
        for (int i = 0; i < s.Length; i++)
        {
            short v = (short)Math.Clamp((int)(s[i] * 32767f), short.MinValue, short.MaxValue);
            bytes[i * 2] = (byte)(v & 0xFF);
            bytes[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        var w = new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = Rate,
            Stereo = false,
            Data = bytes,
        };
        if (loop)
        {
            w.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            w.LoopBegin = 0;
            w.LoopEnd = s.Length;
        }
        return w;
    }

    float Noise() => (float)_rand.NextDouble() * 2f - 1f;

    static float[] Buf(float seconds) => new float[(int)(seconds * Rate)];

    float[] Clack(float freq, float len, float bright)
    {
        var b = Buf(len);
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float env = MathF.Exp(-t * 70f);
            float click = Noise() * MathF.Exp(-t * 900f) * bright;
            b[i] = (MathF.Sin(2 * MathF.PI * freq * t) * 0.5f + MathF.Sin(2 * MathF.PI * freq * 1.62f * t) * 0.25f) * env + click;
            b[i] *= 0.7f;
        }
        return b;
    }

    float[] Crunch(float len)
    {
        var b = Buf(len);
        float lp = 0;
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float env = MathF.Exp(-t * 18f);
            float crackle = _rand.NextDouble() < 0.012 ? Noise() * 2.5f : 0f;
            lp += (Noise() - lp) * 0.35f;
            b[i] = (lp * 0.5f + crackle) * env * 0.6f;
        }
        // metallic ping under the crunch
        var ping = Bell(new[] { 2300f, 5100f }, new[] { 0.3f, 0.15f }, len, 30f);
        for (int i = 0; i < b.Length; i++) b[i] += ping[i];
        return b;
    }

    static float[] Bell(float[] freqs, float[] amps, float len, float decay)
    {
        var b = Buf(len);
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float v = 0;
            for (int k = 0; k < freqs.Length; k++)
                v += MathF.Sin(2 * MathF.PI * freqs[k] * t) * amps[k] * MathF.Exp(-t * decay * (1 + k * 0.6f));
            b[i] = v * 0.45f * MathF.Min(1f, t * 2000f);
        }
        return b;
    }

    float[] Tok(float freq, float len, float noiseAmt = 0.3f)
    {
        var b = Buf(len);
        float lp = 0;
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float env = MathF.Exp(-t * 45f);
            lp += (Noise() - lp) * 0.2f;
            b[i] = (MathF.Sin(2 * MathF.PI * freq * t * (1 - t * 2)) * 0.8f + lp * noiseAmt) * env * 0.7f;
        }
        return b;
    }

    float[] Bonk(float freq, float len)
    {
        var b = Buf(len);
        float phase = 0;
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float f = freq * (1f - t * 1.5f);
            phase += 2 * MathF.PI * f / Rate;
            float env = MathF.Exp(-t * 28f);
            b[i] = (MathF.Sin(phase) + 0.35f * MathF.Sin(phase * 2.03f)) * env * 0.5f + Noise() * MathF.Exp(-t * 300f) * 0.2f;
        }
        return b;
    }

    float[] Rustle(float len)
    {
        var b = Buf(len);
        float hp = 0, prev = 0;
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float n = Noise();
            hp = 0.85f * (hp + n - prev);
            prev = n;
            float env = MathF.Sin(MathF.PI * t / len);
            float flutter = 0.6f + 0.4f * MathF.Sin(t * 90f + MathF.Sin(t * 23f) * 3f);
            b[i] = hp * env * flutter * 0.28f;
        }
        return b;
    }

    float[] BagPop()
    {
        var b = Buf(0.3f);
        var r = Rustle(0.3f);
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float thump = MathF.Sin(2 * MathF.PI * (160f - t * 250f) * t) * MathF.Exp(-t * 22f);
            b[i] = thump * 0.6f + r[i] * 0.8f;
        }
        return b;
    }

    float[] Whoosh(float len)
    {
        var b = Buf(len);
        float lp = 0;
        for (int i = 0; i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float cutoff = 0.05f + 0.3f * MathF.Sin(MathF.PI * t / len);
            lp += (Noise() - lp) * cutoff;
            b[i] = lp * MathF.Sin(MathF.PI * t / len) * 0.5f;
        }
        return b;
    }

    float[] Coins()
    {
        var b = Buf(0.6f);
        float[] starts = { 0f, 0.07f, 0.14f };
        float[] freqs = { 1568f, 2093f, 2637f };
        for (int n = 0; n < 3; n++)
        {
            var bell = Bell(new[] { freqs[n], freqs[n] * 2.4f }, new[] { 0.7f, 0.2f }, 0.45f, 9f);
            int off = (int)(starts[n] * Rate);
            for (int i = 0; i < bell.Length && off + i < b.Length; i++) b[off + i] += bell[i];
        }
        return b;
    }

    static float[] Arpeggio(float[] notes, float step)
    {
        var b = Buf(step * notes.Length + 0.35f);
        for (int n = 0; n < notes.Length; n++)
        {
            int off = (int)(n * step * Rate);
            for (int i = 0; off + i < b.Length; i++)
            {
                float t = i / (float)Rate;
                float env = MathF.Exp(-t * 7f) * MathF.Min(1, t * 500f);
                float tri = 2f / MathF.PI * MathF.Asin(MathF.Sin(2 * MathF.PI * notes[n] * t));
                b[off + i] += tri * env * 0.25f;
            }
        }
        return b;
    }

    float[] Chirp()
    {
        var b = Buf(0.5f);
        int syllables = 2 + _rand.Next(3);
        float baseF = 3200f + (float)_rand.NextDouble() * 1500f;
        float phase = 0;
        for (int s = 0; s < syllables; s++)
        {
            int off = (int)(s * 0.11f * Rate);
            int len = (int)(0.07f * Rate);
            for (int i = 0; i < len && off + i < b.Length; i++)
            {
                float t = i / (float)len;
                float f = baseF * (1.25f - t * 0.5f);
                phase += 2 * MathF.PI * f / Rate;
                b[off + i] += MathF.Sin(phase) * MathF.Sin(MathF.PI * t) * 0.3f;
            }
        }
        return b;
    }

    /// <summary>Soft distant-city bed: filtered noise with gentle swells, seamlessly looped.</summary>
    float[] CityHum(float seconds, float fade)
    {
        int n = (int)(seconds * Rate), m = (int)(fade * Rate);
        var raw = new float[n + m];
        float lp1 = 0, lp2 = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            float t = i / (float)Rate;
            lp1 += (Noise() - lp1) * 0.02f;
            lp2 += (lp1 - lp2) * 0.05f;
            float swell = 0.75f + 0.25f * MathF.Sin(t * 0.9f) * MathF.Sin(t * 0.37f + 1f);
            raw[i] = lp2 * 2.2f * swell;
        }
        var outp = new float[n];
        for (int i = 0; i < n; i++)
        {
            if (i < m)
            {
                float a = i / (float)m;
                outp[i] = raw[i] * a + raw[n + i] * (1 - a);
            }
            else outp[i] = raw[i];
        }
        return outp;
    }
}
