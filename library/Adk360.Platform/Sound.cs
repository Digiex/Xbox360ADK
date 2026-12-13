// A short sound for a UI: a click, a swish. Read from a WAV file's bytes (16-bit PCM, mono or stereo, any rate: one
// not 48 kHz is resampled once, as it's read), played over whatever else plays, a player's sound included, by
// adkmedia.dll (adk_media_sound, docs/media.md "Sounds"). Up to 8 play at once.
//
// Play doesn't wait: adkmedia.dll is loaded on a thread of its own when the first sound is made (Sound.Preload starts
// that earlier still), and a sound played before it's ready is dropped. Where the DLL is missing, or older than the
// sounds, nothing plays and Sound.Available turns false.
using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Adk360.Platform;

/// <summary>
/// A short sound for a UI, such as a click or a swish, read from a WAV file and played over whatever else plays, a
/// <see cref="MediaPlayer"/>'s sound included. Up to 8 sounds play at once.
/// </summary>
/// <remarks>
/// Sounds are played by adkmedia.dll, which starts loading on a thread of its own when the first sound is made with
/// <see cref="FromWav"/> (<see cref="Preload"/> starts that earlier still); a sound played before it's ready is dropped.
/// Where the DLL is missing, or too old to play sounds, nothing plays and <see cref="Available"/> turns false
/// (docs/media.md, "Sounds").
/// </remarks>
public sealed unsafe class Sound
{
    const int Rate = 48000;
    readonly short[] pcm;
    readonly int channels;

    Sound(short[] pcm, int channels)
    {
        this.pcm = pcm;
        this.channels = channels;
    }

    /// <summary>
    /// The sound's length.
    /// </summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)pcm.Length / channels / Rate);

    /// <summary>
    /// Whether sounds can play: false once a sound couldn't, because adkmedia.dll is missing or too old to play
    /// sounds.
    /// </summary>
    public static bool Available { get; private set; } = true;

    static Task ready;
    static readonly object readyLock = new();

    /// <summary>
    /// Starts loading adkmedia.dll on a thread of its own and returns at once. <see cref="FromWav"/> starts it too, so
    /// this is only needed to load it earlier, as the app starts, when sounds are made just before they play.
    /// </summary>
    public static void Preload() => Ready();

    static Task Ready()
    {
        lock (readyLock)
        {
            ready ??= Task.Run(() =>
            {
                try
                {
                    MediaPlayer.Start();
                    if (volume != 1000)
                        adk_media_sound_volume(volume);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"Sound: no sounds: {e.Message}");
                    Available = false;
                }
            });
            return ready;
        }
    }

    /// <summary>
    /// Reads a sound from a WAV file's bytes: 16-bit PCM, mono or stereo, at any rate (one not 48 kHz is resampled to
    /// 48 kHz here). The first sound made starts loading adkmedia.dll on a thread of its own, as <see cref="Preload"/>
    /// does, so a sound made as the app starts isn't dropped when it first plays.
    /// </summary>
    /// <param name="wav">The whole WAV file.</param>
    /// <exception cref="FormatException">The file isn't a WAV of 16-bit PCM in 1 or 2 channels.</exception>
    public static Sound FromWav(byte[] wav)
    {
        ReadOnlySpan<byte> data = wav;
        if (data.Length < 12 || !data[..4].SequenceEqual("RIFF"u8) || !data.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new FormatException("not a WAV file");
        int format = 0, channels = 0, rate = 0, bits = 0;
        ReadOnlySpan<byte> samples = default;
        for (int at = 12; at + 8 <= data.Length;)
        {
            ReadOnlySpan<byte> id = data.Slice(at, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(at + 4, 4));
            int body = at + 8;
            if (size < 0 || body + size > data.Length)
                size = data.Length - body;
            if (id.SequenceEqual("fmt "u8) && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(body, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(body + 2, 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(body + 4, 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(body + 14, 2));
            }
            else if (id.SequenceEqual("data"u8))
            {
                samples = data.Slice(body, size);
            }
            at = body + size + (size & 1);
        }
        // 0xFFFE, WAVE_FORMAT_EXTENSIBLE, is PCM too as these files go.
        if ((format != 1 && format != 0xFFFE) || bits != 16 || (channels != 1 && channels != 2) || rate <= 0)
            throw new FormatException($"a WAV of format {format}, {bits} bits, {channels} channels: only 16-bit PCM in 1 or 2 channels plays");
        int frames = samples.Length / 2 / channels;
        short[] read = new short[frames * channels];
        for (int i = 0; i < read.Length; i++)
            read[i] = BinaryPrimitives.ReadInt16LittleEndian(samples.Slice(i * 2, 2));
        // Start loading the DLL now, so the first Play isn't dropped while it loads.
        if (Available)
            Ready();
        return new Sound(rate == Rate ? read : Resample(read, channels, rate), channels);
    }

    // Linear interpolation to 48 kHz: enough for a UI's sounds.
    static short[] Resample(short[] from, int channels, int rate)
    {
        int frames = from.Length / channels;
        int outFrames = (int)((long)frames * Rate / rate);
        short[] to = new short[outFrames * channels];
        for (int i = 0; i < outFrames; i++)
        {
            double at = (double)i * rate / Rate;
            int a = (int)at;
            int b = Math.Min(frames - 1, a + 1);
            double t = at - a;
            for (int c = 0; c < channels; c++)
                to[i * channels + c] = (short)Math.Round(from[a * channels + c] * (1 - t) + from[b * channels + c] * t);
        }
        return to;
    }

    /// <summary>
    /// Plays the sound over whatever else plays, and returns at once. Nothing plays while adkmedia.dll is still loading,
    /// or when <see cref="Available"/> is false.
    /// </summary>
    public void Play()
    {
        if (!Available || pcm.Length == 0)
            return;
        Task loading = Ready();
        if (!loading.IsCompleted || !Available)
            return;
        try
        {
            fixed (short* samples = pcm)
                adk_media_sound(samples, pcm.Length / channels, channels);
        }
        catch (Exception e) when (e is EntryPointNotFoundException || e is DllNotFoundException)
        {
            Console.WriteLine($"Sound: adkmedia.dll has no sounds: {e.Message}");
            Available = false;
        }
    }

    static int volume = 1000;

    /// <summary>
    /// The volume of every sound, 0 to 1 (1 by default), apart from a <see cref="MediaPlayer"/>'s.
    /// </summary>
    public static double Volume
    {
        get => volume / 1000.0;
        set
        {
            volume = (int)Math.Round(Math.Clamp(value, 0, 1) * 1000);
            if (Available && Ready().IsCompleted && Available)
            {
                try
                {
                    adk_media_sound_volume(volume);
                }
                catch (EntryPointNotFoundException)
                {
                    Available = false;
                }
            }
        }
    }

    [DllImport("adkmedia.dll", EntryPoint = "#19")] static extern int adk_media_sound(short* pcm, int frames, int channels);
    [DllImport("adkmedia.dll", EntryPoint = "#20")] static extern int adk_media_sound_volume(int perMille);
}
