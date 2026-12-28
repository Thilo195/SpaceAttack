using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using VoxelStarship.Combat;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.AI
{
    public enum SkirmishState
    {
        Initializing,
        Active,
        Victory,
        Defeat
    }

    [Serializable]
    public class SkirmishTelemetry
    {
        public int waveNumber;
        public string waveName;
        public float durationSeconds;
        public int playerShipsDeployed;
        public int playerShipsLost;
        public int enemyShipsSpawned;
        public int enemyShipsDestroyed;
        public float playerDamageDealt;
        public float enemyDamageDealt;
        public float playerAmmoConsumed;
        public ResourceCost rewardGranted;
    }

    public class SkirmishManager : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ShipCompiler shipCompiler;
        [SerializeField] private float fleetSpawnZDistance = 110f;
        [SerializeField] private float shipSpacing = 28f;

        public SkirmishState State { get; private set; } = SkirmishState.Initializing;
        public SkirmishTelemetry Telemetry { get; private set; } = new SkirmishTelemetry();

        public int PlayerShipsAlive => _playerUnits.Count;
        public int EnemyShipsAlive => _enemyUnits.Count;

        public event Action<SkirmishState, SkirmishTelemetry> OnSkirmishEnded;

        private readonly List<CombatUnit> _playerUnits = new List<CombatUnit>();
        private readonly List<CombatUnit> _enemyUnits = new List<CombatUnit>();
        private readonly Dictionary<CombatUnit, float> _lastKnownAmmo = new Dictionary<CombatUnit, float>();

        private IBlueprintRepository _repository;
        private List<ShipBlueprint> _enemyCatalog = new List<ShipBlueprint>();

        private void Awake()
        {
            if (shipCompiler == null)
                shipCompiler = FindAnyObjectByType<ShipCompiler>();

            _repository = new LocalBlueprintRepository();
        }

        private void OnEnable()
        {
            CombatDamageResolver.OnTeamDamageDealt += HandleTeamDamageDealt;
        }

        private void OnDisable()
        {
            CombatDamageResolver.OnTeamDamageDealt -= HandleTeamDamageDealt;
        }

        private async void Start()
        {
            int wave = PlayerProfileManager.Instance.Data.selectedSkirmishWave;
            await StartSkirmishAsync(wave);
        }

        private void Update()
        {
            if (State != SkirmishState.Active) return;

            Telemetry.durationSeconds += Time.deltaTime;
            TrackPlayerAmmoUsage();
            PruneDestroyedUnits();

            if (_enemyUnits.Count == 0 && Telemetry.enemyShipsSpawned > 0)
            {
                ConcludeSkirmish(victory: true);
            }
            else if (_playerUnits.Count == 0 && Telemetry.playerShipsDeployed > 0)
            {
                ConcludeSkirmish(victory: false);
            }
        }

        public async Task StartSkirmishAsync(int waveNumber)
        {
            ClearExistingUnits();

            State = SkirmishState.Initializing;
            waveNumber = Mathf.Clamp(waveNumber, 1, 4);
            PlayerProfileManager.Instance.Data.selectedSkirmishWave = waveNumber;

            Telemetry = new SkirmishTelemetry
            {
                waveNumber = waveNumber,
                waveName = GetWaveName(waveNumber)
            };

            _enemyCatalog = await _repository.GetEnemyFleetsAsync();
            var savedPlayerBlueprints = await _repository.GetPlayerBlueprintsAsync();

            PlayerProfileManager.Instance.EnsureStarterHangarIfEmpty(savedPlayerBlueprints);

            var playerFleet = PlayerProfileManager.Instance.GetDeployedFleetBlueprints();
            if (playerFleet.Count == 0 && savedPlayerBlueprints != null && savedPlayerBlueprints.Count > 0)
            {
                int fallbackCount = Mathf.Min(3, savedPlayerBlueprints.Count);
                for (int i = 0; i < fallbackCount; i++)
                    playerFleet.Add(savedPlayerBlueprints[i]);
            }

            SpawnFleetFormation(playerFleet, teamId: 0, zPos: -fleetSpawnZDistance, Quaternion.identity, isAI: false);
            Telemetry.playerShipsDeployed = _playerUnits.Count;

            var enemyWave = ComposeEnemyWave(waveNumber);
            SpawnFleetFormation(enemyWave, teamId: 1, zPos: fleetSpawnZDistance, Quaternion.Euler(0f, 180f, 0f), isAI: true);
            Telemetry.enemyShipsSpawned = _enemyUnits.Count;

            State = SkirmishState.Active;
        }

        public void RegisterSpawnedUnit(CombatUnit unit, bool isAI)
        {
            if (unit == null) return;

            if (isAI)
            {
                if (!_enemyUnits.Contains(unit))
                {
                    _enemyUnits.Add(unit);
                    Telemetry.enemyShipsSpawned++;
                }
            }
            else
            {
                if (!_playerUnits.Contains(unit))
                {
                    _playerUnits.Add(unit);
                    Telemetry.playerShipsDeployed++;
                    if (unit.Stats != null)
                        _lastKnownAmmo[unit] = unit.Stats.CurrentAmmo;
                }
            }

            if (State != SkirmishState.Active && _playerUnits.Count > 0 && _enemyUnits.Count > 0)
            {
                State = SkirmishState.Active;
            }
        }

        private void SpawnFleetFormation(List<ShipBlueprint> blueprints, int teamId, float zPos, Quaternion facing, bool isAI)
        {
            if (shipCompiler == null || blueprints == null || blueprints.Count == 0) return;

            int count = blueprints.Count;
            float startX = -((count - 1) * shipSpacing) * 0.5f;

            for (int i = 0; i < count; i++)
            {
                float x = startX + i * shipSpacing;
                float zOffset = (i % 2 == 0) ? 0f : (isAI ? 12f : -12f);
                Vector3 pos = new Vector3(x, 0f, zPos + zOffset);

                CompiledShip compiled = shipCompiler.CompileShip(blueprints[i], pos, facing, teamId);
                if (compiled == null) continue;

                var unit = compiled.GetComponent<CombatUnit>();
                if (unit == null) unit = compiled.gameObject.AddComponent<CombatUnit>();

                if (isAI)
                {
                    var ai = compiled.gameObject.AddComponent<AIShipController>();
                    ai.InitializeFromCompiledShip();
                    _enemyUnits.Add(unit);
                }
                else
                {
                    compiled.gameObject.AddComponent<StanceAutopilot>();
                    _playerUnits.Add(unit);
                    if (compiled.Stats != null)
                        _lastKnownAmmo[unit] = compiled.Stats.CurrentAmmo;
                }
            }
        }

        private List<ShipBlueprint> ComposeEnemyWave(int wave)
        {
            var result = new List<ShipBlueprint>();
            if (_enemyCatalog == null || _enemyCatalog.Count == 0) return result;

            ShipBlueprint fighter = FindEnemyByKeyword("Fighter") ?? _enemyCatalog[0];
            ShipBlueprint frigate = FindEnemyByKeyword("Frigate") ?? fighter;
            ShipBlueprint corvette = FindEnemyByKeyword("Missile") ?? FindEnemyByKeyword("Corvette") ?? frigate;
            ShipBlueprint cruiser = FindEnemyByKeyword("Cruiser") ?? FindEnemyByKeyword("Artillery") ?? frigate;

            switch (wave)
            {
                case 1:
                    result.Add(fighter);
                    result.Add(fighter);
                    result.Add(frigate);
                    break;
                case 2:
                    result.Add(fighter);
                    result.Add(fighter);
                    result.Add(frigate);
                    result.Add(corvette);
                    break;
                case 3:
                    result.Add(fighter);
                    result.Add(frigate);
                    result.Add(corvette);
                    result.Add(cruiser);
                    break;
                default:
                    result.Add(fighter);
                    result.Add(fighter);
                    result.Add(frigate);
                    result.Add(corvette);
                    result.Add(cruiser);
                    result.Add(cruiser);
                    break;
            }

            return result;
        }

        private ShipBlueprint FindEnemyByKeyword(string keyword)
        {
            foreach (var bp in _enemyCatalog)
            {
                if (bp != null && !string.IsNullOrEmpty(bp.ShipName) &&
                    bp.ShipName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    return bp;
            }
            return null;
        }

        private void HandleTeamDamageDealt(int attackerTeamId, float damage)
        {
            if (State != SkirmishState.Active) return;

            if (attackerTeamId == 0)
                Telemetry.playerDamageDealt += damage;
            else
                Telemetry.enemyDamageDealt += damage;
        }

        private void TrackPlayerAmmoUsage()
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                var unit = _playerUnits[i];
                if (unit == null || !unit.IsAlive || unit.Stats == null) continue;

                float currentAmmo = unit.Stats.CurrentAmmo;
                if (_lastKnownAmmo.TryGetValue(unit, out float prevAmmo))
                {
                    if (currentAmmo < prevAmmo)
                        Telemetry.playerAmmoConsumed += (prevAmmo - currentAmmo);
                }
                _lastKnownAmmo[unit] = currentAmmo;
            }
        }

        private void PruneDestroyedUnits()
        {
            for (int i = _playerUnits.Count - 1; i >= 0; i--)
            {
                if (_playerUnits[i] == null || !_playerUnits[i].IsAlive)
                {
                    _playerUnits.RemoveAt(i);
                    Telemetry.playerShipsLost++;
                }
            }

            for (int i = _enemyUnits.Count - 1; i >= 0; i--)
            {
                if (_enemyUnits[i] == null || !_enemyUnits[i].IsAlive)
                {
                    _enemyUnits.RemoveAt(i);
                    Telemetry.enemyShipsDestroyed++;
                }
            }
        }

        private void ConcludeSkirmish(bool victory)
        {
            State = victory ? SkirmishState.Victory : SkirmishState.Defeat;

            var profile = PlayerProfileManager.Instance;
            profile.Data.skirmishesPlayed++;

            int w = Telemetry.waveNumber;
            ResourceCost reward;
            if (victory)
            {
                profile.Data.skirmishesWon++;
                profile.Data.highestWaveCleared = Mathf.Max(profile.Data.highestWaveCleared, w);
                reward = new ResourceCost
                {
                    Steel = 350 + 200 * w,
                    Copper = 220 + 130 * w,
                    Titanium = 110 + 80 * w,
                    Uranium = 35 + 30 * w
                };
            }
            else
            {
                reward = new ResourceCost
                {
                    Steel = 100 + 40 * Telemetry.enemyShipsDestroyed,
                    Copper = 60 + 25 * Telemetry.enemyShipsDestroyed,
                    Titanium = 25 + 15 * Telemetry.enemyShipsDestroyed,
                    Uranium = 10 * Telemetry.enemyShipsDestroyed
                };
            }

            Telemetry.rewardGranted = reward;
            profile.AddResources(reward);

            OnSkirmishEnded?.Invoke(State, Telemetry);
        }

        private void ClearExistingUnits()
        {
            ShipAutopsyRegistry.Clear();
            var existing = new List<CombatUnit>(CombatUnit.AllUnits);
            foreach (var u in existing)
            {
                if (u != null) Destroy(u.gameObject);
            }
            _playerUnits.Clear();
            _enemyUnits.Clear();
            _lastKnownAmmo.Clear();
        }

        public static string GetWaveName(int wave)
        {
            return wave switch
            {
                1 => "Wave 1: Scout Patrol",
                2 => "Wave 2: Raider Flotilla",
                3 => "Wave 3: Assault Battlegroup",
                _ => "Wave 4: Dreadspire Armada"
            };
        }
    }
}