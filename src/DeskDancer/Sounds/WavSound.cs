using System.Buffers.Binary;

namespace DeskDancer.Sounds;

/// <summary>
/// A SOUND AS IT IS KEPT IN A WAV FILE, read into numbers so that it can be made quieter and
/// cut short before it is handed to the system's player.
/// <para>
/// <see cref="Read"/> takes the bytes of a .wav file and understands the plain kinds: whole
/// numbers of 8, 16, 24 or 32 bits and floating point of 32 or 64 bits, mono or stereo, with
/// the ordinary header or the longer one newer programs write (WAVE_FORMAT_EXTENSIBLE). A
/// file that is something else (compressed, more than two channels, cut off before its
/// samples) reads as null: the app then hands the file over as it is.
/// </para>
/// <para>
/// <see cref="Write"/> gives the bytes of a 16-bit .wav file every player takes: the sound at
/// a volume (see <see cref="Gain"/>), and no longer than <see cref="MostSeconds"/>, with the
/// last moment faded out when it was cut. (A 16-bit file at full volume comes out as it went in.)
/// </para>
/// </summary>
public sealed class WavSound
{
    /// <summary>The longest a sound is played for, in seconds, and how long the end of one that was cut fades out for.</summary>
    public const double MostSeconds = 30, FadeSeconds = 0.25;

    /// <summary>How many samples a second, and how many channels (1 or 2).</summary>
    public int Rate { get; }
    public int Channels { get; }
    /// <summary>The samples, from -1 to 1, a channel after the other for each moment.</summary>
    public float[] Samples { get; }

    public WavSound(int rate, int channels, float[] samples)
    {
        Rate = rate;
        Channels = channels;
        Samples = samples;
    }

    /// <summary>How many moments it has (samples, counting both channels of a stereo sound as one).</summary>
    public int Frames => Samples.Length / Channels;

    /// <summary>How long it is, in seconds.</summary>
    public double Seconds => Frames / (double)Rate;

    /// <summary>
    /// How much the samples are multiplied by at a volume from 0 to 100: the square of it (a
    /// half at 71, a quarter at 50), since the ear hears twice as loud for far more than twice
    /// the numbers, and a list that went up evenly in numbers would do all its work at the bottom.
    /// </summary>
    public static double Gain(int volume)
    {
        double part = Math.Clamp(volume, 0, 100) / 100.0;
        return part * part;
    }

    /// <summary>True if the bytes start as a .wav file does, whatever is in it.</summary>
    public static bool LooksLikeWav(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WAVE"u8);

    /// <summary>Reads the bytes of a .wav file, or returns null if it is not one this understands.</summary>
    public static WavSound? Read(byte[] bytes)
    {
        var all = bytes.AsSpan();
        if (!LooksLikeWav(all)) return null;
        int format = 0, channels = 0, rate = 0, bits = 0, align = 0;
        bool described = false;
        // The file is a row of pieces, each with a name of four letters and its length.
        for (int at = 12; at + 8 <= all.Length;)
        {
            var name = all.Slice(at, 4);
            long length = BinaryPrimitives.ReadUInt32LittleEndian(all.Slice(at + 4, 4));
            int start = at + 8;
            if (name.SequenceEqual("fmt "u8))
            {
                if (length < 16 || start + 16 > all.Length) return null;
                var fmt = all.Slice(start, (int)Math.Min(length, all.Length - start));
                format = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
                rate = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]), int.MaxValue);
                align = BinaryPrimitives.ReadUInt16LittleEndian(fmt[12..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
                // (The longer header says what the numbers really are a little further on.)
                if (format == 0xFFFE && fmt.Length >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(fmt[24..]);
                described = true;
            }
            else if (name.SequenceEqual("data"u8))
            {
                if (!described) return null;
                // (A program that wrote the file as it went may have left the length at nothing, or at "who knows".)
                long there = all.Length - start;
                if (length == 0 || length > there) length = there;
                return FromData(all.Slice(start, (int)length), format, channels, rate, bits, align);
            }
            // (Each piece starts on an even byte.)
            long next = start + length + (length & 1);
            if (next <= at || next > all.Length) break;
            at = (int)next;
        }
        return null;
    }

    static WavSound? FromData(ReadOnlySpan<byte> data, int format, int channels, int rate, int bits, int align)
    {
        if (channels is not (1 or 2) || rate < 1000 || rate > 384000) return null;
        bool whole = format == 1 && bits is 8 or 16 or 24 or 32, floating = format == 3 && bits is 32 or 64;
        if (!whole && !floating) return null;
        int width = bits / 8;
        if (align != width * channels) return null;
        int count = data.Length / width / channels * channels;
        if (count == 0) return null;
        var samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            var one = data.Slice(i * width, width);
            double value = (format, bits) switch
            {
                (1, 8) => (one[0] - 128) / 128.0,
                (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(one) / 32768.0,
                (1, 24) => ((one[0] | one[1] << 8 | (sbyte)one[2] << 16)) / 8388608.0,
                (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(one) / 2147483648.0,
                (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(one),
                _ => BinaryPrimitives.ReadDoubleLittleEndian(one),
            };
            samples[i] = double.IsFinite(value) ? (float)Math.Clamp(value, -1.0, 1.0) : 0f;
        }
        return new WavSound(rate, channels, samples);
    }

    /// <summary>
    /// The sound as the bytes of a 16-bit .wav file, at <paramref name="volume"/> (0 to 100,
    /// see <see cref="Gain"/>) and no longer than <see cref="MostSeconds"/>.
    /// </summary>
    public byte[] Write(int volume)
    {
        double gain = Gain(volume);
        int frames = Frames, most = (int)Math.Min(int.MaxValue / 4, (long)(MostSeconds * Rate));
        bool cut = frames > most;
        if (cut) frames = most;
        int fade = cut ? Math.Min(frames, (int)(FadeSeconds * Rate)) : 0;
        int count = frames * Channels, bytes = count * 2;
        var file = new byte[44 + bytes];
        var span = file.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + bytes));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)Rate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(Rate * Channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(Channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)bytes);
        for (int i = 0; i < count; i++)
        {
            int frame = i / Channels;
            double level = gain * (frame >= frames - fade ? (frames - 1 - frame) / (double)fade : 1.0);
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * 2)..], (short)Math.Clamp(Math.Round(Samples[i] * level * 32768.0), -32768, 32767));
        }
        return file;
    }
}
