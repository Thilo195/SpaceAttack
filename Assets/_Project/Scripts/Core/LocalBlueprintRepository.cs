using System;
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
            string json = BlueprintSerializer.ToJson(blueprint, prettyPrint: true);
            await File.WriteAllTextAsync(path, json);
        }

        public async Task<ShipBlueprint> LoadBlueprintAsync(string blueprintId)
        {
            string path = GetFilePath(blueprintId);
            if (!File.Exists(path)) return null;

            string json = await File.ReadAllTextAsync(path);
            if (BlueprintSerializer.TryFromJson(json, out ShipBlueprint bp, out string error))
            {
                return bp;
            }

            Debug.LogWarning($"[LocalBlueprintRepository] Failed to parse '{path}': {error}");
            return null;
        }

        public async Task<List<ShipBlueprint>> GetPlayerBlueprintsAsync()
        {
            var results = new List<ShipBlueprint>();
            if (!Directory.Exists(_blueprintsDir)) return results;

            string[] files = Directory.GetFiles(_blueprintsDir, "*.json");
            foreach (string file in files)
            {
                string json = await File.ReadAllTextAsync(file);
                if (BlueprintSerializer.TryFromJson(json, out ShipBlueprint bp, out string error))
                {
                    results.Add(bp);
                }
                else
                {
                    Debug.LogWarning($"[LocalBlueprintRepository] Skipping invalid file '{file}': {error}");
                }
            }

            return results;
        }

        public Task DeleteBlueprintAsync(string blueprintId)
        {
            string path = GetFilePath(blueprintId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            return Task.CompletedTask;
        }

        public Task<List<ShipBlueprint>> GetEnemyFleetsAsync()
        {
            // Resources.LoadAll must execute on Unity's main thread.
            var results = new List<ShipBlueprint>();
            TextAsset[] assets = Resources.LoadAll<TextAsset>(_enemyResourcesPath);

            foreach (TextAsset asset in assets)
            {
                if (BlueprintSerializer.TryFromJson(asset.text, out ShipBlueprint bp, out string error))
                {
                    results.Add(bp);
                }
                else
                {
                    Debug.LogWarning($"[LocalBlueprintRepository] Invalid enemy blueprint '{asset.name}': {error}");
                }
            }

            return Task.FromResult(results);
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