namespace SharpAI.Services
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
    using System.Threading;

    using SharpAI.Database.Interfaces;
    using SharpAI.Models;

    /// <summary>
    /// Model registry stored as one JSON file, for hosts without a database such as <c>sharpai serve</c>. Every operation
    /// reads the file, and changes are written atomically (temporary file, then replace) under an exclusive lock file,
    /// so several processes sharing a models directory see each other's downloads. Thread safe and process safe.
    /// </summary>
    public sealed class JsonFileModelRegistry : IModelRegistryMethods
    {
        private static readonly JsonSerializerOptions _Json = new JsonSerializerOptions { WriteIndented = true };
        private readonly object _Lock = new object();
        private readonly string _Path;
        private readonly string _LockPath;
        private int _LockTimeoutMs = 30000;

        /// <summary>
        /// Create a registry backed by <paramref name="path"/>. The file and its directory are created on first write.
        /// </summary>
        /// <param name="path">Registry file path, for example <c>~/.sharpai/models/registry.json</c>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null or empty.</exception>
        public JsonFileModelRegistry(string path)
        {
            if (String.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            _Path = System.IO.Path.GetFullPath(path);
            _LockPath = _Path + ".lock";
        }

        /// <summary>
        /// Registry file path. Never null.
        /// </summary>
        public string Path
        {
            get { return _Path; }
        }

        /// <summary>
        /// How long to wait for another process's lock before failing, in milliseconds. Default 30000, minimum 100.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is below 100.</exception>
        public int LockTimeoutMs
        {
            get { return _LockTimeoutMs; }
            set
            {
                if (value < 100) throw new ArgumentOutOfRangeException(nameof(LockTimeoutMs), "LockTimeoutMs must be at least 100.");
                _LockTimeoutMs = value;
            }
        }

        /// <summary>
        /// Enumerate registered models with the query's exact-match filters, date range, ordering, and paging.
        /// </summary>
        /// <param name="query">Query; null uses defaults.</param>
        /// <returns>One page of models; never null.</returns>
        public EnumerationResult<ModelFile> Enumerate(EnumerationQuery query)
        {
            if (query == null) query = new EnumerationQuery();
            IEnumerable<ModelFile> models = Read();
            if (!String.IsNullOrEmpty(query.Name)) models = models.Where(model => model.Name == query.Name);
            if (!String.IsNullOrEmpty(query.Family)) models = models.Where(model => model.Family == query.Family);
            if (!String.IsNullOrEmpty(query.Quantization)) models = models.Where(model => model.Quantization == query.Quantization);
            if (!String.IsNullOrEmpty(query.Format)) models = models.Where(model => model.Format == query.Format);
            if (query.CreatedAfter.HasValue) models = models.Where(model => model.CreatedUtc > query.CreatedAfter.Value);
            if (query.CreatedBefore.HasValue) models = models.Where(model => model.CreatedUtc < query.CreatedBefore.Value);
            List<ModelFile> ordered = Order(models, query.Order).ToList();
            List<ModelFile> page = ordered.Skip(query.Offset).Take(query.PageSize).ToList();
            EnumerationResult<ModelFile> result = new EnumerationResult<ModelFile>
            {
                MaxResults = query.PageSize,
                Skip = query.Offset,
                TotalRecords = ordered.Count,
                Objects = page
            };
            result.RecordsRemaining = Math.Max(0, ordered.Count - (query.Offset + page.Count));
            result.EndOfResults = result.RecordsRemaining <= 0;
            if (page.Count > 0 && result.RecordsRemaining > 0) result.ContinuationToken = page[page.Count - 1].GUID;
            return result;
        }

        /// <summary>
        /// Read a model by identifier.
        /// </summary>
        /// <param name="guid">Model identifier.</param>
        /// <returns>The model, or null when absent.</returns>
        public ModelFile GetByGuid(Guid guid)
        {
            return Read().FirstOrDefault(model => model.GUID == guid);
        }

        /// <summary>
        /// Read a model by exact name.
        /// </summary>
        /// <param name="name">Model name.</param>
        /// <returns>The model, or null when absent.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null or empty.</exception>
        public ModelFile GetByName(string name)
        {
            if (String.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            return Read().FirstOrDefault(model => model.Name == name);
        }

        /// <summary>
        /// Read the models with the given identifiers; absent identifiers are skipped.
        /// </summary>
        /// <param name="guids">Identifiers; null returns an empty list.</param>
        /// <returns>Matching models; never null.</returns>
        public List<ModelFile> GetMany(List<Guid> guids)
        {
            if (guids == null || guids.Count == 0) return new List<ModelFile>();
            HashSet<Guid> wanted = new HashSet<Guid>(guids);
            return Read().Where(model => wanted.Contains(model.GUID)).ToList();
        }

        /// <summary>
        /// Whether a model with the identifier is registered.
        /// </summary>
        /// <param name="guid">Model identifier.</param>
        /// <returns>True when registered.</returns>
        public bool ExistsByGuid(Guid guid)
        {
            return GetByGuid(guid) != null;
        }

        /// <summary>
        /// Register a model. When a model with the same name exists, it is returned unchanged.
        /// </summary>
        /// <param name="modelFile">Model to add.</param>
        /// <returns>The registered model.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="modelFile"/> is null.</exception>
        public ModelFile Add(ModelFile modelFile)
        {
            ArgumentNullException.ThrowIfNull(modelFile);
            ModelFile result = modelFile;
            Change(models =>
            {
                ModelFile existing = models.FirstOrDefault(model => model.Name == modelFile.Name);
                if (existing != null) { result = existing; return false; }
                models.Add(modelFile);
                return true;
            });
            return result;
        }

        /// <summary>
        /// Replace a registered model by identifier.
        /// </summary>
        /// <param name="modelFile">Updated model.</param>
        /// <returns>The updated model.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="modelFile"/> is null.</exception>
        /// <exception cref="KeyNotFoundException">Thrown when the model is not registered.</exception>
        public ModelFile Update(ModelFile modelFile)
        {
            ArgumentNullException.ThrowIfNull(modelFile);
            Change(models =>
            {
                int index = models.FindIndex(model => model.GUID == modelFile.GUID);
                if (index < 0) throw new KeyNotFoundException("Model " + modelFile.GUID + " is not registered.");
                models[index] = modelFile;
                return true;
            });
            return modelFile;
        }

        /// <summary>
        /// Remove a model by identifier; absent identifiers are ignored. Model files are not deleted.
        /// </summary>
        /// <param name="guid">Model identifier.</param>
        public void Delete(Guid guid)
        {
            Change(models => models.RemoveAll(model => model.GUID == guid) > 0);
        }

        private static IEnumerable<ModelFile> Order(IEnumerable<ModelFile> models, EnumerationOrderEnum order)
        {
            switch (order)
            {
                case EnumerationOrderEnum.CreatedAscending: return models.OrderBy(model => model.CreatedUtc);
                case EnumerationOrderEnum.NameAscending: return models.OrderBy(model => model.Name, StringComparer.Ordinal);
                case EnumerationOrderEnum.NameDescending: return models.OrderByDescending(model => model.Name, StringComparer.Ordinal);
                case EnumerationOrderEnum.SizeAscending: return models.OrderBy(model => model.ContentLength);
                case EnumerationOrderEnum.SizeDescending: return models.OrderByDescending(model => model.ContentLength);
                default: return models.OrderByDescending(model => model.CreatedUtc);
            }
        }

        private List<ModelFile> Read()
        {
            lock (_Lock)
            {
                if (!File.Exists(_Path)) return new List<ModelFile>();
                using (FileStream stream = OpenShared())
                {
                    if (stream.Length == 0) return new List<ModelFile>();
                    List<ModelFile> models = JsonSerializer.Deserialize<List<ModelFile>>(stream, _Json);
                    return models ?? new List<ModelFile>();
                }
            }
        }

        private void Change(Func<List<ModelFile>, bool> change)
        {
            lock (_Lock)
            {
                string directory = System.IO.Path.GetDirectoryName(_Path);
                if (!String.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                using (FileStream exclusive = AcquireLock())
                {
                    List<ModelFile> models = Read();
                    if (!change(models)) return;
                    string temporary = _Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllText(temporary, JsonSerializer.Serialize(models, _Json));
                    File.Move(temporary, _Path, true);
                }
            }
        }

        private FileStream OpenShared()
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(_LockTimeoutMs);
            while (true)
            {
                try { return new FileStream(_Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(25); }
            }
        }

        private FileStream AcquireLock()
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(_LockTimeoutMs);
            while (true)
            {
                try { return new FileStream(_LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
                catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(25); }
                catch (IOException error) { throw new TimeoutException("Timed out waiting for the model registry lock " + _LockPath + ".", error); }
            }
        }
    }
}
