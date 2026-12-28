using System;
using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Compiler
{
    public class RuntimeBlockState
    {
        public int BlockIndex;
        public BlockDefinitionSO Definition;
        public Vector3Int[] OccupiedGridCells;
        /// <summary>Solid structural cells used for BFS connectivity (e.g. Gun Base y==0 layer for turrets so spinning barbettes don't weld separate hull plates).</summary>
        public Vector3Int[] StructuralCells;
        public Vector3 LocalCenterPos;
        public float MaxHp;
        public float CurrentHp;
        public float ArmorValue;
        public float RicochetAngleBonus;
        public Color32 OriginalColor;
        public int BakedVertexStart = -1;
        public int BakedVertexCount = 0;

        public float ShieldContribution;
        public float ThrustContribution;
        public float GyroTorqueContribution;
        public float PowerGenContribution;
        public float AmmoCapacityContribution;
        public float CargoCapacityContribution;
        public bool IsActiveCargoBay;
        public RuntimeAmmoPool LinkedAmmoPool;
        public RuntimeAmmoPool LinkedFuelPool;
        public bool FuelStarvedShutdown;

        // Optional dynamic runtime objects that blow off when this block is destroyed or severed
        public TurretMount LinkedTurret;
        public EngineThruster LinkedEngine;
        public GameObject LinkedReactorGlow;
        public float VolatileBlastRadiusMult = 1f;
        public bool HasVolatileDetonated;

        public bool IsDestroyed => CurrentHp <= 0.01f;
        public bool IsVolatileBlock => Definition != null
            && WeaponLogisticsSolver.ResolveDepotOrConveyorKind(Definition) != AmmoKind.Cargo
            && (
                Definition.IsVolatile
                || Definition.Category == BlockCategory.Reactor
                || Definition.Category == BlockCategory.AmmoDepot
            );
        public bool IsArmorBlock => Definition != null && (Definition.Category == BlockCategory.Hull || Definition.Category == BlockCategory.Slope);
        public bool IsCommandBlock => Definition != null && Definition.Category == BlockCategory.Cockpit;
        public bool IsVitalSystem => Definition != null && (
            Definition.Category == BlockCategory.Cockpit
            || Definition.Category == BlockCategory.Reactor
            || Definition.Category == BlockCategory.AmmoDepot
            || Definition.Category == BlockCategory.Shield
            || Definition.Category == BlockCategory.Engine
        );
    }

    /// <summary>
    /// Spatial voxel-backed armor, physical block destruction, BFS structural severing, and live
    /// 3D damage-hologram data layer sitting behind the single baked hull mesh.
    /// Keeps 1-mesh rendering performance while physically blowing holes out of the hull,
    /// severing disconnected wings/sections, destroying local turrets/engines, and driving the
    /// rotating 3D translucent Damage Hologram in CombatHUD.
    /// </summary>
    public class ShipVoxelDamageGrid : MonoBehaviour
    {
        private float _gridScale = 1f;
        private Vector3 _comOffset;
        private Quaternion _forwardAlign = Quaternion.identity;
        private Quaternion _invForwardAlign = Quaternion.identity;

        private readonly Dictionary<Vector3Int, RuntimeBlockState> _cellMap = new();
        private readonly Dictionary<Vector3Int, RuntimeBlockState> _structuralCellMap = new();
        private readonly List<RuntimeBlockState> _allBlocks = new();
        private readonly HashSet<RuntimeBlockState> _scratchVisited = new();
        private readonly Queue<RuntimeBlockState> _bfsQueue = new();

        private Mesh _bakedMesh;
        private MeshCollider _hullCollider;
        private MeshRenderer _hullRenderer;
        private Vector3[] _liveVertices;
        private Color32[] _liveVertexColors;
        private Color32[] _holoVertexColors;
        private Vector3 _lastBreachWorldPos;
        private bool _hasBrokenApart;

        public Func<Vector3> VelocityProvider;

        private bool _vertexColorsDirty;
        private bool _verticesDirty;
        private bool _colliderDirty;
        private float _colliderRefreshCooldown;
        private bool _holoDirty;

        private int _totalCommandBlocks;
        private int _aliveCommandBlocks;
        private float _initialEffectiveThrust;
        private float _remainingEffectiveThrust;
        private float _initialGyroTorque;
        private float _remainingGyroTorque;

        public int DestroyedBlockCount { get; private set; }
        public int DamagedBlockCount { get; private set; }
        public int TotalBlockCount => _allBlocks.Count;
        public int AliveBlockCount => Mathf.Max(0, _allBlocks.Count - DestroyedBlockCount);
        public float StructuralIntegrityFraction => _allBlocks.Count > 0 ? (float)AliveBlockCount / _allBlocks.Count : 0f;

        public Mesh BakedMesh => _bakedMesh;
        public Vector3[] LiveVertices => _liveVertices;
        public Color32[] HoloVertexColors => _holoVertexColors;
        public int HoloRevision { get; private set; }
        public ShipAutopsyReport AutopsyReport { get; private set; }
        private string _lastFatalCause;

        private bool _isProcessingInternalBlast;

        public event Action<Vector3, bool> OnBlockPhysicallyDestroyed;
        public event Action<Vector3, float> OnVolatileBlastDetonated;

        private static readonly Vector3Int[] CardinalOffsets =
        {
            Vector3Int.right, Vector3Int.left,
            Vector3Int.up, Vector3Int.down,
            Vector3Int.forward, Vector3Int.back
        };

        public void Initialize(
            float gridScale,
            Vector3 comOffset,
            Quaternion forwardAlign,
            Mesh bakedMesh,
            MeshCollider hullCollider,
            List<RuntimeBlockState> blocks,
            float initialEffectiveThrust)
        {
            _gridScale = Mathf.Max(0.01f, gridScale);
            _comOffset = comOffset;
            _forwardAlign = forwardAlign;
            _invForwardAlign = Quaternion.Inverse(forwardAlign);
            _bakedMesh = bakedMesh;
            _hullCollider = hullCollider;
            _hullRenderer = hullCollider != null ? hullCollider.GetComponent<MeshRenderer>() : GetComponentInChildren<MeshRenderer>();
            _initialEffectiveThrust = initialEffectiveThrust;
            _remainingEffectiveThrust = initialEffectiveThrust;
            _initialGyroTorque = 0f;
            _remainingGyroTorque = 0f;
            _hasBrokenApart = false;

            _cellMap.Clear();
            _structuralCellMap.Clear();
            _allBlocks.Clear();
            _totalCommandBlocks = 0;
            _aliveCommandBlocks = 0;
            DestroyedBlockCount = 0;
            DamagedBlockCount = 0;

            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    RuntimeBlockState b = blocks[i];
                    _allBlocks.Add(b);
                    if (b.IsCommandBlock)
                    {
                        _totalCommandBlocks++;
                        _aliveCommandBlocks++;
                    }
                    if (b.GyroTorqueContribution > 0.01f)
                    {
                        _initialGyroTorque += b.GyroTorqueContribution;
                        _remainingGyroTorque += b.GyroTorqueContribution;
                    }

                    if (b.OccupiedGridCells != null)
                    {
                        for (int c = 0; c < b.OccupiedGridCells.Length; c++)
                        {
                            _cellMap[b.OccupiedGridCells[c]] = b;
                        }
                    }

                    Vector3Int[] sCells = (b.StructuralCells != null && b.StructuralCells.Length > 0)
                        ? b.StructuralCells
                        : b.OccupiedGridCells;
                    b.StructuralCells = sCells;
                    if (sCells != null)
                    {
                        for (int c = 0; c < sCells.Length; c++)
                        {
                            _structuralCellMap[sCells[c]] = b;
                        }
                    }
                }
            }

            if (_bakedMesh != null && _bakedMesh.isReadable)
            {
                _liveVertices = _bakedMesh.vertices;
                _liveVertexColors = _bakedMesh.colors32;
                if (_liveVertexColors == null || _liveVertexColors.Length != _bakedMesh.vertexCount)
                {
                    _liveVertexColors = new Color32[_bakedMesh.vertexCount];
                    for (int i = 0; i < _liveVertexColors.Length; i++)
                        _liveVertexColors[i] = new Color32(180, 180, 180, 255);
                }

                _holoVertexColors = new Color32[_bakedMesh.vertexCount];
                for (int i = 0; i < _allBlocks.Count; i++)
                {
                    WriteHoloBlockColor(_allBlocks[i]);
                }
                HoloRevision++;

                InitializeAutopsyReport();
            }
        }

        private void InitializeAutopsyReport()
        {
            var stats = GetComponent<ShipStats>();
            var compiled = GetComponent<CompiledShip>();
            var report = new ShipAutopsyReport
            {
                ShipName = stats != null ? stats.ShipName : gameObject.name,
                BlueprintId = stats != null ? stats.BlueprintId : string.Empty,
                ShipClass = stats != null ? stats.ShipClass : "Vessel",
                TeamId = stats != null ? stats.TeamId : 0,
                SpawnBattleTime = Time.time,
                LastEventTime = 0f,
                PristineVertices = _bakedMesh.vertices,
                PristineNormals = _bakedMesh.normals,
                MergedTriangles = _bakedMesh.triangles,
                LocalBounds = compiled != null ? compiled.LocalBounds : _bakedMesh.bounds
            };

            for (int i = 0; i < _allBlocks.Count; i++)
            {
                RuntimeBlockState b = _allBlocks[i];
                var meta = new AutopsyBlockMeta
                {
                    BlockIndex = b.BlockIndex,
                    BlockId = b.Definition != null ? b.Definition.BlockId : string.Empty,
                    DisplayName = b.Definition != null ? b.Definition.DisplayName : "Block",
                    Category = b.Definition != null ? b.Definition.Category : BlockCategory.Hull,
                    MaxHp = b.MaxHp,
                    BakedVertexStart = b.BakedVertexStart,
                    BakedVertexCount = b.BakedVertexCount,
                    LocalCenterPos = b.LocalCenterPos,
                    OccupiedCells = b.OccupiedGridCells,
                    IsVitalSystem = b.IsVitalSystem,
                    IsVolatileBlock = b.IsVolatileBlock
                };
                report.Blocks.Add(meta);
                report.BlockByIndex[meta.BlockIndex] = meta;

                if (b.LinkedTurret != null)
                {
                    report.Turrets.Add(new AutopsyTurretMeta
                    {
                        BlockIndex = b.BlockIndex,
                        Definition = b.Definition,
                        LocalPosition = b.LinkedTurret.transform.localPosition,
                        LocalRotation = b.LinkedTurret.transform.localRotation,
                        LocalScale = b.LinkedTurret.transform.localScale
                    });
                }
            }

            AutopsyReport = report;
            ShipAutopsyRegistry.Register(report);
        }

        public string InferCauseOfDeath()
        {
            if (!string.IsNullOrEmpty(_lastFatalCause)) return _lastFatalCause;
            if (_totalCommandBlocks > 0 && _aliveCommandBlocks <= 0) return "Command Bridge Destroyed";
            if (StructuralIntegrityFraction < 0.25f) return "Structural Collapse (<25% Integrity)";
            return "Hull Breach";
        }

        private void LateUpdate()
        {
            if (_colliderRefreshCooldown > 0f)
                _colliderRefreshCooldown -= Time.deltaTime;

            if (_bakedMesh == null) return;

            if (_verticesDirty && _liveVertices != null)
            {
                _bakedMesh.vertices = _liveVertices;
                _bakedMesh.RecalculateBounds();
                _verticesDirty = false;
                _colliderDirty = true;
                _holoDirty = true;
            }

            if (_vertexColorsDirty && _liveVertexColors != null)
            {
                _bakedMesh.colors32 = _liveVertexColors;
                _vertexColorsDirty = false;
            }

            if (_holoDirty)
            {
                HoloRevision++;
                _holoDirty = false;
            }

            // Throttle MeshCollider re-cooking to at most ~6 times/sec so heavy salvos stay silky smooth
            if (_colliderDirty && _colliderRefreshCooldown <= 0f && _hullCollider != null && _hullCollider.enabled)
            {
                _hullCollider.sharedMesh = null;
                _hullCollider.sharedMesh = _bakedMesh;
                _colliderDirty = false;
                _colliderRefreshCooldown = 0.16f;
            }
        }

        public Vector3Int WorldToBlueprintCell(Vector3 worldPos)
        {
            Vector3 shipLocal = transform.InverseTransformPoint(worldPos);
            Vector3 rawGridWorld = (_invForwardAlign * shipLocal) + _comOffset;
            return GridMath.WorldToGrid(rawGridWorld, _gridScale);
        }

        /// <summary>
        /// Picks a guaranteed-intact physical block on this ship for an incoming weapon to aim at,
        /// preventing shots from sailing through empty bounding-box air (e.g. above a flat Star Destroyer wedge)
        /// or repeatedly shooting through an already-destroyed hull crater!
        /// When preferredWorldDir is provided (e.g. for Fixed ±10° Laser Cannons), strongly prefers intact blocks
        /// lying closest to that forward firing axis so fixed weapons always find a valid block inside their narrow cone.
        /// </summary>
        public RuntimeBlockState PickIntactAimBlock(Vector3 fromWorldPos, int turretSeed, Vector3? preferredWorldDir = null)
        {
            if (_allBlocks.Count == 0) return null;

            Vector3 fromLocal = transform.InverseTransformPoint(fromWorldPos);
            bool hasPrefDir = preferredWorldDir.HasValue && preferredWorldDir.Value.sqrMagnitude > 0.001f;
            Vector3 prefLocalDir = hasPrefDir
                ? transform.InverseTransformDirection(preferredWorldDir.Value.normalized).normalized
                : Vector3.zero;

            RuntimeBlockState bestBlock = null;
            float bestScore = float.NegativeInfinity;

            int count = _allBlocks.Count;
            // For huge capital ships, stride lightly with per-turret offset so aiming stays O(1)-fast
            int step = count > 96 ? Mathf.Max(1, count / 64) : 1;
            int start = Mathf.Abs(turretSeed) % step;

            for (int i = start; i < count; i += step)
            {
                RuntimeBlockState b = _allBlocks[i];
                if (b == null || b.IsDestroyed) continue;

                Vector3 toBlock = b.LocalCenterPos - fromLocal;
                float distToShooter = toBlock.magnitude;
                float distFromCore = b.LocalCenterPos.magnitude;

                float score;
                if (hasPrefDir && distToShooter > 0.01f)
                {
                    // Fixed ±10° weapons: prioritize intact blocks directly along the barrel's forward axis!
                    float alignment = Vector3.Dot(toBlock / distToShooter, prefLocalDir);
                    score = alignment * 120f - distToShooter * 0.08f;
                    if (b.BakedVertexCount > 0) score += 1.5f;
                    if (b.IsVitalSystem) score += 0.8f;
                }
                else
                {
                    // 360° turrets: prefer solid core & facing side with slight per-turret spread
                    score = -distFromCore * 0.45f - distToShooter * 0.25f;
                    if (b.IsVitalSystem) score += 2.2f;
                    if (b.BakedVertexCount > 0) score += 1.5f;

                    int h = (i * 73856093) ^ (turretSeed * 19349663);
                    float jitter = ((h & 0xFF) / 255f) * 3.5f;
                    score += jitter;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestBlock = b;
                }
            }

            // Fallback full scan if strided scan missed the last few surviving blocks
            if (bestBlock == null && step > 1)
            {
                for (int i = 0; i < count; i++)
                {
                    if (_allBlocks[i] != null && !_allBlocks[i].IsDestroyed)
                        return _allBlocks[i];
                }
            }

            return bestBlock;
        }

        /// <summary>
        /// Returns the world-space position of an intact block closest to the ship's living center of mass,
        /// so nose-aiming ships (e.g. Fixed ±10° Lasers) point straight at real hull instead of empty air.
        /// </summary>
        public Vector3 GetLivingAimCenterWorld()
        {
            Vector3 sum = Vector3.zero;
            int aliveCount = 0;
            for (int i = 0; i < _allBlocks.Count; i++)
            {
                RuntimeBlockState b = _allBlocks[i];
                if (b != null && !b.IsDestroyed)
                {
                    sum += b.LocalCenterPos;
                    aliveCount++;
                }
            }

            if (aliveCount == 0) return transform.position;
            Vector3 avgLocal = sum / aliveCount;

            // Snap to the nearest actual intact block so even hollow/U-shaped ships return solid hull
            RuntimeBlockState nearest = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < _allBlocks.Count; i++)
            {
                RuntimeBlockState b = _allBlocks[i];
                if (b == null || b.IsDestroyed) continue;
                float dSqr = (b.LocalCenterPos - avgLocal).sqrMagnitude;
                if (dSqr < bestSqr)
                {
                    bestSqr = dSqr;
                    nearest = b;
                }
            }

            return nearest != null
                ? transform.TransformPoint(nearest.LocalCenterPos)
                : transform.TransformPoint(avgLocal);
        }

        /// <summary>
        /// Resolves the exact intact block struck at hitPoint. If the outer armor cell at hitPoint was already
        /// breached/destroyed, steps inward along incomingDir through the hole to strike whatever lies behind it.
        /// </summary>
        public RuntimeBlockState ResolveStruckBlock(Vector3 hitPoint, Vector3 hitNormal, Vector3 incomingDir, out bool passedThroughBreach)
        {
            passedThroughBreach = false;
            Vector3 dir = incomingDir.sqrMagnitude > 0.0001f ? incomingDir.normalized : -hitNormal.normalized;

            Vector3 entryPoint = hitPoint - hitNormal.normalized * (_gridScale * 0.14f);
            Vector3Int entryCell = WorldToBlueprintCell(entryPoint);

            if (_cellMap.TryGetValue(entryCell, out RuntimeBlockState direct))
            {
                if (!direct.IsDestroyed) return direct;
                passedThroughBreach = true;
            }
            else
            {
                for (int d = 0; d < CardinalOffsets.Length; d++)
                {
                    if (_cellMap.TryGetValue(entryCell + CardinalOffsets[d], out RuntimeBlockState adj) && !adj.IsDestroyed)
                        return adj;
                }
            }

            // Step inward along the shell trajectory through breached/empty cells
            float stepSize = _gridScale * 0.65f;
            for (int step = 1; step <= 16; step++)
            {
                Vector3 probe = entryPoint + dir * (step * stepSize);
                Vector3Int cell = WorldToBlueprintCell(probe);
                if (_cellMap.TryGetValue(cell, out RuntimeBlockState candidate))
                {
                    if (!candidate.IsDestroyed)
                        return candidate;
                    passedThroughBreach = true;
                }
            }

            return direct;
        }

        /// <summary>
        /// Evaluates how much intact armor/structural citadel plating lies along the ray between the hull hit point
        /// and an internal critical component (Reactor / Ammo Depot). Intact armor absorbs penetration;
        /// blown-out/destroyed blocks offer zero protection!
        /// </summary>
        public float ComputePenetrationCostAlongSegment(Vector3 worldStart, Vector3 worldEnd, RuntimeBlockState excludeInitialBlock = null)
        {
            Vector3 seg = worldEnd - worldStart;
            float dist = seg.magnitude;
            if (dist <= 0.05f) return 0f;

            Vector3 dir = seg / dist;
            float step = _gridScale * 0.45f;
            int steps = Mathf.Clamp(Mathf.CeilToInt(dist / step), 1, 24);

            _scratchVisited.Clear();
            if (excludeInitialBlock != null) _scratchVisited.Add(excludeInitialBlock);

            float totalPenCost = 0f;

            for (int i = 0; i <= steps; i++)
            {
                Vector3 p = worldStart + dir * Mathf.Min(dist, i * step);
                Vector3Int cell = WorldToBlueprintCell(p);
                if (!_cellMap.TryGetValue(cell, out RuntimeBlockState block)) continue;
                if (block.IsDestroyed) continue;
                if (!_scratchVisited.Add(block)) continue;

                if (block.Definition != null && (block.Definition.Category == BlockCategory.Reactor || block.Definition.Category == BlockCategory.AmmoDepot))
                    continue;

                // Intact armor plating strongly blocks internal penetration; blown-out holes offer 0 protection!
                totalPenCost += block.IsArmorBlock
                    ? (2.4f + block.ArmorValue * 0.095f)
                    : (1.1f + block.ArmorValue * 0.05f);
            }

            return totalPenCost;
        }

        /// <summary>
        /// Applies localized damage to the struck block, chars its baked mesh & updates the 3D hologram.
        /// When a block's HP reaches 0, physically blows it out of the hull mesh, destroys any attached
        /// turret/engine, and runs BFS structural severing to break off any newly disconnected ship sections!
        /// </summary>
        public float ApplyLocalizedBlockDamage(RuntimeBlockState block, float damage, ShipStats stats)
        {
            if (block == null || damage <= 0f || stats == null || stats.IsDestroyed)
                return damage;

            bool wasUntouched = block.CurrentHp >= block.MaxHp - 0.01f;
            bool wasAlive = !block.IsDestroyed;

            block.CurrentHp = Mathf.Max(0f, block.CurrentHp - damage);

            if (wasUntouched && block.CurrentHp < block.MaxHp - 0.01f)
            {
                DamagedBlockCount++;
            }

            UpdateBlockScorchColor(block);
            WriteHoloBlockColor(block);
            _holoDirty = true;
            AutopsyReport?.RecordBlockDamage(block.BlockIndex, damage, block.IsDestroyed, wasSevered: false);

            float structuralMult = block.IsVitalSystem ? 1.35f : 1.0f;

            if (wasAlive && block.IsDestroyed)
            {
                _lastBreachWorldPos = transform.TransformPoint(block.LocalCenterPos);
                PhysicallyDestroyBlock(block, stats, isSevered: false);

                // Run live structural severing BFS so ANY disconnected section physically shears off into a tumbling wreckage hulk!
                if (!stats.IsDestroyed)
                {
                    SeverDisconnectedSections(stats);
                }

                // If ship loses > 75% of its structural blocks, it breaks apart completely
                if (!stats.IsDestroyed && StructuralIntegrityFraction < 0.25f)
                {
                    _lastFatalCause = "Structural Collapse (<25% Hull Remaining)";
                    stats.ApplyHullDamage(stats.CurrentHull + 100f);
                }
            }

            return damage * structuralMult;
        }

        private void PhysicallyDestroyBlock(RuntimeBlockState block, ShipStats stats, bool isSevered)
        {
            DestroyedBlockCount++;
            block.CurrentHp = 0f;

            // 1. Physically collapse this block's baked mesh vertices so a real 3D hole is blown out of the ship!
            if (_liveVertices != null && block.BakedVertexStart >= 0 && block.BakedVertexCount > 0)
            {
                int end = Mathf.Min(_liveVertices.Length, block.BakedVertexStart + block.BakedVertexCount);
                for (int i = block.BakedVertexStart; i < end; i++)
                {
                    _liveVertices[i] = Vector3.zero;
                }
                _verticesDirty = true;
            }

            WriteHoloBlockColor(block);
            _holoDirty = true;

            // 2. Physically blow off attached dynamic Turret or Engine
            if (block.LinkedTurret != null)
            {
                block.LinkedTurret.PowerEfficiency = 0f;
                block.LinkedTurret.gameObject.SetActive(false);
            }
            if (block.LinkedEngine != null)
            {
                block.LinkedEngine.EffectiveOutputMultiplier = 0f;
                block.LinkedEngine.SetThrottle(0f);
                block.LinkedEngine.gameObject.SetActive(false);
            }

            // 3. Emit world-space debris/explosion callback & record autopsy milestone
            Vector3 worldPos = transform.TransformPoint(block.LocalCenterPos);
            OnBlockPhysicallyDestroyed?.Invoke(worldPos, isSevered);

            if (AutopsyReport != null)
            {
                AutopsyReport.RecordBlockDamage(block.BlockIndex, 0f, destroyedNow: true, wasSevered: isSevered);
                if (!isSevered && (block.IsVitalSystem || block.Definition?.Category == BlockCategory.Weapon))
                {
                    string bName = block.Definition != null ? block.Definition.DisplayName : "Module";
                    AutopsyReport.RecordEvent(new AutopsyEvent
                    {
                        Type = AutopsyEventType.BlockDestroyed,
                        LocalHitPos = block.LocalCenterPos,
                        BlockIndex = block.BlockIndex,
                        Summary = $"{bName} destroyed"
                    });
                }
            }

            // 3B. Volatile collateral AoE explosion when a Reactor or Ammo/Rocket Depot is destroyed!
            if (block.LinkedReactorGlow != null)
            {
                if (Application.isPlaying) Destroy(block.LinkedReactorGlow);
                else DestroyImmediate(block.LinkedReactorGlow);
                block.LinkedReactorGlow = null;
            }

            if (!isSevered && block.IsVolatileBlock && !block.HasVolatileDetonated)
            {
                block.HasVolatileDetonated = true;
                bool isReactor = block.Definition.Category == BlockCategory.Reactor;
                int vol = block.Definition != null
                    ? Mathf.Max(1, block.Definition.Dimensions.x * block.Definition.Dimensions.y * block.Definition.Dimensions.z)
                    : 1;
                float dimRadius = Mathf.Pow(vol, 1f / 3f);
                float baseRadius = isReactor
                    ? (5.5f + dimRadius * 2.2f + Mathf.Sqrt(vol) * 0.55f) * _gridScale
                    : 4.6f * _gridScale;
                float blastRadius = baseRadius * Mathf.Clamp(block.VolatileBlastRadiusMult, 0.45f, 1.5f);
                float centerDmg = isReactor
                    ? 950f * Mathf.Pow(vol, 0.42f)
                    : 340f;
                _lastFatalCause = isReactor ? "Reactor Chain Detonation" : "Ammo Depot Cook-Off";
                ApplyInternalBlast(worldPos, blastRadius, centerDmg, stats, sourceBlock: block);
            }

            // 4. Degrade live ship systems owned by this destroyed block
            if (block.ShieldContribution > 0.01f)
            {
                stats.MaxShield = Mathf.Max(0f, stats.MaxShield - block.ShieldContribution);
                stats.CurrentShield = Mathf.Min(stats.CurrentShield, stats.MaxShield);
                stats.ShieldRegenPerSec = stats.MaxShield * 0.05f * stats.CommandEfficiency;
            }

            if (block.PowerGenContribution > 0.01f && !block.FuelStarvedShutdown)
            {
                stats.PowerRegenPerSec = Mathf.Max(0f, stats.PowerRegenPerSec - block.PowerGenContribution);
            }

            if (block.AmmoCapacityContribution > 0.01f)
            {
                block.LinkedAmmoPool?.OnDepotDestroyed(block.AmmoCapacityContribution);
                AmmoKind kind = WeaponLogisticsSolver.ResolveDepotOrConveyorKind(block.Definition);
                if (kind == AmmoKind.Fuel)
                {
                    stats.MaxFuel = Mathf.Max(0f, stats.MaxFuel - block.AmmoCapacityContribution);
                    stats.CurrentFuel = Mathf.Min(stats.CurrentFuel, stats.MaxFuel);
                }
                else if (kind != AmmoKind.Cargo)
                {
                    stats.MaxAmmo = Mathf.Max(0f, stats.MaxAmmo - block.AmmoCapacityContribution);
                    stats.CurrentAmmo = Mathf.Min(stats.CurrentAmmo, stats.MaxAmmo);
                }
            }

            if (block.CargoCapacityContribution > 0.01f)
            {
                block.LinkedAmmoPool?.OnDepotDestroyed(block.CargoCapacityContribution);
                stats.MaxCargo = Mathf.Max(0f, stats.MaxCargo - block.CargoCapacityContribution);
                stats.CurrentCargo = Mathf.Min(stats.CurrentCargo, stats.MaxCargo);
            }

            if (block.IsActiveCargoBay)
            {
                stats.ActiveCargoBayCount = Mathf.Max(0, stats.ActiveCargoBayCount - 1);
            }

            if (block.ThrustContribution > 0.01f && _initialEffectiveThrust > 0.01f)
            {
                _remainingEffectiveThrust = Mathf.Max(0f, _remainingEffectiveThrust - block.ThrustContribution);
                float thrustRatio = Mathf.Clamp01(_remainingEffectiveThrust / _initialEffectiveThrust);
                stats.EffectiveThrust = _remainingEffectiveThrust;
                stats.MaxSpeed *= thrustRatio > 0.01f ? Mathf.Lerp(0.45f, 1f, thrustRatio) : 0f;
                stats.ForwardAccel *= thrustRatio;
                stats.TurnRateDegPerSec *= thrustRatio;
                stats.BrakingDecel *= thrustRatio;
            }

            if (block.GyroTorqueContribution > 0.01f && _initialGyroTorque > 0.01f)
            {
                float prevGyro = _remainingGyroTorque;
                _remainingGyroTorque = Mathf.Max(0f, _remainingGyroTorque - block.GyroTorqueContribution);
                stats.EffectiveGyroTorque = _remainingGyroTorque;
                if (prevGyro > 0.01f)
                {
                    float lossFrac = (prevGyro - _remainingGyroTorque) / (_initialGyroTorque + _initialEffectiveThrust * 0.7f);
                    stats.TurnRateDegPerSec = Mathf.Max(4f, stats.TurnRateDegPerSec * (1f - Mathf.Clamp(lossFrac, 0f, 0.75f)));
                }
            }

            if (block.IsCommandBlock && _totalCommandBlocks > 0)
            {
                _aliveCommandBlocks = Mathf.Max(0, _aliveCommandBlocks - 1);
                if (_aliveCommandBlocks == 0 && !stats.IsDestroyed)
                {
                    _lastFatalCause = "Command Bridge Destroyed";
                    stats.ApplyHullDamage(stats.CurrentHull + 100f);
                }
            }
        }

        /// <summary>
        /// Detonates an internal collateral AoE explosion (from a Reactor or Ammo/Rocket Depot),
        /// blowing a physical crater out of surrounding blocks, scorching neighbors, and chain-detonating
        /// adjacent volatile blocks!
        /// </summary>
        public void ApplyInternalBlast(Vector3 worldCenter, float blastRadius, float centerDamage, ShipStats stats, RuntimeBlockState sourceBlock = null)
        {
            if (stats == null || stats.IsDestroyed || blastRadius <= 0.1f || centerDamage <= 0f)
                return;

            OnVolatileBlastDetonated?.Invoke(worldCenter, blastRadius);

            if (AutopsyReport != null)
            {
                string srcName = sourceBlock?.Definition != null ? sourceBlock.Definition.DisplayName : "Volatile Core";
                AutopsyReport.RecordEvent(new AutopsyEvent
                {
                    Type = AutopsyEventType.VolatileDetonation,
                    LocalHitPos = transform.InverseTransformPoint(worldCenter),
                    Damage = centerDamage,
                    BlastRadius = blastRadius,
                    BlockIndex = sourceBlock != null ? sourceBlock.BlockIndex : -1,
                    Summary = $"VOLATILE BLAST: {srcName} ({centerDamage:0} AoE, {blastRadius:0.#}m)"
                });
            }

            bool wasTopLevel = !_isProcessingInternalBlast;
            _isProcessingInternalBlast = true;

            try
            {
                float rSqr = blastRadius * blastRadius;
                var targets = new List<(RuntimeBlockState block, float dmg)>();

                for (int i = 0; i < _allBlocks.Count; i++)
                {
                    RuntimeBlockState b = _allBlocks[i];
                    if (b == null || b == sourceBlock || b.IsDestroyed) continue;

                    Vector3 bWorld = transform.TransformPoint(b.LocalCenterPos);
                    float dSqr = (bWorld - worldCenter).sqrMagnitude;
                    if (dSqr > rSqr) continue;

                    float dist = Mathf.Sqrt(dSqr);
                    float falloff = Mathf.Clamp01(1f - (dist / blastRadius));
                    // Strong collateral falloff so immediately adjacent blocks are shredded
                    float dmg = centerDamage * Mathf.Lerp(0.35f, 1.0f, falloff * falloff);
                    targets.Add((b, dmg));
                }

                float totalCollateralHullDmg = 0f;
                for (int i = 0; i < targets.Count; i++)
                {
                    RuntimeBlockState b = targets[i].block;
                    if (b.IsDestroyed) continue;

                    bool wasUntouched = b.CurrentHp >= b.MaxHp - 0.01f;
                    b.CurrentHp = Mathf.Max(0f, b.CurrentHp - targets[i].dmg);
                    if (wasUntouched && b.CurrentHp < b.MaxHp - 0.01f) DamagedBlockCount++;

                    UpdateBlockScorchColor(b);
                    WriteHoloBlockColor(b);
                    _holoDirty = true;
                    AutopsyReport?.RecordBlockDamage(b.BlockIndex, targets[i].dmg, b.IsDestroyed, wasSevered: false);
                    totalCollateralHullDmg += targets[i].dmg * 0.65f;

                    if (b.IsDestroyed)
                    {
                        PhysicallyDestroyBlock(b, stats, isSevered: false);
                    }
                }

                if (totalCollateralHullDmg > 0f && !stats.IsDestroyed)
                {
                    stats.ApplyHullDamage(totalCollateralHullDmg);
                }

                if (wasTopLevel && !stats.IsDestroyed)
                {
                    _lastBreachWorldPos = worldCenter;
                    SeverDisconnectedSections(stats);
                }
            }
            finally
            {
                if (wasTopLevel) _isProcessingInternalBlast = false;
            }
        }

        private void SeverDisconnectedSections(ShipStats stats)
        {
            _scratchVisited.Clear();
            var components = new List<List<RuntimeBlockState>>(4);

            // 1. Partition ALL surviving blocks into 6-neighbor structurally connected components
            for (int i = 0; i < _allBlocks.Count; i++)
            {
                RuntimeBlockState seed = _allBlocks[i];
                if (seed == null || seed.IsDestroyed || !_scratchVisited.Add(seed)) continue;

                var comp = new List<RuntimeBlockState>();
                _bfsQueue.Clear();
                _bfsQueue.Enqueue(seed);

                while (_bfsQueue.Count > 0)
                {
                    RuntimeBlockState cur = _bfsQueue.Dequeue();
                    comp.Add(cur);

                    Vector3Int[] cells = cur.StructuralCells ?? cur.OccupiedGridCells;
                    if (cells == null) continue;

                    for (int c = 0; c < cells.Length; c++)
                    {
                        Vector3Int cell = cells[c];
                        for (int d = 0; d < CardinalOffsets.Length; d++)
                        {
                            if (_structuralCellMap.TryGetValue(cell + CardinalOffsets[d], out RuntimeBlockState nb)
                                && !nb.IsDestroyed
                                && _scratchVisited.Add(nb))
                            {
                                _bfsQueue.Enqueue(nb);
                            }
                        }
                    }
                }

                components.Add(comp);
            }

            // Still one contiguous ship — nothing sheared apart!
            if (components.Count <= 1) return;

            // 2. Pick the SINGLE primary surviving component to remain the living ship.
            //    Prefers components with a Command Bridge/Cockpit -> highest CP -> most blocks.
            //    This ensures a ship with 2 bridges cut cleanly in half actually breaks into 2 separate pieces!
            int primaryIdx = 0;
            int bestHasCmd = -1;
            int bestCp = -1;
            int bestCount = -1;

            for (int c = 0; c < components.Count; c++)
            {
                List<RuntimeBlockState> comp = components[c];
                int hasCmd = 0;
                int cpSum = 0;
                for (int j = 0; j < comp.Count; j++)
                {
                    if (comp[j].IsCommandBlock) hasCmd = 1;
                    if (comp[j].Definition != null) cpSum += comp[j].Definition.CommandPointGeneration;
                }

                if (hasCmd > bestHasCmd
                    || (hasCmd == bestHasCmd && cpSum > bestCp)
                    || (hasCmd == bestHasCmd && cpSum == bestCp && comp.Count > bestCount))
                {
                    primaryIdx = c;
                    bestHasCmd = hasCmd;
                    bestCp = cpSum;
                    bestCount = comp.Count;
                }
            }

            Vector3 shipVel = VelocityProvider != null ? VelocityProvider() : Vector3.zero;
            Material[] hullMats = _hullRenderer != null ? _hullRenderer.sharedMaterials : null;
            Vector3 breachRef = _lastBreachWorldPos.sqrMagnitude > 0.001f ? _lastBreachWorldPos : transform.position;

            // 3. Physically shear EVERY secondary disconnected component into a tumbling 3D wreckage hulk!
            float severedHpLoss = 0f;
            for (int c = 0; c < components.Count; c++)
            {
                if (c == primaryIdx) continue;
                List<RuntimeBlockState> detached = components[c];
                if (detached.Count == 0) continue;

                // Spawn tumbling wreckage hulk BEFORE collapsing vertices on the living ship
                ShipWreckageHulk hulk = ShipWreckageHulk.SpawnFromBlocks(
                    transform,
                    _bakedMesh,
                    hullMats,
                    _liveVertices,
                    _liveVertexColors,
                    detached,
                    shipVel,
                    breachRef,
                    lifetimeSeconds: 22f
                );

                // Emit a crisp shear-line spark flash between the breach and the breaking section
                if (hulk != null)
                {
                    Vector3 shearPoint = Vector3.Lerp(breachRef, hulk.transform.position, 0.35f);
                    OnBlockPhysicallyDestroyed?.Invoke(shearPoint, false);
                    AutopsyReport?.RecordEvent(new AutopsyEvent
                    {
                        Type = AutopsyEventType.SectionSevered,
                        LocalHitPos = transform.InverseTransformPoint(shearPoint),
                        Summary = $"Hull sheared apart ({detached.Count} blocks severed)"
                    });
                }

                for (int j = 0; j < detached.Count; j++)
                {
                    RuntimeBlockState b = detached[j];
                    severedHpLoss += b.CurrentHp * 0.45f;
                    PhysicallyDestroyBlock(b, stats, isSevered: true);
                }
            }

            // Force immediate MeshCollider update so shots fly straight through the sheared gap
            _colliderRefreshCooldown = 0f;

            if (severedHpLoss > 0f && !stats.IsDestroyed)
            {
                stats.ApplyHullDamage(severedHpLoss);
            }
        }

        /// <summary>
        /// Splits all remaining intact hull blocks of a dying ship into 2-4 physically tumbling
        /// wreckage hulks along fracture planes so ships break apart dramatically instead of vanishing!
        /// </summary>
        public void BreakApartIntoWreckage(Vector3 shipVelocity)
        {
            if (_hasBrokenApart || _bakedMesh == null || _liveVertices == null) return;
            _hasBrokenApart = true;

            var alive = new List<RuntimeBlockState>(_allBlocks.Count);
            Vector3 centerSum = Vector3.zero;
            for (int i = 0; i < _allBlocks.Count; i++)
            {
                RuntimeBlockState b = _allBlocks[i];
                if (b != null && !b.IsDestroyed)
                {
                    alive.Add(b);
                    centerSum += b.LocalCenterPos;
                }
            }

            if (alive.Count == 0) return;

            Vector3 meanLocal = centerSum / alive.Count;
            Material[] hullMats = _hullRenderer != null ? _hullRenderer.sharedMaterials : null;
            Vector3 shipCenterWorld = transform.position;

            if (alive.Count <= 3)
            {
                ShipWreckageHulk.SpawnFromBlocks(
                    transform, _bakedMesh, hullMats, _liveVertices, _liveVertexColors,
                    alive, shipVelocity, shipCenterWorld, lifetimeSeconds: 18f);
                return;
            }

            // Split remaining hull along 1 or 2 fracture planes into 2-4 dramatic drifting pieces
            Vector3 plane1Normal = new Vector3(UnityEngine.Random.Range(-1f, 1f), UnityEngine.Random.Range(-0.25f, 0.25f), UnityEngine.Random.Range(-1f, 1f)).normalized;
            if (plane1Normal.sqrMagnitude < 0.01f) plane1Normal = Vector3.forward;
            Vector3 plane2Normal = Vector3.Cross(plane1Normal, Vector3.up).normalized;
            if (plane2Normal.sqrMagnitude < 0.01f) plane2Normal = Vector3.right;

            bool splitFourWays = alive.Count >= 14;
            var buckets = new List<RuntimeBlockState>[splitFourWays ? 4 : 2];
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new List<RuntimeBlockState>();

            for (int i = 0; i < alive.Count; i++)
            {
                Vector3 rel = alive[i].LocalCenterPos - meanLocal;
                int b1 = Vector3.Dot(rel, plane1Normal) >= 0f ? 1 : 0;
                int idx = splitFourWays ? (b1 * 2 + (Vector3.Dot(rel, plane2Normal) >= 0f ? 1 : 0)) : b1;
                buckets[idx].Add(alive[i]);
            }

            for (int i = 0; i < buckets.Length; i++)
            {
                if (buckets[i].Count == 0) continue;
                ShipWreckageHulk.SpawnFromBlocks(
                    transform,
                    _bakedMesh,
                    hullMats,
                    _liveVertices,
                    _liveVertexColors,
                    buckets[i],
                    shipVelocity,
                    shipCenterWorld,
                    lifetimeSeconds: 20f
                );
            }
        }

        private void UpdateBlockScorchColor(RuntimeBlockState block)
        {
            if (_liveVertexColors == null || block.BakedVertexStart < 0 || block.BakedVertexCount <= 0)
                return;

            int end = Mathf.Min(_liveVertexColors.Length, block.BakedVertexStart + block.BakedVertexCount);
            float hpFrac = block.MaxHp > 0f ? Mathf.Clamp01(block.CurrentHp / block.MaxHp) : 0f;

            Color orig = block.OriginalColor;
            Color target = block.IsDestroyed
                ? new Color(0.08f, 0.05f, 0.04f, 1f)
                : Color.Lerp(new Color(0.24f, 0.12f, 0.08f, 1f), orig, hpFrac);

            Color32 c32 = target;
            for (int i = block.BakedVertexStart; i < end; i++)
            {
                _liveVertexColors[i] = c32;
            }
            _vertexColorsDirty = true;
        }

        private ShipStats _cachedStats;
        private readonly HashSet<RuntimeAmmoPool> _seenFuelPools = new();

        private void Update()
        {
            if (_allBlocks.Count == 0) return;
            if (_cachedStats == null) _cachedStats = GetComponent<ShipStats>();
            if (_cachedStats == null || _cachedStats.IsDestroyed) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            _seenFuelPools.Clear();
            float liveFuelRemaining = 0f;
            bool hasFuelPools = false;

            for (int i = 0; i < _allBlocks.Count; i++)
            {
                RuntimeBlockState b = _allBlocks[i];
                if (b == null || b.IsDestroyed || b.LinkedFuelPool == null) continue;

                hasFuelPools = true;
                if (_seenFuelPools.Add(b.LinkedFuelPool))
                {
                    liveFuelRemaining += b.LinkedFuelPool.CurrentAmmo;
                }

                if (b.PowerGenContribution > 0.01f && !b.FuelStarvedShutdown)
                {
                    // Reactors burn ~0.025 fuel per MW-second (e.g., 80 MW = 2 fuel/s, 1500 tank = 12.5 min)
                    float fuelBurn = 0.025f * b.PowerGenContribution * dt;
                    if (b.LinkedFuelPool.HasAmmo(fuelBurn))
                    {
                        b.LinkedFuelPool.TryConsume(fuelBurn);
                    }
                    else
                    {
                        b.FuelStarvedShutdown = true;
                        _cachedStats.PowerRegenPerSec = Mathf.Max(0f, _cachedStats.PowerRegenPerSec - b.PowerGenContribution);
                    }
                }
            }

            if (hasFuelPools)
            {
                _cachedStats.CurrentFuel = Mathf.Max(0f, liveFuelRemaining);
            }
        }

        private void WriteHoloBlockColor(RuntimeBlockState block)
        {
            if (_holoVertexColors == null || block.BakedVertexStart < 0 || block.BakedVertexCount <= 0)
                return;

            int end = Mathf.Min(_holoVertexColors.Length, block.BakedVertexStart + block.BakedVertexCount);
            Color32 holoCol;

            if (block.IsDestroyed)
            {
                holoCol = new Color32(0, 0, 0, 0);
            }
            else
            {
                float hpFrac = block.MaxHp > 0f ? Mathf.Clamp01(block.CurrentHp / block.MaxHp) : 1f;
                Color c;
                if (hpFrac >= 0.99f)
                {
                    // Intact: Cosmoteer-style cool translucent blueprint blue; vital citadel cores glow slightly brighter cyan-teal
                    c = block.IsVitalSystem
                        ? new Color(0.28f, 0.92f, 1.0f, 0.62f)
                        : new Color(0.14f, 0.56f, 0.98f, 0.34f);
                }
                else if (hpFrac > 0.5f)
                {
                    // Moderate damage: Blue -> Amber-Yellow
                    float t = Mathf.InverseLerp(0.99f, 0.5f, hpFrac);
                    c = Color.Lerp(new Color(0.20f, 0.72f, 1.0f, 0.48f), new Color(1.0f, 0.72f, 0.12f, 0.78f), t);
                }
                else
                {
                    // Severe / Critical damage: Bright Orange -> Intense Red!
                    float t = Mathf.InverseLerp(0.5f, 0f, hpFrac);
                    c = Color.Lerp(new Color(1.0f, 0.55f, 0.10f, 0.80f), new Color(1.0f, 0.12f, 0.10f, 0.96f), t);
                }
                holoCol = c;
            }

            for (int i = block.BakedVertexStart; i < end; i++)
            {
                _holoVertexColors[i] = holoCol;
            }
        }
    }
}
