namespace SharpAI.Helpers
{
    using System;

    /// <summary>
    /// Output shaping for embedding vectors: shortening to a requested dimension count and base64 encoding.
    /// Stateless and thread-safe.
    /// </summary>
    public static class EmbeddingFormatter
    {
        /// <summary>
        /// Keep the first <paramref name="dimensions"/> values and rescale the result to unit length, the way
        /// Matryoshka-trained embedding models are meant to be shortened. A zero vector is returned unscaled.
        /// </summary>
        /// <param name="vector">Full embedding; must not be null.</param>
        /// <param name="dimensions">Dimensions to keep: at least 1 and at most the vector length.</param>
        /// <returns>A new array of length <paramref name="dimensions"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="vector"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="dimensions"/> is out of range.</exception>
        public static float[] Truncate(float[] vector, int dimensions)
        {
            ArgumentNullException.ThrowIfNull(vector);
            if (dimensions < 1 || dimensions > vector.Length)
                throw new ArgumentOutOfRangeException(nameof(dimensions), "dimensions must be between 1 and " + vector.Length + " for this model.");

            float[] result = new float[dimensions];
            Array.Copy(vector, result, dimensions);
            if (dimensions == vector.Length) return result;

            double sum = 0;
            for (int i = 0; i < result.Length; i++) sum += (double)result[i] * result[i];
            if (sum <= 0) return result;
            float scale = (float)(1.0 / Math.Sqrt(sum));
            for (int i = 0; i < result.Length; i++) result[i] *= scale;
            return result;
        }

        /// <summary>
        /// Encode a vector as base64 of little-endian 32-bit floats, the OpenAI <c>encoding_format: "base64"</c> layout.
        /// </summary>
        /// <param name="vector">Embedding; must not be null.</param>
        /// <returns>Base64 text.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="vector"/> is null.</exception>
        public static string ToBase64(float[] vector)
        {
            ArgumentNullException.ThrowIfNull(vector);
            byte[] bytes = new byte[vector.Length * sizeof(float)];
            for (int i = 0; i < vector.Length; i++)
            {
                int bits = BitConverter.SingleToInt32Bits(vector[i]);
                int offset = i * 4;
                bytes[offset] = (byte)bits;
                bytes[offset + 1] = (byte)(bits >> 8);
                bytes[offset + 2] = (byte)(bits >> 16);
                bytes[offset + 3] = (byte)(bits >> 24);
            }
            return Convert.ToBase64String(bytes);
        }
    }
}
