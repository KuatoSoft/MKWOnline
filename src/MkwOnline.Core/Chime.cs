namespace MkwOnline.Core;

/// <summary>
/// Petit carillon de deux notes (mi puis la, au-dessus du do central), créé en mémoire au format WAV.
/// Aucun fichier son à fournir, aucune licence à gérer.
/// </summary>
public static class Chime
{
    private const int SampleRate = 44100;

    public static byte[] Wav()
    {
        var samples = new List<short>();
        AddNote(samples, 659.25, 0.16, 0.0);   // mi
        AddNote(samples, 880.00, 0.42, 0.06);  // la, qui chevauche un peu la première
        var data = samples.SelectMany(s => BitConverter.GetBytes(s)).ToArray();

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + data.Length);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);          // PCM
        w.Write((short)1);          // mono
        w.Write(SampleRate);
        w.Write(SampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(data.Length);
        w.Write(data);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>Note douce : attaque rapide, extinction progressive, une harmonique pour le timbre « cloche ».</summary>
    private static void AddNote(List<short> samples, double freq, double seconds, double overlapSeconds)
    {
        var start = Math.Max(0, samples.Count - (int)(overlapSeconds * SampleRate));
        var count = (int)(seconds * SampleRate);
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)SampleRate;
            var envelope = Math.Min(1, t / 0.008) * Math.Exp(-t * 7);
            var value = (Math.Sin(2 * Math.PI * freq * t) + 0.3 * Math.Sin(4 * Math.PI * freq * t)) * envelope * 0.28;
            var sample = (short)(Math.Clamp(value, -1, 1) * short.MaxValue);
            var index = start + i;
            if (index < samples.Count) samples[index] = (short)Math.Clamp(samples[index] + sample, short.MinValue, short.MaxValue);
            else samples.Add(sample);
        }
    }
}
