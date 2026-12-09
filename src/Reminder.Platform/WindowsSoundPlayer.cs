using System.Runtime.InteropServices;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;

namespace Reminder.Platform;

/// <summary>
/// Plays short built-in tones (synthesised once as WAV, so there are no sound files to ship) through winmm PlaySound.
/// Volume is applied to the samples on top of the system volume. "silent" plays nothing.
/// </summary>
public sealed class WindowsSoundPlayer : ISoundPlayer
{
    private const uint SND_ASYNC = 0x1, SND_MEMORY = 0x4, SND_NODEFAULT = 0x2, SND_PURGE = 0x40;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    private static extern bool PlaySound(byte[]? data, IntPtr module, uint flags);

    private static readonly Dictionary<(string, int), byte[]> Cache = new();
    private byte[]? _playing; // must stay referenced while an async SND_MEMORY sound plays

    public void Play(string soundId, int volume = 70)
    {
        if (!OperatingSystem.IsWindows() || soundId == Sounds.Silent) return;
        volume = Math.Clamp(volume, 0, 100);
        if (volume == 0) return;
        lock (Cache)
        {
            if (!Cache.TryGetValue((soundId, volume), out var wav)) Cache[(soundId, volume)] = wav = Synthesize(soundId, volume);
            _playing = wav;
            PlaySound(wav, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
    }

    public void Stop()
    {
        if (OperatingSystem.IsWindows()) PlaySound(null, IntPtr.Zero, SND_PURGE);
    }

    internal static byte[] Synthesize(string id, int volume = 70)
    {
        // (frequency Hz, start s, length s, decay rate)
        (double f, double start, double len, double decay)[] notes = id switch
        {
            Sounds.Bell => [(880, 0, 1.4, 3.2), (1760, 0, 1.0, 5.0), (2640, 0, 0.6, 7.0)],
            Sounds.SoftPing => [(1319, 0, 0.9, 6.0), (1976, 0, 0.5, 9.0)],
            Sounds.Digital => [(1568, 0, 0.14, 2.0), (1568, 0.2, 0.14, 2.0), (2093, 0.4, 0.28, 3.0)],
            _ => [(784, 0, 0.45, 5.0), (1175, 0.18, 0.7, 4.0)],
        };
        const int rate = 22050;
        var gain = 0.4 * volume / 100.0;
        var total = notes.Max(n => n.start + n.len);
        var samples = new short[(int)(total * rate)];
        foreach (var (f, start, len, decay) in notes)
        {
            var from = (int)(start * rate);
            var count = (int)(len * rate);
            for (var i = 0; i < count && from + i < samples.Length; i++)
            {
                var t = (double)i / rate;
                var attack = Math.Min(1, t / 0.005);
                var v = Math.Sin(2 * Math.PI * f * t) * Math.Exp(-decay * t) * attack * gain;
                samples[from + i] = (short)Math.Clamp(samples[from + i] + v * short.MaxValue, short.MinValue, short.MaxValue);
            }
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var dataLen = samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }
}
