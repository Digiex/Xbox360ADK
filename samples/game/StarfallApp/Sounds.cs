// The game's sounds, made in code as the app starts: a few sine tones and some noise, each with an envelope, written as
// WAV files in memory and read by Sound.FromWav. No sound files ship with the sample. adkmedia.dll plays them
// (Adk360Media in the project); without it they're silent and the game goes on.
using System;
using System.IO;
using Adk360.Platform;

namespace StarfallApp;

static class Sounds
{
    const int Rate = 48000;

    /// <summary>A star caught: two quick notes up, higher with the multiplier.</summary>
    public static readonly Sound[] Catch = new Sound[5];
    public static readonly Sound Hit, Shield, Shielded, Start, Over;

    static Sounds()
    {
        for (int i = 0; i < Catch.Length; i++)
        {
            double f = 880 * Math.Pow(2, i * 2 / 12.0);
            Catch[i] = Make(Tones((f, 0.05, 0.25), (f * 1.5, 0.11, 0.25)));
        }
        Hit = Make(Thump(0.35));
        Shield = Make(Tones((523, 0.08, 0.2), (659, 0.08, 0.2), (784, 0.08, 0.2), (1047, 0.2, 0.2)));
        Shielded = Make(Tones((1200, 0.04, 0.2), (600, 0.16, 0.2)));
        Start = Make(Tones((392, 0.09, 0.22), (523, 0.09, 0.22), (659, 0.09, 0.22), (784, 0.24, 0.22)));
        Over = Make(Tones((523, 0.18, 0.24), (415, 0.18, 0.24), (330, 0.18, 0.24), (262, 0.5, 0.24)));
    }

    /// <summary>Starts loading adkmedia.dll, so the first sound isn't dropped.</summary>
    public static void Preload() => Sound.Preload();

    // Notes one after the other: each a sine with a click-free start and a falling end.
    static float[] Tones(params (double Hz, double Seconds, double Volume)[] notes)
    {
        int total = 0;
        foreach (var n in notes)
            total += (int)(n.Seconds * Rate);
        var samples = new float[total];
        int at = 0;
        foreach (var (hz, seconds, volume) in notes)
        {
            int count = (int)(seconds * Rate);
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate;
                double attack = Math.Min(1, i / (Rate * 0.004));
                double decay = Math.Exp(-t * 5 / seconds);
                // A little of the octave above makes it a chime rather than a beep.
                double wave = Math.Sin(2 * Math.PI * hz * t) + 0.3 * Math.Sin(4 * Math.PI * hz * t);
                samples[at + i] = (float)(wave * volume * attack * decay);
            }
            at += count;
        }
        return samples;
    }

    // A low thud: a falling sine under noise that fades.
    static float[] Thump(double seconds)
    {
        var random = new Random(7);
        int count = (int)(seconds * Rate);
        var samples = new float[count];
        double phase = 0, smooth = 0;
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / Rate;
            double hz = 140 * Math.Exp(-t * 6) + 40;
            phase += 2 * Math.PI * hz / Rate;
            smooth += (random.NextDouble() * 2 - 1 - smooth) * 0.15;
            double fade = Math.Exp(-t * 9);
            samples[i] = (float)((Math.Sin(phase) * 0.6 + smooth * 0.5) * fade * 0.7);
        }
        return samples;
    }

    // 16-bit mono PCM in a WAV file's bytes.
    static Sound Make(float[] samples)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + samples.Length * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(samples.Length * 2);
        foreach (float s in samples)
            w.Write((short)Math.Round(Math.Clamp(s, -1, 1) * 32000));
        w.Flush();
        return Sound.FromWav(stream.ToArray());
    }
}
