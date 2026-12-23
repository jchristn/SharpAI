namespace SharpAI.Services
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Classes.Runtime;
    using SharpAI.Engines;
    using SharpAI.Exceptions;
    using SharpAI.Operations;
    using SyslogLogging;

    /// <summary>
    /// Manages the lifecycle of loaded model engines. Each model is loaded at most once and cached;
    /// loading one model never blocks access to a different, already-loaded model. Admission enforces an
    /// optional resident-count cap and memory budget (evicting least-recently-used models to make room),
    /// and an optional keep-alive timeout evicts idle models. The global keep-alive
    /// (<c>SHARPAI_KEEP_ALIVE_SECONDS</c>) can be overridden per loaded model with <see cref="ApplyKeepAlive"/>,
    /// which is how Ollama request <c>keep_alive</c> values are honored. Thread-safe.
    /// </summary>
    public class ModelEngineService : IDisposable
    {
        #region Public-Members

        /// <summary>
        /// Idle seconds after which a loaded model is evicted. 0 disables idle eviction.
        /// </summary>
        public int KeepAliveSeconds
        {
            get { return _KeepAliveSeconds; }
        }

        /// <summary>
        /// Maximum number of models resident at once. 0 means unlimited.
        /// </summary>
        public int MaxResidentModels
        {
            get { return _MaxResidentModels; }
        }

        /// <summary>
        /// Total conservative peak model-memory budget in bytes (weights, KV, buffers, and headroom). 0 means unlimited.
        /// </summary>
        public long ModelMemoryBudgetBytes
        {
            get { return _ModelMemoryBudgetBytes; }
        }

        #endregion

        #region Private-Members

        private string _Header = "[ModelEngineService] ";
        private LoggingModule _Logging = null;
        private readonly ConcurrentDictionary<string, ModelEngineEntry> _Engines =
            new ConcurrentDictionary<string, ModelEngineEntry>();
        private readonly object _AdmissionLock = new object();

        private int _KeepAliveSeconds = 0;
        private int _MaxResidentModels = 0;
        private long _ModelMemoryBudgetBytes = 0;
        private long _HostBudgetBytes;
        private long _DeviceBudgetBytes;
        private Timer _SweepTimer = null;
        private TimeSpan? _SweepPeriod = null;
        private readonly ConcurrentDictionary<string, TimeSpan> _KeepAliveOverrides =
            new ConcurrentDictionary<string, TimeSpan>();
        private volatile bool _Disposed = false;
        private Func<string, Task<LlamaSharpEngine>> _EngineFactory;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Model engine service.
        /// </summary>
        /// <param name="logging">Logging.</param>
        public ModelEngineService(LoggingModule logging)
        {
            _Logging = logging ?? throw new ArgumentNullException(nameof(logging));

            _KeepAliveSeconds = SharpAIEnvironment.GetInt(SharpAIEnvironment.KeepAliveSeconds, 0, 0);
            _MaxResidentModels = SharpAIEnvironment.GetInt(SharpAIEnvironment.MaxResidentModels, 0, 0);
            int budgetMb = SharpAIEnvironment.GetInt(SharpAIEnvironment.ModelMemoryBudgetMb, 0, 0);
            _ModelMemoryBudgetBytes = (long)budgetMb * 1024L * 1024L;

            _HostBudgetBytes = (long)SharpAIEnvironment.GetInt("SHARPAI_HOST_MEMORY_BUDGET_MB", 0, 0) * 1024 * 1024;
            _DeviceBudgetBytes = (long)SharpAIEnvironment.GetInt("SHARPAI_DEVICE_MEMORY_BUDGET_MB", 0, 0) * 1024 * 1024;
            SharpAI.Telemetry.SharpAITelemetry.SetResidentModelCountProvider(CountResidentModels);

            lock (_AdmissionLock) RescheduleSweepLocked();

            SharpAI.Logging.JsonLog.Debug(_Logging, _Header + $"initialized (keepAlive={_KeepAliveSeconds}s, maxResident={_MaxResidentModels}, budget={budgetMb}MB)");
        }

        internal ModelEngineService(LoggingModule logging, Func<string, Task<LlamaSharpEngine>> engineFactory) : this(logging)
        {
            _EngineFactory = engineFactory ?? throw new ArgumentNullException(nameof(engineFactory));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Get a snapshot of the model file paths that currently have a live, non-disposed engine loaded.
        /// </summary>
        /// <returns>List of model file paths for currently loaded engines.</returns>
        public List<string> GetLoadedModelPaths()
        {
            List<string> loaded = new List<string>();

            foreach (KeyValuePair<string, ModelEngineEntry> kvp in _Engines)
            {
                LlamaSharpEngine engine = TryGetCompletedEngine(kvp.Value);
                if (engine != null && !engine.IsDisposed) loaded.Add(kvp.Key);
                else if (kvp.Value.Lazy.IsValueCreated && kvp.Value.Lazy.Value.IsCompleted && (engine == null || engine.IsDisposed)) RemoveEntryIfSame(kvp.Key, kvp.Value);
            }

            return loaded;
        }

        /// <summary>
        /// Get the engine for a given model file, loading and initializing it if necessary. This
        /// synchronous overload blocks the caller until the requested model is ready; prefer
        /// <see cref="GetByModelFileAsync"/> in async code.
        /// </summary>
        /// <param name="filename">Path and filename to the model.</param>
        /// <returns>Instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="filename"/> is null or empty.</exception>
        /// <exception cref="FileNotFoundException">Thrown when the model file does not exist.</exception>
        /// <exception cref="ModelAdmissionException">Thrown when the model cannot be admitted within the memory budget.</exception>
        /// <exception cref="SharpAI.Exceptions.UnsupportedModelArchitectureException">Thrown when the native library does not support the model's architecture.</exception>
        public LlamaSharpEngine GetByModelFile(string filename)
        {
            return GetByModelFileAsync(filename).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Get the engine for a given model file asynchronously, loading and initializing it if necessary.
        /// Concurrent callers for the same model share a single initialization; different models load
        /// concurrently. Admission may evict least-recently-used models to honor the configured caps.
        /// </summary>
        /// <param name="filename">Path and filename to the model.</param>
        /// <param name="token">Cancellation token that cancels the caller's wait (not the shared load).</param>
        /// <returns>Instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="filename"/> is null or empty.</exception>
        /// <exception cref="FileNotFoundException">Thrown when the model file does not exist.</exception>
        /// <exception cref="ModelAdmissionException">Thrown when the model cannot be admitted within the memory budget.</exception>
        /// <exception cref="SharpAI.Exceptions.UnsupportedModelArchitectureException">Thrown when the native library does not support the model's architecture.</exception>
        public async Task<LlamaSharpEngine> GetByModelFileAsync(string filename, CancellationToken token = default)
        {
            ObjectDisposedException.ThrowIf(_Disposed, this);
            if (String.IsNullOrEmpty(filename)) throw new ArgumentNullException(nameof(filename));
            filename = Path.GetFullPath(filename);
            if (!File.Exists(filename)) throw new FileNotFoundException("The specified file could not be found.", filename);

            while (true)
            {
                token.ThrowIfCancellationRequested();

                ModelEngineEntry entry = GetOrAdmit(filename);
                LlamaSharpEngine engine;

                try
                {
                    engine = await entry.Lazy.Value.WaitAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    RemoveEntryIfSame(filename, entry);
                    throw;
                }

                if (engine == null || engine.IsDisposed)
                {
                    RemoveEntryIfSame(filename, entry);
                    continue;
                }

                entry.LastAccessUtc = DateTime.UtcNow;
                return engine;
            }
        }

        /// <summary>
        /// Get the UTC time at which a loaded model will be evicted for inactivity, or null when idle
        /// eviction is disabled for it (no global keep-alive and no per-model override, or a negative override)
        /// or the model is not loaded. Reflects per-model overrides set by <see cref="ApplyKeepAlive"/>.
        /// </summary>
        /// <param name="filename">Path and filename to the model.</param>
        /// <returns>Eviction time in UTC, or null.</returns>
        public DateTime? GetExpiryUtc(string filename)
        {
            if (String.IsNullOrEmpty(filename)) return null;
            filename = Path.GetFullPath(filename);
            if (!_Engines.TryGetValue(filename, out ModelEngineEntry entry)) return null;
            TimeSpan? keepAlive = GetEffectiveKeepAlive(filename);
            if (keepAlive == null) return null;
            return ExpiryOf(entry.LastAccessUtc, keepAlive.Value);
        }

        /// <summary>
        /// Get the effective keep-alive for a model: its per-model override when one is set, otherwise the global
        /// <see cref="KeepAliveSeconds"/>.
        /// </summary>
        /// <param name="filename">Path and filename to the model.</param>
        /// <returns>
        /// Null when the model is never idle-evicted (no global keep-alive and no override, or a negative override);
        /// <see cref="TimeSpan.Zero"/> when it is unloaded as soon as it is idle; otherwise the idle duration.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="filename"/> is null or empty.</exception>
        public TimeSpan? GetEffectiveKeepAlive(string filename)
        {
            if (String.IsNullOrEmpty(filename)) throw new ArgumentNullException(nameof(filename));
            filename = Path.GetFullPath(filename);
            if (_KeepAliveOverrides.TryGetValue(filename, out TimeSpan keepAlive))
                return keepAlive < TimeSpan.Zero ? null : keepAlive;
            if (_KeepAliveSeconds > 0) return TimeSpan.FromSeconds(_KeepAliveSeconds);
            return null;
        }

        /// <summary>
        /// Record that a request using a loaded model has finished and apply the request's keep-alive (Ollama
        /// <c>keep_alive</c> semantics). The model's idle clock restarts now. When <paramref name="keepAlive"/> has a
        /// value it becomes the model's per-model override until the model is unloaded: zero unloads the model now
        /// when no other generation is active (otherwise as soon as it becomes idle); a negative value disables idle
        /// eviction; a positive value evicts after that idle duration. Null keeps the current override, if any, or
        /// the global keep-alive. Has no effect when the model is not loaded.
        /// </summary>
        /// <param name="filename">Path and filename to the model.</param>
        /// <param name="keepAlive">Requested keep-alive, or null for none.</param>
        /// <returns>True when the model was unloaded by this call.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="filename"/> is null or empty.</exception>
        public bool ApplyKeepAlive(string filename, TimeSpan? keepAlive)
        {
            if (String.IsNullOrEmpty(filename)) throw new ArgumentNullException(nameof(filename));
            filename = Path.GetFullPath(filename);

            lock (_AdmissionLock)
            {
                if (_Disposed || !_Engines.TryGetValue(filename, out ModelEngineEntry entry)) return false;
                entry.LastAccessUtc = DateTime.UtcNow;
                if (keepAlive.HasValue)
                {
                    _KeepAliveOverrides[filename] = keepAlive.Value < TimeSpan.Zero ? Timeout.InfiniteTimeSpan : keepAlive.Value;
                    RescheduleSweepLocked();
                }
            }

            if (GetEffectiveKeepAlive(filename) == TimeSpan.Zero) return UnloadModel(filename);
            return false;
        }

        /// <summary>
        /// Unload a model by its file path, disposing the engine and freeing GPU/CPU memory.
        /// </summary>
        /// <param name="filename">Path and filename to the model.</param>
        /// <returns>True if the model was found and unloaded, false if no engine was loaded for this path.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="filename"/> is null or empty.</exception>
        public bool UnloadModel(string filename)
        {
            if (String.IsNullOrEmpty(filename)) throw new ArgumentNullException(nameof(filename));

            filename = Path.GetFullPath(filename);
            if (_Engines.TryGetValue(filename, out ModelEngineEntry pending) && (!pending.Lazy.IsValueCreated || !pending.Lazy.Value.IsCompleted)) return false;
            if (_Engines.TryGetValue(filename, out ModelEngineEntry active) && TryGetCompletedEngine(active)?.ActiveGenerations > 0) return false;
            if (_Engines.TryRemove(filename, out ModelEngineEntry entry))
            {
                ForgetKeepAlive(filename);
                DisposeEntry(filename, entry);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Unload all currently loaded models, disposing all engines and freeing GPU/CPU memory.
        /// </summary>
        /// <returns>The number of models that were unloaded.</returns>
        public int UnloadAllModels()
        {
            int count = 0;

            foreach (string key in new List<string>(_Engines.Keys))
            {
                if (!_Disposed && _Engines.TryGetValue(key, out ModelEngineEntry pending) &&
                    (!pending.Lazy.IsValueCreated || !pending.Lazy.Value.IsCompleted || TryGetCompletedEngine(pending)?.ActiveGenerations > 0)) continue;
                if (_Engines.TryRemove(key, out ModelEngineEntry entry))
                {
                    ForgetKeepAlive(key);
                    if (DisposeEntry(key, entry)) count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Dispose the service, stopping the eviction sweep and unloading all models.
        /// </summary>
        public void Dispose()
        {
            if (_Disposed) return;
            _Disposed = true;

            try { _SweepTimer?.Dispose(); } catch { }
            _SweepTimer = null;

            UnloadAllModels();
        }

        #endregion

        #region Private-Methods

        private ModelEngineEntry GetOrAdmit(string filename)
        {
            lock (_AdmissionLock)
            {
                ObjectDisposedException.ThrowIf(_Disposed, this);
                if (_Engines.TryGetValue(filename, out ModelEngineEntry existing))
                {
                    existing.LastAccessUtc = DateTime.UtcNow;
                    return existing;
                }

                foreach (KeyValuePair<string, ModelEngineEntry> cached in _Engines)
                {
                    if (!cached.Value.Lazy.IsValueCreated || !cached.Value.Lazy.Value.IsCompleted) continue;
                    LlamaSharpEngine completed = TryGetCompletedEngine(cached.Value);
                    if (completed == null || completed.IsDisposed) RemoveEntryIfSame(cached.Key, cached.Value);
                }
                ModelInspection inspection = ModelInspector.Inspect(filename);
                if (!inspection.Supported) throw new ModelAdmissionException("Model contains unsupported components.");
                if (SharpAI.Classes.Runtime.ModelArchitectureSupport.IsSupported(inspection.Architecture) == false)
                    throw new SharpAI.Exceptions.UnsupportedModelArchitectureException(inspection.Architecture,
                        SharpAI.Classes.Runtime.ModelArchitectureSupport.UnsupportedMessage(inspection.Architecture, Path.GetFileName(filename)), null);
                if ((_ModelMemoryBudgetBytes > 0 || _HostBudgetBytes > 0 || _DeviceBudgetBytes > 0) && !inspection.EstimateAvailable)
                    throw new ModelAdmissionException("Cannot admit model within a memory budget: " + inspection.Assumptions);
                long newBytes = inspection.EstimateAvailable ? inspection.TotalBytes : inspection.WeightsBytes;
                AdmitLocked(filename, newBytes);
                AdmitPoolLocked(inspection.HostBytes, _HostBudgetBytes, true);
                AdmitPoolLocked(inspection.DeviceBytes, _DeviceBudgetBytes, false);

                Lazy<Task<LlamaSharpEngine>> lazy = new Lazy<Task<LlamaSharpEngine>>(
                    () => CreateEngineAsync(filename), LazyThreadSafetyMode.ExecutionAndPublication);
                ModelEngineEntry entry = new ModelEngineEntry(lazy, newBytes, DateTime.UtcNow, inspection.HostBytes, inspection.DeviceBytes);
                _Engines[filename] = entry;
                return entry;
            }
        }

        private void AdmitLocked(string filename, long newBytes)
        {
            if (_MaxResidentModels > 0)
            {
                while (_Engines.Count >= _MaxResidentModels)
                {
                    if (!EvictOneLruLocked()) throw new ModelAdmissionException("Model capacity is reserved by loading models; retry after a load completes.");
                }
            }

            if (_ModelMemoryBudgetBytes > 0)
            {
                while (newBytes > _ModelMemoryBudgetBytes - ResidentBytesLocked())
                {
                    if (!EvictOneLruLocked()) break;
                }

                if (newBytes > _ModelMemoryBudgetBytes - ResidentBytesLocked())
                {
                    throw new ModelAdmissionException(
                        $"Model '{Path.GetFileName(filename)}' (~{newBytes / (1024L * 1024L)} MB) exceeds the configured model-memory budget " +
                        $"of {_ModelMemoryBudgetBytes / (1024L * 1024L)} MB and cannot be loaded.");
                }
            }
        }

        private void AdmitPoolLocked(long bytes, long budget, bool host)
        {
            if (budget == 0) return;
            while (true)
            {
                long reserved = 0;
                foreach (ModelEngineEntry entry in _Engines.Values) reserved = checked(reserved + (host ? entry.HostBytes : entry.DeviceBytes));
                if (bytes <= budget - reserved) return;
                if (!EvictOneLruLocked()) throw new ModelAdmissionException((host ? "Host" : "Device") + " memory budget is exhausted or reserved by loading models.");
            }
        }

        private long ResidentBytesLocked()
        {
            long total = 0;
            foreach (KeyValuePair<string, ModelEngineEntry> kvp in _Engines) total = checked(total + kvp.Value.FileSizeBytes);
            return total;
        }

        private bool EvictOneLruLocked()
        {
            string lruKey = null;
            ModelEngineEntry lruEntry = null;

            foreach (KeyValuePair<string, ModelEngineEntry> kvp in _Engines)
            {
                LlamaSharpEngine engine = TryGetCompletedEngine(kvp.Value);
                if (engine == null || engine.IsDisposed || engine.ActiveGenerations > 0) continue; // only evict fully-loaded, live engines

                if (lruEntry == null || kvp.Value.LastAccessUtc < lruEntry.LastAccessUtc)
                {
                    lruKey = kvp.Key;
                    lruEntry = kvp.Value;
                }
            }

            if (lruKey == null) return false;

            _Engines.TryRemove(lruKey, out _);
            ForgetKeepAlive(lruKey);
            SharpAI.Logging.JsonLog.Info(_Logging, _Header + "evicting least-recently-used model to make room: " + lruKey);
            DisposeEntry(lruKey, lruEntry);
            return true;
        }

        private void SweepIdleCallback(object state)
        {
            SweepIdle(DateTime.UtcNow);
        }

        internal TimeSpan? SweepPeriod
        {
            get { lock (_AdmissionLock) return _SweepPeriod; }
        }

        internal void SweepIdle(DateTime nowUtc)
        {
            if (_Disposed || (_KeepAliveSeconds <= 0 && _KeepAliveOverrides.IsEmpty)) return;

            try
            {
                lock (_AdmissionLock)
                {
                    foreach (KeyValuePair<string, ModelEngineEntry> kvp in new List<KeyValuePair<string, ModelEngineEntry>>(_Engines))
                    {
                        TimeSpan? keepAlive = GetEffectiveKeepAlive(kvp.Key);
                        if (keepAlive == null) continue;
                        DateTime? expiry = ExpiryOf(kvp.Value.LastAccessUtc, keepAlive.Value);
                        if (expiry == null || expiry.Value > nowUtc) continue;

                        LlamaSharpEngine engine = TryGetCompletedEngine(kvp.Value);
                        if (engine == null || engine.IsDisposed || engine.ActiveGenerations > 0) continue;

                        if (_Engines.TryRemove(kvp.Key, out ModelEngineEntry removed))
                        {
                            ForgetKeepAlive(kvp.Key);
                            SharpAI.Logging.JsonLog.Info(_Logging, _Header + "evicting idle model (keep-alive expired): " + kvp.Key);
                            DisposeEntry(kvp.Key, removed);
                        }
                    }

                    RescheduleSweepLocked();
                }
            }
            catch (Exception ex)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "exception during idle sweep:" + Environment.NewLine + ex.ToString());
            }
        }

        private void ForgetKeepAlive(string filename)
        {
            _KeepAliveOverrides.TryRemove(filename, out _);
        }

        private static DateTime? ExpiryOf(DateTime lastAccessUtc, TimeSpan keepAlive)
        {
            if (keepAlive < TimeSpan.Zero) return null;
            if (keepAlive > DateTime.MaxValue - lastAccessUtc) return null;
            return lastAccessUtc + keepAlive;
        }

        private void RescheduleSweepLocked()
        {
            // The sweep runs whenever any idle eviction can apply: a global keep-alive or any finite per-model
            // override (even when the global setting is 0). Its period follows the shortest duration, 1s to 30s.
            TimeSpan? shortest = _KeepAliveSeconds > 0 ? TimeSpan.FromSeconds(_KeepAliveSeconds) : null;
            foreach (TimeSpan value in _KeepAliveOverrides.Values)
            {
                if (value < TimeSpan.Zero) continue;
                if (shortest == null || value < shortest.Value) shortest = value;
            }

            TimeSpan? period = null;
            if (shortest != null && !_Disposed)
            {
                double seconds = Math.Max(1, Math.Min(30, Math.Floor(shortest.Value.TotalSeconds)));
                period = TimeSpan.FromSeconds(seconds);
            }

            if (period == _SweepPeriod) return;
            _SweepPeriod = period;

            if (period == null)
            {
                _SweepTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }

            if (_SweepTimer == null) _SweepTimer = new Timer(SweepIdleCallback, null, period.Value, period.Value);
            else _SweepTimer.Change(period.Value, period.Value);
        }

        private async Task<LlamaSharpEngine> CreateEngineAsync(string filename)
        {
            LlamaSharpEngine engine = _EngineFactory == null ? new LlamaSharpEngine(_Logging) : await _EngineFactory(filename).ConfigureAwait(false);
            engine.ModelPath = filename;
            try
            {
                if (_EngineFactory == null) await engine.InitializeAsync(filename).ConfigureAwait(false);
                if (_Disposed || !_Engines.ContainsKey(filename)) { engine.Dispose(); throw new ObjectDisposedException(nameof(ModelEngineService)); }
                return engine;
            }
            catch { engine.Dispose(); throw; }
        }

        private LlamaSharpEngine TryGetCompletedEngine(ModelEngineEntry entry)
        {
            if (entry == null || !entry.Lazy.IsValueCreated) return null;

            Task<LlamaSharpEngine> task = entry.Lazy.Value;
            if (task.Status != TaskStatus.RanToCompletion) return null;

            return task.Result;
        }

        private bool DisposeEntry(string filename, ModelEngineEntry entry)
        {
            LlamaSharpEngine engine = TryGetCompletedEngine(entry);
            if (engine == null || engine.IsDisposed) return false;

            try
            {
                engine.Dispose();
                SharpAI.Logging.JsonLog.Info(_Logging, _Header + "unloaded model: " + filename);
                return true;
            }
            catch (Exception ex)
            {
                SharpAI.Logging.JsonLog.Warn(_Logging, _Header + "exception during model unload:" + Environment.NewLine + ex.ToString());
                return false;
            }
        }

        private void RemoveEntryIfSame(string filename, ModelEngineEntry expected)
        {
            if (_Engines.TryGetValue(filename, out ModelEngineEntry current) && ReferenceEquals(current, expected))
            {
                _Engines.TryRemove(new KeyValuePair<string, ModelEngineEntry>(filename, expected));
            }
        }

        private int CountResidentModels()
        {
            int count = 0;
            foreach (KeyValuePair<string, ModelEngineEntry> kvp in _Engines)
            {
                LlamaSharpEngine engine = TryGetCompletedEngine(kvp.Value);
                if (engine != null && !engine.IsDisposed) count++;
            }
            return count;
        }

        #endregion
    }
}
