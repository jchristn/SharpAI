namespace SharpAI.Http.Audio
{
    using System;

    /// <summary>
    /// Reads the playing time of WAV (RIFF PCM and similar), FLAC (STREAMINFO), and MP3 (Xing/Info/VBRI frame counts, or
    /// a constant-bitrate estimate) audio from its headers, without decoding. Stateless and thread-safe.
    /// </summary>
    public static class AudioDuration
    {
        private static readonly int[] _Mpeg1Layer3Kbps = new int[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 };
        private static readonly int[] _Mpeg2Layer3Kbps = new int[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 };
        private static readonly int[] _Mpeg1Rates = new int[] { 44100, 48000, 32000, 0 };

        /// <summary>
        /// Duration in seconds.
        /// </summary>
        /// <param name="data">Encoded audio; null returns null.</param>
        /// <returns>Seconds, or null when the format is unknown or the header is incomplete.</returns>
        public static double? TryGetSeconds(byte[]? data)
        {
            if (data == null || data.Length < 12) return null;
            if (Ascii(data, 0, "RIFF") && Ascii(data, 8, "WAVE")) return Wav(data);
            if (Ascii(data, 0, "fLaC")) return Flac(data);
            return Mp3(data);
        }

        private static double? Wav(byte[] data)
        {
            int position = 12;
            long byteRate = 0;
            while (position + 8 <= data.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(data, position, 4);
                long size = BitConverter.ToUInt32(data, position + 4);
                int body = position + 8;
                if (id == "fmt " && body + 12 <= data.Length)
                {
                    byteRate = BitConverter.ToUInt32(data, body + 8);
                }
                else if (id == "data")
                {
                    if (byteRate <= 0) return null;
                    long available = data.Length - body;
                    if (size == 0xFFFFFFFF || size > available) size = available;
                    return size / (double)byteRate;
                }
                long next = body + size + (size % 2);
                if (next > Int32.MaxValue || next <= position) return null;
                position = (int)next;
            }
            return null;
        }

        private static double? Flac(byte[] data)
        {
            // fLaC, then a metadata block header (1 byte type, 3 bytes length); STREAMINFO is always first.
            if (data.Length < 4 + 4 + 18) return null;
            if ((data[4] & 0x7F) != 0) return null;
            int info = 8;
            int sampleRate = (data[info + 10] << 12) | (data[info + 11] << 4) | (data[info + 12] >> 4);
            long samples = ((long)(data[info + 13] & 0x0F) << 32) | ((long)data[info + 14] << 24) | ((long)data[info + 15] << 16) | ((long)data[info + 16] << 8) | data[info + 17];
            if (sampleRate <= 0 || samples <= 0) return null;
            return samples / (double)sampleRate;
        }

        private static double? Mp3(byte[] data)
        {
            int position = 0;
            if (Ascii(data, 0, "ID3") && data.Length >= 10)
            {
                int tagSize = ((data[6] & 0x7F) << 21) | ((data[7] & 0x7F) << 14) | ((data[8] & 0x7F) << 7) | (data[9] & 0x7F);
                position = 10 + tagSize + ((data[5] & 0x10) != 0 ? 10 : 0);
            }

            // Find the first frame header: 11 sync bits, then a valid version, layer III, bitrate, and sample rate.
            for (int limit = Math.Min(data.Length - 4, position + 65536); position <= limit; position++)
            {
                if (data[position] != 0xFF || (data[position + 1] & 0xE0) != 0xE0) continue;
                int version = (data[position + 1] >> 3) & 0x03;
                int layer = (data[position + 1] >> 1) & 0x03;
                int bitrateIndex = (data[position + 2] >> 4) & 0x0F;
                int rateIndex = (data[position + 2] >> 2) & 0x03;
                if (version == 1 || layer != 1 || bitrateIndex == 0 || bitrateIndex == 15 || rateIndex == 3) continue;

                bool mpeg1 = version == 3;
                int sampleRate = _Mpeg1Rates[rateIndex] / (mpeg1 ? 1 : version == 2 ? 2 : 4);
                int kbps = mpeg1 ? _Mpeg1Layer3Kbps[bitrateIndex] : _Mpeg2Layer3Kbps[bitrateIndex];
                int samplesPerFrame = mpeg1 ? 1152 : 576;
                bool mono = ((data[position + 3] >> 6) & 0x03) == 3;
                int sideInfo = mpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17);

                long? frames = XingFrames(data, position + 4 + sideInfo) ?? VbriFrames(data, position + 4 + 32);
                if (frames.HasValue && frames.Value > 0) return frames.Value * samplesPerFrame / (double)sampleRate;
                if (kbps <= 0) return null;
                return (data.Length - position) * 8.0 / (kbps * 1000.0);
            }
            return null;
        }

        private static long? XingFrames(byte[] data, int offset)
        {
            if (offset + 12 > data.Length) return null;
            if (!Ascii(data, offset, "Xing") && !Ascii(data, offset, "Info")) return null;
            int flags = BigEndian(data, offset + 4);
            if ((flags & 0x01) == 0) return null;
            return (uint)BigEndian(data, offset + 8);
        }

        private static long? VbriFrames(byte[] data, int offset)
        {
            if (offset + 18 > data.Length || !Ascii(data, offset, "VBRI")) return null;
            return (uint)BigEndian(data, offset + 14);
        }

        private static int BigEndian(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }

        private static bool Ascii(byte[] data, int offset, string text)
        {
            if (offset < 0 || offset + text.Length > data.Length) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (data[offset + i] != text[i]) return false;
            }
            return true;
        }
    }
}
