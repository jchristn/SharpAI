namespace SharpAI.Http.Files
{
    using System;
    using System.Text.Json.Nodes;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Metadata of an uploaded file, persisted as the JSON sidecar next to its bytes. Treat as immutable once stored.
    /// </summary>
    public sealed class StoredFile
    {
        /// <summary>
        /// File id (<c>file-</c> followed by 32 lowercase hex characters). Never null.
        /// </summary>
        [JsonPropertyName("id")]
        public string Id
        {
            get { return _Id; }
            set { _Id = value ?? String.Empty; }
        }

        /// <summary>
        /// Original file name as sent by the client (display only, never used as a path). Never null.
        /// </summary>
        [JsonPropertyName("filename")]
        public string Filename
        {
            get { return _Filename; }
            set { _Filename = value ?? String.Empty; }
        }

        /// <summary>
        /// Purpose as sent by the client (for example <c>vision</c>, <c>user_data</c>, <c>assistants</c>). Never null.
        /// </summary>
        [JsonPropertyName("purpose")]
        public string Purpose
        {
            get { return _Purpose; }
            set { _Purpose = value ?? String.Empty; }
        }

        /// <summary>
        /// Content type of the upload; <c>application/octet-stream</c> when unknown. Never null.
        /// </summary>
        [JsonPropertyName("content_type")]
        public string ContentType
        {
            get { return _ContentType; }
            set { _ContentType = String.IsNullOrWhiteSpace(value) ? "application/octet-stream" : value; }
        }

        /// <summary>
        /// Size in bytes. Never negative.
        /// </summary>
        [JsonPropertyName("bytes")]
        public long Bytes
        {
            get { return _Bytes; }
            set { _Bytes = Math.Max(0, value); }
        }

        /// <summary>
        /// Upload time, Unix seconds.
        /// </summary>
        [JsonPropertyName("created_at")]
        public long CreatedAt
        {
            get { return _CreatedAt; }
            set { _CreatedAt = value; }
        }

        private string _Id = String.Empty;
        private string _Filename = String.Empty;
        private string _Purpose = String.Empty;
        private string _ContentType = "application/octet-stream";
        private long _Bytes;
        private long _CreatedAt;

        /// <summary>
        /// Create empty metadata.
        /// </summary>
        public StoredFile()
        {
        }

        /// <summary>
        /// Build the OpenAI file object <c>{id, object:"file", bytes, created_at, filename, purpose, status, expires_at}</c>.
        /// </summary>
        /// <returns>The file object.</returns>
        public JsonObject ToFileObject()
        {
            return new JsonObject
            {
                ["id"] = _Id,
                ["object"] = "file",
                ["bytes"] = _Bytes,
                ["created_at"] = _CreatedAt,
                ["filename"] = _Filename,
                ["purpose"] = _Purpose,
                ["status"] = "processed",
                ["status_details"] = null,
                ["expires_at"] = null
            };
        }
    }
}
