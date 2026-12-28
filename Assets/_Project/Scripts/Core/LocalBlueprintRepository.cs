using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace VoxelStarship.Core
{
    public class LocalBlueprintRepository : IBlueprintRepository
    {
        private readonly string _blueprintsDir;
        private readonly string _enemyResourcesPath;

        private readonly struct CachedBlueprintEntry
        {
            public readonly long LastWriteTicks;
            public readonly long FileLength;
            public readonly ShipBlueprint Blueprint;

            public CachedBlueprintEntry(long lastWriteTicks, long fileLength, ShipBlueprint blueprint)
            {
                LastWriteTicks = lastWriteTicks;
                FileLength = fileLength;
                Blueprint = blueprint;
            }
        }

        private readonly ConcurrentDictionary<string, CachedBlueprintEntry> _fileCache = new(StringComparer.OrdinalIgnoreCase);
        private List<ShipBlueprint> _cachedEnemyFleets;

        /// <summary>
        /// Must be constructed on the Unity main thread so Application.persistentDataPath can be captured safely.
        /// </summary>
        public LocalBlueprintRepository(string subFolder = "Blueprints", string enemyResourcesPath = "EnemyBlueprints")
        {
            _blueprintsDir = Path.Combine(Application.persistentDataPath, subFolder);
            _enemyResourcesPath = enemyResourcesPath;

            if (!Directory.Exists(_blueprintsDir))
            {
                Directory.CreateDirectory(_blueprintsDir);
            }
        }

        public string BlueprintsDirectory => _blueprintsDir;

        public async Task SaveBlueprintAsync(ShipBlueprint blueprint)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            if (string.IsNullOrWhiteSpace(blueprint.BlueprintId))
            {
                blueprint.BlueprintId = Guid.NewGuid().ToString();
            }

            string path = GetFilePath(blueprint.BlueprintId);
            // Use compact JSON for large blueprints (>500 blocks) to cut file size & parse time by >2x
            bool prettyPrint = blueprint.Blocks == null || blueprint.Blocks.Count <= 500;

            await Task.Run(() =>
            {
                string json = BlueprintSerializer.ToJson(blueprint, prettyPrint: prettyPrint);
                File.WriteAllText(path, json);
                var fi = new FileInfo(path);
                _fileCache[path] = new CachedBlueprintEntry(fi.LastWriteTimeUtc.Ticks, fi.Length, blueprint);
            }).ConfigureAwait(false);
        }

        public async Task<ShipBlueprint> LoadBlueprintAsync(string blueprintId)
        {
            string path = GetFilePath(blueprintId);
            return await LoadFileWithCacheAsync(path).ConfigureAwait(false);
        }

        public async Task<List<ShipBlueprint>> GetPlayerBlueprintsAsync()
        {
            if (!Directory.Exists(_blueprintsDir)) return new List<ShipBlueprint>();

            string[] files = Directory.GetFiles(_blueprintsDir, "*.json");
            if (files.Length == 0) return new List<ShipBlueprint>();

            // Evict stale entries for files deleted outside the repository
            var existingSet = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            foreach (string cachedPath in _fileCache.Keys)
            {
                if (!existingSet.Contains(cachedPath))
                    _fileCache.TryRemove(cachedPath, out _);
            }

            var tasks = new Task<ShipBlueprint>[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                tasks[i] = LoadFileWithCacheAsync(files[i]);
            }

            ShipBlueprint[] loaded = await Task.WhenAll(tasks).ConfigureAwait(false);
            var results = new List<ShipBlueprint>(loaded.Length);
            for (int i = 0; i < loaded.Length; i++)
            {
                if (loaded[i] != null) results.Add(loaded[i]);
            }

            return results;
        }

        private Task<ShipBlueprint> LoadFileWithCacheAsync(string path)
        {
            return Task.Run(() =>
            {
                if (!File.Exists(path))
                {
                    _fileCache.TryRemove(path, out _);
                    return null;
                }

                var fi = new FileInfo(path);
                long ticks = fi.LastWriteTimeUtc.Ticks;
                long length = fi.Length;

                if (_fileCache.TryGetValue(path, out CachedBlueprintEntry cached)
                    && cached.LastWriteTicks == ticks
                    && cached.FileLength == length
                    && cached.Blueprint != null)
                {
                    return cached.Blueprint;
                }

                string json = File.ReadAllText(path);
                if (BlueprintSerializer.TryFromJson(json, out ShipBlueprint bp, out string error))
                {
                    _fileCache[path] = new CachedBlueprintEntry(ticks, length, bp);
                    return bp;
                }

                Debug.LogWarning($"[LocalBlueprintRepository] Skipping invalid file '{path}': {error}");
                return null;
            });
        }

        public Task DeleteBlueprintAsync(string blueprintId)
        {
            string path = GetFilePath(blueprintId);
            _fileCache.TryRemove(path, out _);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            return Task.CompletedTask;
        }

        public async Task<List<ShipBlueprint>> GetEnemyFleetsAsync()
        {
            if (_cachedEnemyFleets != null)
            {
                return new List<ShipBlueprint>(_cachedEnemyFleets);
            }

            // Resources.LoadAll must execute on Unity's main thread.
            TextAsset[] assets = Resources.LoadAll<TextAsset>(_enemyResourcesPath);
            var rawTexts = new (string name, string text)[assets.Length];
            for (int i = 0; i < assets.Length; i++)
            {
                rawTexts[i] = (assets[i].name, assets[i].text);
            }

            List<ShipBlueprint> parsed = await Task.Run(() =>
            {
                var results = new List<ShipBlueprint>(rawTexts.Length);
                for (int i = 0; i < rawTexts.Length; i++)
                {
                    if (BlueprintSerializer.TryFromJson(rawTexts[i].text, out ShipBlueprint bp, out string error))
                    {
                        results.Add(bp);
                    }
                    else
                    {
                        Debug.LogWarning($"[LocalBlueprintRepository] Invalid enemy blueprint '{rawTexts[i].name}': {error}");
                    }
                }
                return results;
            }).ConfigureAwait(false);

            _cachedEnemyFleets = parsed;
            return new List<ShipBlueprint>(parsed);
        }

        private string GetFilePath(string blueprintId)
        {
            string safeId = SanitizeFileName(blueprintId);
            return Path.Combine(_blueprintsDir, $"{safeId}.json");
        }

        private static string SanitizeFileName(string id)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                id = id.Replace(invalid, '_');
            }
            return id;
        }
    }
}