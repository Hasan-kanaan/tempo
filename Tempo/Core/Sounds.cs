using System;
using System.IO;
using System.Media;

namespace Tempo.Core
{
    /// <summary>Short generated blips: rising when a macro turns on, falling when it turns off.</summary>
    public static class Sounds
    {
        private static readonly byte[] OnWav = Make(new[] { 660.0, 990.0 });
        private static readonly byte[] OffWav = Make(new[] { 990.0, 560.0 });
        private static readonly byte[] PanicWav = Make(new[] { 440.0, 330.0, 220.0 });
        private static readonly byte[] AlarmWav = Make(new[] { 784.0, 988.0, 1175.0, 0, 784.0, 988.0, 1175.0, 0, 784.0, 988.0, 1175.0 }, 0.11);

        public static bool Enabled { get; set; } = true;

        public static void On() => Play(OnWav);
        public static void Off() => Play(OffWav);
        public static void Panic() => Play(PanicWav);

        /// <summary>Timer alert. Plays even when the on/off blips are turned off.</summary>
        public static void Alarm() => Play(AlarmWav, true);

        private static void Play(byte[] wav, bool always = false)
        {
            if (!Enabled && !always) return;
            try
            {
                var p = new SoundPlayer(new MemoryStream(wav));
                p.Play(); // async
            }
            catch { }
        }

        private static byte[] Make(double[] tones, double toneSec = 0.065)
        {
            const int rate = 44100;
            int perTone = (int)(rate * toneSec);
            int samples = perTone * tones.Length;
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write("RIFF"u8.ToArray()); w.Write(36 + samples * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(samples * 2);
            double phase = 0;
            for (int t = 0; t < tones.Length; t++)
            {
                for (int i = 0; i < perTone; i++)
                {
                    phase += 2 * Math.PI * tones[t] / rate;
                    // soft attack/release envelope to avoid clicks
                    double env = Math.Min(1.0, Math.Min(i / 300.0, (perTone - i) / 600.0));
                    double v = tones[t] == 0 ? 0 : Math.Sin(phase) * 0.22 * env;
                    w.Write((short)(v * short.MaxValue));
                }
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
