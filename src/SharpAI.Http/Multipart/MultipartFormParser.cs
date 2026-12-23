namespace SharpAI.Http.Multipart
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    /// <summary>
    /// Bounded parser for <c>multipart/form-data</c> (RFC 7578): reads the boundary (quoted or not) from the
    /// <c>Content-Type</c>, splits parts on CRLF-delimited boundaries, reads each part's <c>Content-Disposition</c>
    /// (<c>name</c>, <c>filename</c>, and RFC 5987 <c>filename*</c>) and <c>Content-Type</c>, and keeps part bodies as raw
    /// bytes so binary uploads survive. Bodies, part counts, and header sizes are limited. Stateless and thread-safe.
    /// </summary>
    public static class MultipartFormParser
    {
        /// <summary>
        /// Maximum number of parts accepted.
        /// </summary>
        public const int MaxParts = 256;

        /// <summary>
        /// Maximum size of one part's header block in bytes.
        /// </summary>
        public const int MaxHeaderBytes = 16384;

        /// <summary>
        /// True when a content type is <c>multipart/form-data</c>.
        /// </summary>
        /// <param name="contentType">Content type; null returns false.</param>
        /// <returns>True for multipart form data.</returns>
        public static bool IsMultipart(string? contentType)
        {
            return contentType != null && contentType.TrimStart().StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Parse a body.
        /// </summary>
        /// <param name="body">Raw body; must not be null.</param>
        /// <param name="contentType">The request <c>Content-Type</c>, which carries the boundary.</param>
        /// <param name="maxBytes">Largest accepted body in bytes; must be positive.</param>
        /// <returns>The form.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="body"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxBytes"/> is not positive.</exception>
        /// <exception cref="MultipartTooLargeException">Thrown when the body exceeds <paramref name="maxBytes"/>.</exception>
        /// <exception cref="FormatException">Thrown when the content type has no boundary or the body is malformed.</exception>
        public static MultipartForm Parse(byte[] body, string? contentType, long maxBytes)
        {
            ArgumentNullException.ThrowIfNull(body);
            if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
            if (body.LongLength > maxBytes) throw new MultipartTooLargeException(maxBytes);
            if (!IsMultipart(contentType)) throw new FormatException("The request must be multipart/form-data.");
            string boundary = GetBoundary(contentType!);

            byte[] delimiter = Encoding.ASCII.GetBytes("--" + boundary);
            byte[] separator = Encoding.ASCII.GetBytes("\r\n--" + boundary);
            int position = IndexOf(body, delimiter, 0);
            if (position < 0) throw new FormatException("The multipart body does not contain its boundary.");
            position += delimiter.Length;

            MultipartForm form = new MultipartForm();
            while (true)
            {
                if (position + 1 < body.Length && body[position] == '-' && body[position + 1] == '-') return form;
                position = SkipLinearWhitespace(body, position);
                if (position + 1 >= body.Length || body[position] != '\r' || body[position + 1] != '\n')
                    throw new FormatException("A multipart boundary must be followed by CRLF.");
                position += 2;

                int headerEnd = IndexOf(body, new byte[] { 13, 10, 13, 10 }, position);
                int blankLine = position + 1 < body.Length && body[position] == '\r' && body[position + 1] == '\n' ? position : -1;
                int headersLength;
                int dataStart;
                if (blankLine == position)
                {
                    headersLength = 0;
                    dataStart = position + 2;
                }
                else
                {
                    if (headerEnd < 0) throw new FormatException("A multipart part has no header terminator.");
                    headersLength = headerEnd - position;
                    dataStart = headerEnd + 4;
                }
                if (headersLength > MaxHeaderBytes) throw new FormatException("A multipart part header exceeds " + MaxHeaderBytes + " bytes.");

                int dataEnd = IndexOf(body, separator, dataStart);
                if (dataEnd < 0) throw new FormatException("The multipart body ends without a closing boundary.");

                MultipartPart part = ParseHeaders(Encoding.UTF8.GetString(body, position, headersLength));
                byte[] data = new byte[dataEnd - dataStart];
                Buffer.BlockCopy(body, dataStart, data, 0, data.Length);
                part.Data = data;
                form.Parts.Add(part);
                if (form.Parts.Count > MaxParts) throw new FormatException("The multipart body has more than " + MaxParts + " parts.");
                position = dataEnd + separator.Length;
            }
        }

        /// <summary>
        /// Read the boundary parameter of a multipart content type.
        /// </summary>
        /// <param name="contentType">Content type; must not be null.</param>
        /// <returns>The boundary.</returns>
        /// <exception cref="FormatException">Thrown when the boundary is missing or longer than 70 characters.</exception>
        public static string GetBoundary(string contentType)
        {
            ArgumentNullException.ThrowIfNull(contentType);
            foreach (string parameter in SplitParameters(contentType))
            {
                int equals = parameter.IndexOf('=');
                if (equals < 0) continue;
                if (!String.Equals(parameter.Substring(0, equals).Trim(), "boundary", StringComparison.OrdinalIgnoreCase)) continue;
                string value = Unquote(parameter.Substring(equals + 1).Trim());
                if (value.Length == 0 || value.Length > 70) throw new FormatException("The multipart boundary must be 1 to 70 characters.");
                return value;
            }
            throw new FormatException("The multipart/form-data content type has no boundary parameter.");
        }

        private static MultipartPart ParseHeaders(string headers)
        {
            MultipartPart part = new MultipartPart();
            bool disposition = false;
            string? plainName = null;
            string? extendedName = null;
            foreach (string rawLine in headers.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = rawLine.IndexOf(':');
                if (colon <= 0) continue;
                string name = rawLine.Substring(0, colon).Trim();
                string value = rawLine.Substring(colon + 1).Trim();
                if (String.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    part.ContentType = value.Length == 0 ? null : value;
                    continue;
                }
                if (!String.Equals(name, "Content-Disposition", StringComparison.OrdinalIgnoreCase)) continue;
                disposition = true;
                foreach (string parameter in SplitParameters(value))
                {
                    int equals = parameter.IndexOf('=');
                    if (equals < 0) continue;
                    string key = parameter.Substring(0, equals).Trim().ToLowerInvariant();
                    string raw = parameter.Substring(equals + 1).Trim();
                    if (key == "name") part.Name = Unquote(raw);
                    else if (key == "filename") plainName = Unquote(raw);
                    else if (key == "filename*") extendedName = DecodeExtended(raw);
                }
            }
            if (!disposition) throw new FormatException("A multipart part has no Content-Disposition header.");
            part.FileName = extendedName ?? plainName;
            return part;
        }

        // Split on ';' outside quoted strings; the first segment (the media type or disposition type) is included.
        private static List<string> SplitParameters(string value)
        {
            List<string> result = new List<string>();
            StringBuilder current = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (quoted && c == '\\' && i + 1 < value.Length)
                {
                    current.Append(c).Append(value[i + 1]);
                    i++;
                    continue;
                }
                if (c == '"') quoted = !quoted;
                if (c == ';' && !quoted)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    continue;
                }
                current.Append(c);
            }
            result.Add(current.ToString());
            return result;
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            {
                StringBuilder builder = new StringBuilder();
                for (int i = 1; i < value.Length - 1; i++)
                {
                    if (value[i] == '\\' && i + 1 < value.Length - 1) i++;
                    builder.Append(value[i]);
                }
                return builder.ToString();
            }
            return value;
        }

        // RFC 5987: charset'language'percent-encoded-value. Only UTF-8 and ISO-8859-1 are decoded.
        private static string? DecodeExtended(string value)
        {
            int first = value.IndexOf('\'');
            int second = first < 0 ? -1 : value.IndexOf('\'', first + 1);
            if (second < 0) return null;
            string charset = value.Substring(0, first);
            string encoded = value.Substring(second + 1);
            Encoding encoding;
            if (String.Equals(charset, "UTF-8", StringComparison.OrdinalIgnoreCase)) encoding = Encoding.UTF8;
            else if (String.Equals(charset, "ISO-8859-1", StringComparison.OrdinalIgnoreCase)) encoding = Encoding.Latin1;
            else return null;

            List<byte> bytes = new List<byte>();
            for (int i = 0; i < encoded.Length; i++)
            {
                if (encoded[i] == '%' && i + 2 < encoded.Length && IsHex(encoded[i + 1]) && IsHex(encoded[i + 2]))
                {
                    bytes.Add(Convert.ToByte(encoded.Substring(i + 1, 2), 16));
                    i += 2;
                    continue;
                }
                bytes.AddRange(encoding.GetBytes(encoded[i].ToString()));
            }
            return encoding.GetString(bytes.ToArray());
        }

        private static bool IsHex(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        private static int SkipLinearWhitespace(byte[] body, int position)
        {
            while (position < body.Length && (body[position] == ' ' || body[position] == '\t')) position++;
            return position;
        }

        private static int IndexOf(byte[] haystack, byte[] needle, int start)
        {
            if (needle.Length == 0) return start;
            int last = haystack.Length - needle.Length;
            byte first = needle[0];
            for (int i = Math.Max(0, start); i <= last; i++)
            {
                if (haystack[i] != first) continue;
                int j = 1;
                while (j < needle.Length && haystack[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }
    }
}
