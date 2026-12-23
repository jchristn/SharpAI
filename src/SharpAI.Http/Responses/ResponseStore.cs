namespace SharpAI.Http.Responses
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    /// <summary>
    /// Bounded in-memory store for Responses API objects (<c>store: true</c>), keyed by caller scope and id so one scope
    /// can never read another's responses. Least-recently-used entries are evicted beyond <see cref="MaxEntries"/> or
    /// <see cref="MaxTotalBytes"/>, and entries expire after <see cref="TimeToLive"/>. Contents are lost on restart.
    /// Thread-safe: all members may be called concurrently.
    /// </summary>
    public sealed class ResponseStore
    {
        #region Public-Members

        /// <summary>
        /// Maximum number of stored responses across all scopes. Minimum 1; default 1000.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when below 1.</exception>
        public int MaxEntries
        {
            get { return Volatile.Read(ref _MaxEntries); }
            set
            {
                if (value < 1) throw new ArgumentOutOfRangeException(nameof(MaxEntries), "MaxEntries must be at least 1.");
                Volatile.Write(ref _MaxEntries, value);
                lock (_Lock) Trim();
            }
        }

        /// <summary>
        /// Maximum approximate total size of stored entries in bytes. Minimum 1 MiB; default 256 MiB. Large inline images
        /// count toward this budget, so it bounds memory more tightly than <see cref="MaxEntries"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when below 1 MiB.</exception>
        public long MaxTotalBytes
        {
            get { return Interlocked.Read(ref _MaxTotalBytes); }
            set
            {
                if (value < 1048576) throw new ArgumentOutOfRangeException(nameof(MaxTotalBytes), "MaxTotalBytes must be at least 1 MiB.");
                Interlocked.Exchange(ref _MaxTotalBytes, value);
                lock (_Lock) Trim();
            }
        }

        /// <summary>
        /// How long a response is kept after it was stored. Minimum 1 second; default 24 hours.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when below 1 second.</exception>
        public TimeSpan TimeToLive
        {
            get { lock (_Lock) return _TimeToLive; }
            set
            {
                if (value < TimeSpan.FromSeconds(1)) throw new ArgumentOutOfRangeException(nameof(TimeToLive), "TimeToLive must be at least one second.");
                lock (_Lock) _TimeToLive = value;
            }
        }

        /// <summary>
        /// Clock used for expiry. Never null; defaults to <see cref="DateTime.UtcNow"/>. Replace in tests.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public Func<DateTime> Clock
        {
            get { lock (_Lock) return _Clock; }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                lock (_Lock) _Clock = value;
            }
        }

        /// <summary>
        /// Number of live entries.
        /// </summary>
        public int Count
        {
            get
            {
                lock (_Lock)
                {
                    RemoveExpired();
                    return _Entries.Count;
                }
            }
        }

        #endregion

        #region Private-Members

        private readonly object _Lock = new object();
        private readonly Dictionary<string, LinkedListNode<StoredResponse>> _Entries = new Dictionary<string, LinkedListNode<StoredResponse>>(StringComparer.Ordinal);
        private readonly LinkedList<StoredResponse> _Order = new LinkedList<StoredResponse>();
        private int _MaxEntries = 1000;
        private long _MaxTotalBytes = 268435456;
        private long _TotalBytes;
        private TimeSpan _TimeToLive = TimeSpan.FromHours(24);
        private Func<DateTime> _Clock = () => DateTime.UtcNow;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Create an empty store with default limits.
        /// </summary>
        public ResponseStore()
        {
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Store or replace a response. A private copy is kept; <see cref="StoredResponse.CreatedUtc"/> is set to now.
        /// </summary>
        /// <param name="entry">Entry; must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="entry"/> is null.</exception>
        public void Put(StoredResponse entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            StoredResponse copy = entry.Clone();
            copy.ApproximateBytes = 2L * (copy.Response.ToJsonString().Length + copy.InputItems.ToJsonString().Length + copy.ContextItems.ToJsonString().Length);
            lock (_Lock)
            {
                copy.CreatedUtc = _Clock();
                string key = Key(copy.Scope, copy.Id);
                if (_Entries.TryGetValue(key, out LinkedListNode<StoredResponse>? existing)) RemoveNode(key, existing);
                LinkedListNode<StoredResponse> node = _Order.AddFirst(copy);
                _Entries[key] = node;
                _TotalBytes += copy.ApproximateBytes;
                RemoveExpired();
                Trim();
            }
        }

        /// <summary>
        /// Read a response and mark it recently used.
        /// </summary>
        /// <param name="scope">Caller scope; null is treated as empty.</param>
        /// <param name="id">Response id; null returns null.</param>
        /// <returns>A copy of the entry, or null when unknown, expired, or in another scope.</returns>
        public StoredResponse? Get(string? scope, string? id)
        {
            if (String.IsNullOrEmpty(id)) return null;
            lock (_Lock)
            {
                RemoveExpired();
                string key = Key(scope ?? String.Empty, id);
                if (!_Entries.TryGetValue(key, out LinkedListNode<StoredResponse>? node)) return null;
                _Order.Remove(node);
                _Order.AddFirst(node);
                return node.Value.Clone();
            }
        }

        /// <summary>
        /// Delete a response.
        /// </summary>
        /// <param name="scope">Caller scope; null is treated as empty.</param>
        /// <param name="id">Response id.</param>
        /// <returns>True when an entry was removed.</returns>
        public bool Delete(string? scope, string? id)
        {
            if (String.IsNullOrEmpty(id)) return false;
            lock (_Lock)
            {
                RemoveExpired();
                string key = Key(scope ?? String.Empty, id);
                if (!_Entries.TryGetValue(key, out LinkedListNode<StoredResponse>? node)) return false;
                RemoveNode(key, node);
                return true;
            }
        }

        /// <summary>
        /// Remove every entry.
        /// </summary>
        public void Clear()
        {
            lock (_Lock)
            {
                _Entries.Clear();
                _Order.Clear();
                _TotalBytes = 0;
            }
        }

        #endregion

        #region Private-Methods

        private static string Key(string scope, string id)
        {
            return scope + "\u0001" + id;
        }

        private void RemoveNode(string key, LinkedListNode<StoredResponse> node)
        {
            _Entries.Remove(key);
            _Order.Remove(node);
            _TotalBytes -= node.Value.ApproximateBytes;
        }

        private void RemoveExpired()
        {
            DateTime cutoff = _Clock() - _TimeToLive;
            List<LinkedListNode<StoredResponse>> expired = new List<LinkedListNode<StoredResponse>>();
            for (LinkedListNode<StoredResponse>? node = _Order.First; node != null; node = node.Next)
            {
                if (node.Value.CreatedUtc <= cutoff) expired.Add(node);
            }
            foreach (LinkedListNode<StoredResponse> node in expired) RemoveNode(Key(node.Value.Scope, node.Value.Id), node);
        }

        private void Trim()
        {
            while (_Order.Count > 0 && (_Order.Count > _MaxEntries || (_TotalBytes > _MaxTotalBytes && _Order.Count > 1)))
            {
                LinkedListNode<StoredResponse> last = _Order.Last!;
                RemoveNode(Key(last.Value.Scope, last.Value.Id), last);
            }
        }

        #endregion
    }
}
