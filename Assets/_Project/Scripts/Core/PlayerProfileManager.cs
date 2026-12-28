using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace VoxelStarship.Core
{
    [Serializable]
    public class HangarShipEntry
    {
        public string hangarId;
        public string blueprintId;
        public string shipName;
        public string shipClass;
        public bool isDeployed = true;
        public string blueprintJsonSnapshot;
    }

    [Serializable]
    public class ConstructionOrder
    {
        public string orderId;
        public string blueprintId;
        public string shipName;
        public string shipClass;
        public float totalDurationSeconds;
        public float remainingSeconds;
        public ResourceCost costPaid;
        public string blueprintJsonSnapshot;
    }

    [Serializable]
    public class PlayerProfileData
    {
        public ResourceCost resources = new ResourceCost
        {
            Steel = 1500,
            Copper = 900,
            Titanium = 450,
            Uranium = 150
        };

        public int volumeUpgradeLevel = 0;
        public int buildSpeedUpgradeLevel = 0;
        public int selectedSkirmishWave = 1;
        public int highestWaveCleared = 0;
        public int skirmishesWon = 0;
        public int skirmishesPlayed = 0;

        public List<HangarShipEntry> activeHangar = new List<HangarShipEntry>();
        public List<ConstructionOrder> constructionQueue = new List<ConstructionOrder>();
    }

    public class PlayerProfileManager : MonoBehaviour
    {
        public const int MaxUpgradeLevel = 4;
        public const float MinPrototypeBuildTime = 10f;
        public const float MaxPrototypeBuildTime = 120f;

        private static PlayerProfileManager s_Instance;
        public static PlayerProfileManager Instance
        {
            get
            {
                if (s_Instance == null)
                {
                    s_Instance = FindAnyObjectByType<PlayerProfileManager>();
                    if (s_Instance == null)
                    {
                        var go = new GameObject("[PlayerProfileManager]");
                        s_Instance = go.AddComponent<PlayerProfileManager>();
                    }
                }
                return s_Instance;
            }
        }

        public PlayerProfileData Data { get; private set; }

        public event Action OnProfileChanged;
        public event Action<HangarShipEntry> OnShipConstructed;
        public event Action<BoundsInt> OnShipyardBoundsUpgraded;

        private string SaveFilePath => Path.Combine(Application.persistentDataPath, "player_profile.json");
        private float _saveDebounceTimer;
        private bool _dirty;

        private static readonly Vector3Int[] VolumeSizes =
        {
            new Vector3Int(200, 100, 200), // Lv 0 (Capital Shipyard Default: 200x100x200)
            new Vector3Int(225, 115, 225), // Lv 1
            new Vector3Int(250, 130, 250), // Lv 2
            new Vector3Int(275, 145, 275), // Lv 3
            new Vector3Int(300, 160, 300)  // Lv 4 (Super-Dreadnought Drydock)
        };

        private static readonly float[] BuildSpeedMultipliers =
        {
            1.0f,  // Lv 0
            1.35f, // Lv 1
            1.75f, // Lv 2
            2.25f, // Lv 3
            3.0f   // Lv 4
        };

        private void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            s_Instance = this;
            DontDestroyOnLoad(gameObject);
            LoadProfile();
        }

        private void Update()
        {
            TickConstructionQueue(Time.unscaledDeltaTime);

            if (_dirty)
            {
                _saveDebounceTimer -= Time.unscaledDeltaTime;
                if (_saveDebounceTimer <= 0f)
                {
                    SaveProfileImmediate();
                }
            }
        }

        private void OnApplicationQuit()
        {
            if (_dirty) SaveProfileImmediate();
        }

        public void LoadProfile()
        {
            if (File.Exists(SaveFilePath))
            {
                try
                {
                    string json = File.ReadAllText(SaveFilePath);
                    Data = JsonConvert.DeserializeObject<PlayerProfileData>(json);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[PlayerProfileManager] Failed to parse profile JSON, resetting defaults: {ex.Message}");
                }
            }

            if (Data == null)
            {
                Data = new PlayerProfileData();
                SaveProfileImmediate();
            }

            Data.activeHangar ??= new List<HangarShipEntry>();
            Data.constructionQueue ??= new List<ConstructionOrder>();
            Data.volumeUpgradeLevel = Mathf.Clamp(Data.volumeUpgradeLevel, 0, MaxUpgradeLevel);
            Data.buildSpeedUpgradeLevel = Mathf.Clamp(Data.buildSpeedUpgradeLevel, 0, MaxUpgradeLevel);
            Data.selectedSkirmishWave = Mathf.Max(1, Data.selectedSkirmishWave);
        }

        public void MarkDirty(bool immediate = false)
        {
            _dirty = true;
            _saveDebounceTimer = immediate ? 0f : 1.0f;
            if (immediate) SaveProfileImmediate();
            OnProfileChanged?.Invoke();
        }

        public void SaveProfileImmediate()
        {
            try
            {
                string json = JsonConvert.SerializeObject(Data, Formatting.Indented);
                File.WriteAllText(SaveFilePath, json);
                _dirty = false;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[PlayerProfileManager] Failed to save profile: {ex.Message}");
            }
        }

        // --- Resources ---

        public bool CanAfford(ResourceCost cost)
        {
            return Data.resources.Steel >= cost.Steel &&
                   Data.resources.Copper >= cost.Copper &&
                   Data.resources.Titanium >= cost.Titanium &&
                   Data.resources.Uranium >= cost.Uranium;
        }

        public bool TrySpendResources(ResourceCost cost)
        {
            if (!CanAfford(cost)) return false;
            Data.resources = Data.resources - cost;
            MarkDirty(immediate: true);
            return true;
        }

        public void AddResources(ResourceCost reward)
        {
            Data.resources = Data.resources + reward;
            MarkDirty(immediate: true);
        }

        // --- Shipyard Bounds & Upgrades ---

        public BoundsInt GetCurrentShipyardBounds()
        {
            int lvl = Mathf.Clamp(Data.volumeUpgradeLevel, 0, VolumeSizes.Length - 1);
            Vector3Int size = VolumeSizes[lvl];
            Vector3Int min = new Vector3Int(-(size.x / 2), -(size.y / 2), -(size.z / 2));
            return new BoundsInt(min, size);
        }

        public Vector3Int GetNextVolumeSize()
        {
            int next = Mathf.Min(Data.volumeUpgradeLevel + 1, VolumeSizes.Length - 1);
            return VolumeSizes[next];
        }

        public float GetBuildSpeedMultiplier()
        {
            int lvl = Mathf.Clamp(Data.buildSpeedUpgradeLevel, 0, BuildSpeedMultipliers.Length - 1);
            return BuildSpeedMultipliers[lvl];
        }

        public float GetNextBuildSpeedMultiplier()
        {
            int next = Mathf.Min(Data.buildSpeedUpgradeLevel + 1, BuildSpeedMultipliers.Length - 1);
            return BuildSpeedMultipliers[next];
        }

        public ResourceCost GetVolumeUpgradeCost()
        {
            int lvl = Data.volumeUpgradeLevel + 1;
            return new ResourceCost
            {
                Steel = 450 * lvl,
                Copper = 250 * lvl,
                Titanium = 150 * lvl,
                Uranium = 40 * lvl
            };
        }

        public ResourceCost GetBuildSpeedUpgradeCost()
        {
            int lvl = Data.buildSpeedUpgradeLevel + 1;
            return new ResourceCost
            {
                Steel = 350 * lvl,
                Copper = 300 * lvl,
                Titanium = 120 * lvl,
                Uranium = 50 * lvl
            };
        }

        public bool TryUpgradeShipyardVolume()
        {
            if (Data.volumeUpgradeLevel >= MaxUpgradeLevel) return false;
            var cost = GetVolumeUpgradeCost();
            if (!TrySpendResources(cost)) return false;

            Data.volumeUpgradeLevel++;
            BoundsInt bounds = GetCurrentShipyardBounds();
            MarkDirty(immediate: true);
            OnShipyardBoundsUpgraded?.Invoke(bounds);
            return true;
        }

        public bool TryUpgradeBuildSpeed()
        {
            if (Data.buildSpeedUpgradeLevel >= MaxUpgradeLevel) return false;
            var cost = GetBuildSpeedUpgradeCost();
            if (!TrySpendResources(cost)) return false;

            Data.buildSpeedUpgradeLevel++;
            MarkDirty(immediate: true);
            return true;
        }

        // --- Construction Queue & Active Hangar ---

        public float CalculateAdjustedBuildTime(float rawBuildTimeSeconds)
        {
            float clampedRaw = Mathf.Clamp(rawBuildTimeSeconds, MinPrototypeBuildTime, MaxPrototypeBuildTime);
            return Mathf.Max(5f, clampedRaw / GetBuildSpeedMultiplier());
        }

        public bool TryQueueShipConstruction(ShipBlueprint blueprint, ResourceCost cost, float rawBuildTimeSeconds)
        {
            if (blueprint == null || blueprint.Blocks == null || blueprint.Blocks.Count == 0)
                return false;

            if (!TrySpendResources(cost))
                return false;

            float duration = CalculateAdjustedBuildTime(rawBuildTimeSeconds);
            var order = new ConstructionOrder
            {
                orderId = Guid.NewGuid().ToString("N"),
                blueprintId = blueprint.BlueprintId,
                shipName = string.IsNullOrWhiteSpace(blueprint.ShipName) ? "Unnamed_Vessel" : blueprint.ShipName,
                shipClass = string.IsNullOrWhiteSpace(blueprint.ShipClass) ? "Corvette" : blueprint.ShipClass,
                totalDurationSeconds = duration,
                remainingSeconds = duration,
                costPaid = cost,
                blueprintJsonSnapshot = SerializeSnapshot(blueprint)
            };

            Data.constructionQueue.Add(order);
            MarkDirty(immediate: true);
            return true;
        }

        public bool CancelConstructionOrder(string orderId)
        {
            int idx = Data.constructionQueue.FindIndex(o => o.orderId == orderId);
            if (idx < 0) return false;

            var order = Data.constructionQueue[idx];
            Data.constructionQueue.RemoveAt(idx);
            Data.resources = Data.resources + order.costPaid;
            MarkDirty(immediate: true);
            return true;
        }

        private void TickConstructionQueue(float dt)
        {
            if (Data == null || Data.constructionQueue == null || Data.constructionQueue.Count == 0)
                return;

            var current = Data.constructionQueue[0];
            current.remainingSeconds -= dt;

            if (current.remainingSeconds <= 0f)
            {
                Data.constructionQueue.RemoveAt(0);
                var entry = new HangarShipEntry
                {
                    hangarId = Guid.NewGuid().ToString("N"),
                    blueprintId = current.blueprintId,
                    shipName = current.shipName,
                    shipClass = current.shipClass,
                    isDeployed = true,
                    blueprintJsonSnapshot = current.blueprintJsonSnapshot
                };
                Data.activeHangar.Add(entry);
                MarkDirty(immediate: true);
                OnShipConstructed?.Invoke(entry);
            }
            else if (!_dirty)
            {
                _dirty = true;
                _saveDebounceTimer = 3.0f;
            }
        }

        public void ToggleHangarDeployment(string hangarId)
        {
            var entry = Data.activeHangar.Find(h => h.hangarId == hangarId);
            if (entry == null) return;
            entry.isDeployed = !entry.isDeployed;
            MarkDirty(immediate: true);
        }

        public void ScrapHangarShip(string hangarId, ResourceCost originalCost)
        {
            int idx = Data.activeHangar.FindIndex(h => h.hangarId == hangarId);
            if (idx < 0) return;

            Data.activeHangar.RemoveAt(idx);
            var refund = new ResourceCost
            {
                Steel = originalCost.Steel / 2,
                Copper = originalCost.Copper / 2,
                Titanium = originalCost.Titanium / 2,
                Uranium = originalCost.Uranium / 2
            };
            Data.resources = Data.resources + refund;
            MarkDirty(immediate: true);
        }

        public List<ShipBlueprint> GetDeployedFleetBlueprints()
        {
            var list = new List<ShipBlueprint>();
            foreach (var entry in Data.activeHangar)
            {
                if (!entry.isDeployed) continue;
                var bp = DeserializeSnapshot(entry.blueprintJsonSnapshot);
                if (bp != null) list.Add(bp);
            }
            return list;
        }

        public void EnsureStarterHangarIfEmpty(List<ShipBlueprint> playerBlueprints)
        {
            if (Data.activeHangar.Count > 0 || Data.constructionQueue.Count > 0) return;
            if (playerBlueprints == null || playerBlueprints.Count == 0) return;

            int count = Mathf.Min(2, playerBlueprints.Count);
            for (int i = 0; i < count; i++)
            {
                var bp = playerBlueprints[i];
                Data.activeHangar.Add(new HangarShipEntry
                {
                    hangarId = Guid.NewGuid().ToString("N"),
                    blueprintId = bp.BlueprintId,
                    shipName = bp.ShipName,
                    shipClass = bp.ShipClass,
                    isDeployed = true,
                    blueprintJsonSnapshot = SerializeSnapshot(bp)
                });
            }
            MarkDirty(immediate: true);
        }

        public static ResourceCost ComputeBlueprintCost(ShipBlueprint bp, BlockCatalogSO catalog, out float buildTimeSeconds)
        {
            var total = new ResourceCost();
            buildTimeSeconds = 0f;
            if (bp == null || bp.Blocks == null || catalog == null) return total;

            catalog.InitializeLookup();
            foreach (var b in bp.Blocks)
            {
                if (catalog.TryGetBlock(b.BlockId, out var def))
                {
                    total = total + def.Cost;
                    buildTimeSeconds += def.BuildTimeSeconds;
                }
            }
            buildTimeSeconds = Mathf.Clamp(buildTimeSeconds, MinPrototypeBuildTime, MaxPrototypeBuildTime);
            return total;
        }

        public static string SerializeSnapshot(ShipBlueprint bp)
        {
            return bp == null ? "" : JsonConvert.SerializeObject(bp, Formatting.None);
        }

        public static ShipBlueprint DeserializeSnapshot(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                return JsonConvert.DeserializeObject<ShipBlueprint>(json);
            }
            catch
            {
                return null;
            }
        }
    }
}