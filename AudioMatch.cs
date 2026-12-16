using System.Numerics;
using System.Runtime.InteropServices;

namespace Mp3Converter;

// Compare local 8 kHz mono PCM. Look for the same time offset across three
// parts of the preview, so a common intro alone cannot qualify a recording.
internal static class AudioMatch
{
    const int Size = 1024, Hop = 160, Bands = 48;
    internal const int MinimumFeatures = 350 * Bands;
    static readonly double[] Window = Enumerable.Range(0, Size)
        .Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / (Size - 1))).ToArray();
    static readonly Complex[] Roots = Enumerable.Range(0, Size / 2)
        .Select(i => Complex.FromPolarCoordinates(1, -2 * Math.PI * i / Size)).ToArray();

    static void Transform(Complex[] x)
    {
        // In-place radix-2 FFT with bit-reversed input.
        for (int i = 1, j = 0; i < Size; i++)
        {
            int bit = Size / 2;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j |= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (int half = 1; half < Size; half *= 2)
            for (int start = 0; start < Size; start += 2 * half)
                for (int i = 0; i < half; i++)
                {
                    int k = start + i;
                    var odd = x[k + half] * Roots[i * (Size / (2 * half))];
                    x[k + half] = x[k] - odd;
                    x[k] += odd;
                }
    }

    internal static float[] Features(byte[] pcm, CancellationToken token)
    {
        var samples = MemoryMarshal.Cast<byte, float>(pcm);
        if (samples.Length < Size) return [];
        int frames = 1 + (samples.Length - Size) / Hop;
        var features = new float[frames * Bands];
        var average = new double[Bands];
        var spectrum = new Complex[Size];
        for (int frame = 0; frame < frames; frame++)
        {
            if (frame % 50 == 0) token.ThrowIfCancellationRequested();
            for (int i = 0; i < Size; i++)
                spectrum[i] = samples[frame * Hop + i] * Window[i];
            Transform(spectrum);
            for (int band = 0; band < Bands; band++)
            {
                double energy = 0;
                for (int i = 0; i < 8; i++)
                {
                    var bin = spectrum[3 + 8 * band + i];
                    energy += bin.Real * bin.Real + bin.Imaginary * bin.Imaginary;
                }
                float value = (float)Math.Log(energy + 1e-6);
                features[frame * Bands + band] = value;
                average[band] += value;
            }
        }

        // Remove long-term EQ and frame loudness before computing cosine similarity.
        for (int i = 0; i < features.Length; i += Bands)
        {
            float mean = 0, power = 0;
            for (int b = 0; b < Bands; b++)
            {
                features[i + b] -= (float)(average[b] / frames);
                mean += features[i + b] / Bands;
            }
            for (int b = 0; b < Bands; b++)
            {
                features[i + b] -= mean;
                power += features[i + b] * features[i + b];
            }
            float scale = power < .1f ? 0 : 1 / MathF.Sqrt(power);
            for (int b = 0; b < Bands; b++) features[i + b] *= scale;
        }
        return features;
    }

    internal static bool Matches(float[] preview, float[] video, CancellationToken token)
    {
        int frames = preview.Length / Bands;
        if (preview.Length < MinimumFeatures || video.Length < preview.Length) return false;
        int length = Math.Min(200, (frames - 50) / 3);
        int[] starts = [25, (frames - length) / 2, frames - length - 25];
        for (int offset = 0; offset <= (video.Length - preview.Length) / Bands; offset++)
        {
            if (offset % 100 == 0) token.ThrowIfCancellationRequested();
            bool aligned = true;
            foreach (int start in starts)
            {
                float score = 0;
                for (int frame = start; frame < start + length; frame += 4)
                {
                    int a = frame * Bands, b = (frame + offset) * Bands;
                    for (int i = 0; i < Bands; i += Vector<float>.Count)
                        score += Vector.Dot(new Vector<float>(preview, a + i), new Vector<float>(video, b + i));
                }
                if (score < .67f * ((length + 3) / 4)) { aligned = false; break; }
            }
            if (aligned) return true;
        }
        return false;
    }
}
