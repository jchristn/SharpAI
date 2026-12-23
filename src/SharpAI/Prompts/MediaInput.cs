namespace SharpAI.Prompts
{
    using System;
    using System.Text;

    /// <summary>
    /// One image or audio clip attached to a chat message for a multimodal (MTMD) model. The bytes are the
    /// encoded file (for example a PNG or a WAV), not decoded pixels or samples; the native MTMD helper
    /// decodes them at generation time.
    /// </summary>
    /// <remarks>
    /// Instances are plain data holders and are not synchronized. Do not mutate an instance while a
    /// generation that references it is running.
    /// </remarks>
    public class MediaInput
    {
        #region Public-Members

        /// <summary>
        /// Default MTMD media marker used by llama.cpp (<c>&lt;__media__&gt;</c>). One marker in the rendered
        /// prompt stands for one attached media item, in order.
        /// </summary>
        public const string DefaultMarker = "<__media__>";

        /// <summary>
        /// Encoded media bytes. Never null; must be non-empty when assigned. Defaults to an empty array until
        /// assigned.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when assigned null.</exception>
        /// <exception cref="ArgumentException">Thrown when assigned an empty array.</exception>
        public byte[] Data
        {
            get
            {
                return _Data;
            }
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(Data));
                if (value.Length == 0) throw new ArgumentException("Media data must not be empty.", nameof(Data));
                _Data = value;
            }
        }

        /// <summary>
        /// MIME type of the media, for example <c>image/png</c>, <c>image/jpeg</c>, <c>audio/wav</c>, or
        /// <c>audio/mpeg</c>. May be null, in which case the type is sniffed from the bytes when needed.
        /// </summary>
        public string MediaType
        {
            get
            {
                return _MediaType;
            }
            set
            {
                _MediaType = String.IsNullOrWhiteSpace(value) ? null : value.Trim();
            }
        }

        /// <summary>
        /// Kind of media: <see cref="MediaKindEnum.Image"/> (default) or <see cref="MediaKindEnum.Audio"/>.
        /// </summary>
        public MediaKindEnum Kind
        {
            get
            {
                return _Kind;
            }
            set
            {
                _Kind = value;
            }
        }

        #endregion

        #region Private-Members

        private byte[] _Data = Array.Empty<byte>();
        private string _MediaType = null;
        private MediaKindEnum _Kind = MediaKindEnum.Image;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create an empty media input. Assign <see cref="Data"/> before use.
        /// </summary>
        public MediaInput()
        {
        }

        /// <summary>
        /// Create a media input from raw base64 or a <c>data:&lt;mime&gt;;base64,...</c> URL. The bytes are
        /// sniffed to determine <see cref="Kind"/> and <see cref="MediaType"/>: PNG, JPEG, GIF, WEBP, and BMP
        /// are images; RIFF/WAVE, ID3 or MPEG-frame MP3, FLAC, and OGG are audio.
        /// </summary>
        /// <param name="base64OrDataUrl">Raw base64 text or a base64 data URL. May not be null or empty.
        /// Whitespace inside the base64 payload is ignored.</param>
        /// <param name="mediaTypeHint">Optional declared MIME type. Used as <see cref="MediaType"/> only when
        /// it agrees with the sniffed kind; otherwise the sniffed type wins. May be null.</param>
        /// <returns>A populated media input. Never null.</returns>
        /// <exception cref="FormatException">Thrown when the text is empty, is not valid base64, is a
        /// non-base64 data URL, or decodes to bytes of an unrecognized media type.</exception>
        public static MediaInput FromBase64(string base64OrDataUrl, string mediaTypeHint = null)
        {
            if (String.IsNullOrWhiteSpace(base64OrDataUrl))
                throw new FormatException("Media payload is empty; expected base64 text or a data:<mime>;base64,... URL.");

            string payload = base64OrDataUrl.Trim();
            string declaredType = mediaTypeHint;

            if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = payload.IndexOf(',');
                if (comma < 0)
                    throw new FormatException("Media data URL is malformed: no ',' separates the header from the payload.");

                string header = payload.Substring(5, comma - 5);
                string[] parts = header.Split(';');
                if (!Array.Exists(parts, p => p.Trim().Equals("base64", StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException("Media data URL must be base64-encoded (data:<mime>;base64,...).");

                string mime = parts.Length > 0 ? parts[0].Trim() : null;
                if (!String.IsNullOrEmpty(mime)) declaredType = mime;
                payload = payload.Substring(comma + 1);
            }

            string compact = RemoveWhitespace(payload);
            byte[] data;
            try
            {
                data = Convert.FromBase64String(compact);
            }
            catch (FormatException ex)
            {
                throw new FormatException("Media payload is not valid base64: " + ex.Message, ex);
            }

            return FromBytes(data, declaredType);
        }

        /// <summary>
        /// Create a media input from encoded bytes, sniffing <see cref="Kind"/> and <see cref="MediaType"/>.
        /// </summary>
        /// <param name="data">Encoded media bytes. May not be null or empty.</param>
        /// <param name="mediaTypeHint">Optional declared MIME type. Used as <see cref="MediaType"/> only when
        /// it agrees with the sniffed kind. May be null.</param>
        /// <returns>A populated media input. Never null.</returns>
        /// <exception cref="FormatException">Thrown when the data is empty or of an unrecognized media type.</exception>
        public static MediaInput FromBytes(byte[] data, string mediaTypeHint = null)
        {
            if (data == null || data.Length == 0)
                throw new FormatException("Media payload decoded to zero bytes.");

            string sniffed = SniffMediaType(data);
            if (sniffed == null)
                throw new FormatException(
                    "Unrecognized media type" + (String.IsNullOrWhiteSpace(mediaTypeHint) ? "" : " (declared '" + mediaTypeHint + "')")
                    + ". Supported images: PNG, JPEG, GIF, WEBP, BMP. Supported audio: WAV, MP3, FLAC, OGG.");

            MediaKindEnum kind = sniffed.StartsWith("audio/", StringComparison.Ordinal) ? MediaKindEnum.Audio : MediaKindEnum.Image;
            string mediaType = sniffed;
            if (!String.IsNullOrWhiteSpace(mediaTypeHint))
            {
                string hint = mediaTypeHint.Trim().ToLowerInvariant();
                string prefix = kind == MediaKindEnum.Audio ? "audio/" : "image/";
                if (hint.StartsWith(prefix, StringComparison.Ordinal)) mediaType = hint;
            }

            return new MediaInput
            {
                Data = data,
                MediaType = mediaType,
                Kind = kind
            };
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Identify a media type from its leading magic bytes.
        /// </summary>
        /// <param name="data">Encoded bytes. May be null.</param>
        /// <returns>The MIME type (<c>image/png</c>, <c>image/jpeg</c>, <c>image/gif</c>, <c>image/webp</c>,
        /// <c>image/bmp</c>, <c>audio/wav</c>, <c>audio/mpeg</c>, <c>audio/flac</c>, <c>audio/ogg</c>), or null
        /// when unrecognized.</returns>
        public static string SniffMediaType(byte[] data)
        {
            if (data == null || data.Length < 3) return null;

            if (StartsWith(data, 0, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return "image/jpeg";
            if (StartsWithAscii(data, 0, "GIF87a") || StartsWithAscii(data, 0, "GIF89a")) return "image/gif";
            if (StartsWithAscii(data, 0, "RIFF") && StartsWithAscii(data, 8, "WEBP")) return "image/webp";
            if (StartsWithAscii(data, 0, "RIFF") && StartsWithAscii(data, 8, "WAVE")) return "audio/wav";
            if (data.Length >= 14 && data[0] == 0x42 && data[1] == 0x4D) return "image/bmp";
            if (StartsWithAscii(data, 0, "ID3")) return "audio/mpeg";
            if (StartsWithAscii(data, 0, "fLaC")) return "audio/flac";
            if (StartsWithAscii(data, 0, "OggS")) return "audio/ogg";
            if (IsMpegAudioFrame(data)) return "audio/mpeg";
            return null;
        }

        #endregion

        #region Private-Methods

        private static bool IsMpegAudioFrame(byte[] data)
        {
            // 11-bit frame sync, a non-reserved version, and a non-zero layer (excludes AAC ADTS).
            if (data.Length < 4) return false;
            if (data[0] != 0xFF || (data[1] & 0xE0) != 0xE0) return false;
            int version = (data[1] >> 3) & 0x03;
            int layer = (data[1] >> 1) & 0x03;
            int bitrate = (data[2] >> 4) & 0x0F;
            int sampleRate = (data[2] >> 2) & 0x03;
            return version != 1 && layer != 0 && bitrate != 0x0F && sampleRate != 0x03;
        }

        private static bool StartsWith(byte[] data, int offset, byte[] signature)
        {
            if (data.Length < offset + signature.Length) return false;
            for (int i = 0; i < signature.Length; i++)
            {
                if (data[offset + i] != signature[i]) return false;
            }
            return true;
        }

        private static bool StartsWithAscii(byte[] data, int offset, string signature)
        {
            return StartsWith(data, offset, Encoding.ASCII.GetBytes(signature));
        }

        private static string RemoveWhitespace(string value)
        {
            StringBuilder sb = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if (!Char.IsWhiteSpace(c)) sb.Append(c);
            }
            return sb.ToString();
        }

        #endregion
    }
}
