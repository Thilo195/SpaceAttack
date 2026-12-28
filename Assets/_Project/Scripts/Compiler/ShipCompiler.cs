using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Compiler
{
    public class ShipCompiler : MonoBehaviour
    {
        [Header("Catalog")]
        [SerializeField] private BlockCatalogSO blockCatalog;

        [Header("Physics & Layers")]
        [Tooltip("Optional custom layer name for internal critical hitboxes (falls back to Ignore Raycast if not defined).")]
        [SerializeField] private string criticalHitboxLayerName = "InternalCritical";

        [Tooltip("Leave false for kinematic RTS ships so projectiles hit exact sloped armor faces for ricochets.")]
        [SerializeField] private bool useConvexHullCollider = false;

        [Header("Anti-Brick Combat Penalties")]
        [SerializeField] private int thrusterClearanceCells = 6;
        [SerializeField] private int thrusterSevereBlockDistance = 2;
        [SerializeField] private float enclosedHeatEfficiency = 0.75f;

        [Header("Optional Material Overrides")]
        [SerializeField] private Material defaultBakedHullMaterial;
        [SerializeField] private Material dynamicPartFallbackMaterial;

        private Material _runtimeDynamicMat;
        private Material _runtimeThrusterParticleMat;

        private static readonly Vector3Int[] CardinalDirs =
        {
            Vector3Int.right, Vector3Int.left,
            Vector3Int.up, Vector3Int.down,
            Vector3Int.forward, Vector3Int.back
        };

        private void Awake()
        {
            if (blockCatalog != null) blockCatalog.InitializeLookup();
        }

        private void OnDestroy()
        {
            if (_runtimeDynamicMat != null)
            {
                if (Application.isPlaying) Destroy(_runtimeDynamicMat);
                else DestroyImmediate(_runtimeDynamicMat);
            }
            if (_runtimeThrusterParticleMat != null)
            {
                if (Application.isPlaying) Destroy(_runtimeThrusterParticleMat);
                else DestroyImmediate(_runtimeThrusterParticleMat);
            }
        }

        public CompiledShip CompileShip(
            ShipBlueprint blueprint,
            Vector3 spawnPosition,
            Quaternion spawnRotation,
            int teamId = 0,
            Transform parent = null)
        {
            if (blueprint == null || blockCatalog == null)
            {
                Debug.LogError("[ShipCompiler] Missing ShipBlueprint or BlockCatalogSO.");
                return null;
            }

            blockCatalog.InitializeLookup();
            float gridScale = blueprint.GridScale > 0.01f ? blueprint.GridScale : 1f;

            // --- Pre-pass: Resolve blocks, occupancy dictionary, and Center of Mass ---
            var resolvedBlocks = new List<(BlockDefinitionSO def, PlacedBlockData data, Vector3Int[] cells)>(blueprint.Blocks.Count);
            var occupancyMap = new Dictionary<Vector3Int, int>();

            Vector3 weightedPosSum = Vector3.zero;
            float totalMass = 0f;

            for (int i = 0; i < blueprint.Blocks.Count; i++)
            {
                PlacedBlockData data = blueprint.Blocks[i];
                if (!blockCatalog.TryGetBlock(data.BlockId, out BlockDefinitionSO def))
                {
                    Debug.LogWarning($"[ShipCompiler] Skipping unknown BlockId '{data.BlockId}'.");
                    continue;
                }

                Vector3Int[] cells = GridMath.GetOccupiedCellsArray(data.Position, def.Dimensions, data.Rotation);
                int idx = resolvedBlocks.Count;
                resolvedBlocks.Add((def, data, cells));

                Vector3 avgPos = Vector3.zero;
                for (int c = 0; c < cells.Length; c++)
                {
                    occupancyMap[cells[c]] = idx;
                    avgPos += GridMath.GridToWorld(cells[c], gridScale);
                }
                avgPos /= cells.Length;

                float m = Mathf.Max(0.01f, def.Mass);
                weightedPosSum += avgPos * m;
                totalMass += m;
            }

            Vector3 comOffset = totalMass > 0f ? weightedPosSum / totalMass : Vector3.zero;
            Quaternion forwardAlign = Quaternion.Inverse(Quaternion.Euler(0f, blueprint.ForwardYaw, 0f));

            // --- Power Network Pre-Pass (Embedded Cables + Heavy Conduits + Reactors) ---
            var embeddedCableMap = new Dictionary<Vector3Int, CableTier>();
            if (blueprint.PowerCables != null)
            {
                for (int i = 0; i < blueprint.PowerCables.Count; i++)
                {
                    PowerCableCellData c = blueprint.PowerCables[i];
                    if (c != null && c.Tier != CableTier.None)
                    {
                        embeddedCableMap[c.Position] = c.Tier;
                    }
                }
            }

            // Pre-pass: Reactor multistructure upgrades & Fuel logistics so fueled/upgraded MW feeds into PowerNetworkSolver
            var reactorPreNodes = new List<LogisticsBlockNode>(resolvedBlocks.Count);
            for (int i = 0; i < resolvedBlocks.Count; i++)
            {
                var (def, data, cells) = resolvedBlocks[i];
                Vector3Int[] feedCells = GridMath.GetFeedPortCells(data.Position, def, data.Rotation, cells);
                reactorPreNodes.Add(new LogisticsBlockNode
                {
                    BlockIndex = i,
                    Definition = def,
                    OccupiedCells = feedCells,
                    PowerEfficiency = 1f
                });
            }
            WeaponLogisticsResult reactorPre = WeaponLogisticsSolver.SolveReactorPrePass(reactorPreNodes);
            Dictionary<int, ReactorUpgradeModifiers> reactorUpgrades = reactorPre.ReactorUpgrades;

            var powerNodes = new List<PowerBlockNode>(resolvedBlocks.Count);
            float momentOfInertia = 0f;
            int commandProvided = 0;
            int commandUsed = 0;

            for (int i = 0; i < resolvedBlocks.Count; i++)
            {
                var (def, data, cells) = resolvedBlocks[i];
                float heatMult = (def.HeatGeneration > 0f && IsBlockCompletelyEnclosed(i, cells, occupancyMap, resolvedBlocks))
                    ? enclosedHeatEfficiency
                    : 1f;
                ReactorUpgradeModifiers rMods = reactorUpgrades.TryGetValue(i, out var rm) ? rm : ReactorUpgradeModifiers.Identity;
                bool isUnfedReactor = def.Category == BlockCategory.Reactor && reactorPre.UnfedReactorIndices.Contains(i);
                float effectivePowerGen = isUnfedReactor ? 0f : (def.PowerGeneration + rMods.BonusPowerMW) * heatMult;

                Vector3Int[] feedCells = GridMath.GetFeedPortCells(data.Position, def, data.Rotation, cells);

                powerNodes.Add(new PowerBlockNode
                {
                    BlockIndex = i,
                    Definition = def,
                    OccupiedCells = feedCells,
                    EffectivePowerGeneration = effectivePowerGen,
                    PowerDemand = def.PowerConsumption
                });

                Vector3 avgPos = Vector3.zero;
                for (int c = 0; c < cells.Length; c++)
                    avgPos += GridMath.GridToWorld(cells[c], gridScale);
                avgPos /= cells.Length;

                float rSqr = (avgPos - comOffset).sqrMagnitude;
                momentOfInertia += Mathf.Max(0.01f, def.Mass) * (rSqr + 0.65f);

                commandProvided += def.CommandPointGeneration;
                commandUsed += def.CommandPointCost;
            }

            PowerNetworkResult powerNet = PowerNetworkSolver.Solve(powerNodes, embeddedCableMap);
            float commandEfficiency = (commandUsed > commandProvided && commandUsed > 0)
                ? Mathf.Clamp((float)commandProvided / commandUsed, 0.25f, 1f)
                : 1f;

            // --- Weapon Logistics Pre-Pass (Shell/Rocket Ammo Clusters + Energy Multistructure Upgrades) ---
            var logisticsNodes = new List<LogisticsBlockNode>(resolvedBlocks.Count);
            for (int i = 0; i < resolvedBlocks.Count; i++)
            {
                var (def, data, cells) = resolvedBlocks[i];
                Vector3Int[] feedCells = GridMath.GetFeedPortCells(data.Position, def, data.Rotation, cells);
                logisticsNodes.Add(new LogisticsBlockNode
                {
                    BlockIndex = i,
                    Definition = def,
                    OccupiedCells = feedCells,
                    PowerEfficiency = powerNet.GetBlockEfficiency(i)
                });
            }
            WeaponLogisticsResult logistics = WeaponLogisticsSolver.Solve(logisticsNodes);

            var clusterPools = new Dictionary<int, RuntimeAmmoPool>(logistics.AmmoClusters.Count);
            for (int i = 0; i < logistics.AmmoClusters.Count; i++)
            {
                AmmoClusterInfo info = logistics.AmmoClusters[i];
                var pool = new RuntimeAmmoPool
                {
                    ClusterId = info.ClusterId,
                    Kind = info.Kind,
                    MaxAmmo = info.TotalCapacity,
                    CurrentAmmo = info.TotalCapacity
                };
                clusterPools[info.ClusterId] = pool;
            }

            // --- Create Root Ship GameObject ---
            var shipGo = new GameObject($"Ship_{blueprint.ShipName}");
            if (parent != null) shipGo.transform.SetParent(parent, false);
            shipGo.transform.SetPositionAndRotation(spawnPosition, spawnRotation);

            var rb = shipGo.AddComponent<Rigidbody>();
            rb.mass = Mathf.Max(1f, totalMass);
            rb.useGravity = false;
            rb.isKinematic = !useConvexHullCollider; // Kinematic by default for deterministic RTS steering & non-convex slope colliders

            var stats = shipGo.AddComponent<ShipStats>();
            var compiled = shipGo.AddComponent<CompiledShip>();
            compiled.Stats = stats;
            compiled.CenterOfMassGridOffset = comOffset;
            foreach (var kvp in clusterPools) compiled.AmmoPools.Add(kvp.Value);

            // --- Partition blocks for Stage 1 (Static), Stage 2 (Dynamic), Stage 3 (Volatile) ---
            var staticEntries = new List<StaticBlockEntry>();
            var volatileNodes = new List<VolatileBlockNode>();
            var thrusterSamples = new List<ThrusterSample>();
            var runtimeBlocks = new List<RuntimeBlockState>(resolvedBlocks.Count);

            var dynamicContainer = new GameObject("DynamicComponents").transform;
            dynamicContainer.SetParent(shipGo.transform, false);

            var criticalContainer = new GameObject("InternalCriticalHitboxes").transform;
            criticalContainer.SetParent(shipGo.transform, false);

            // Stat accumulators
            float totalHullHp = 0f;
            float armorWeightedSum = 0f;
            float ricochetWeightedSum = 0f;
            float structuralCount = 0f;
            float totalShield = 0f;
            float shieldRegenWeightedSum = 0f;
            float shieldDelayWeightedSum = 0f;
            float shieldResistWeightedSum = 0f;
            float shieldRebootWeightedSum = 0f;
            float powerGen = powerNet.TotalPowerGeneration;
            float powerConsume = powerNet.ConnectedPowerDemand;
            float totalAmmo = 0f;
            float totalFuel = 0f;
            float totalCargo = 0f;
            int activeCargoBayCount = 0;
            float totalGyroTorque = 0f;

            // Identify Cargo Clusters backed by at least one powered & unobstructed Exterior Cargo Bay (+Z clear)
            var activeCargoClusterIds = new HashSet<int>();
            var activeCargoBayIndices = new HashSet<int>();
            for (int i = 0; i < resolvedBlocks.Count; i++)
            {
                var (def, data, cells) = resolvedBlocks[i];
                if (!def.IsCargoBay) continue;
                bool bayActive = powerNet.GetBlockEfficiency(i) > 0.01f
                                 && IsCargoBayFrontClear(i, data, cells, occupancyMap, 4);
                if (bayActive)
                {
                    activeCargoBayCount++;
                    activeCargoBayIndices.Add(i);
                    if (logistics.CargoBayToAllClusters.TryGetValue(i, out List<AmmoClusterInfo> cClusters))
                    {
                        for (int ci = 0; ci < cClusters.Count; ci++)
                            activeCargoClusterIds.Add(cClusters[ci].ClusterId);
                    }
                    else if (logistics.CargoBayToCluster.TryGetValue(i, out AmmoClusterInfo cCluster))
                    {
                        activeCargoClusterIds.Add(cCluster.ClusterId);
                    }
                }
            }

            Bounds overallBounds = new Bounds(Vector3.zero, Vector3.zero);
            bool boundsInitialized = false;
            var allLocalCellCenters = new List<Vector3>(resolvedBlocks.Count * 2);

            for (int i = 0; i < resolvedBlocks.Count; i++)
            {
                var (def, data, cells) = resolvedBlocks[i];
                float blockPowerEff = powerNet.GetBlockEfficiency(i);

                // Track full ship bounds (including dynamic parts) in canonical +Z forward space
                Vector3 blockAvgLocalPos = Vector3.zero;
                for (int c = 0; c < cells.Length; c++)
                {
                    Vector3 localCellPos = forwardAlign * (GridMath.GridToWorld(cells[c], gridScale) - comOffset);
                    allLocalCellCenters.Add(localCellPos);
                    blockAvgLocalPos += localCellPos;
                    Bounds cellBounds = new Bounds(localCellPos, Vector3.one * gridScale);
                    if (!boundsInitialized)
                    {
                        overallBounds = cellBounds;
                        boundsInitialized = true;
                    }
                    else
                    {
                        overallBounds.Encapsulate(cellBounds);
                    }
                }
                blockAvgLocalPos /= cells.Length;

                // Accumulate defensive & resource stats
                ReactorUpgradeModifiers rModsBlock = reactorUpgrades.TryGetValue(i, out var rmB) ? rmB : ReactorUpgradeModifiers.Identity;
                float effectiveBlockMaxHp = def.MaxHealth + rModsBlock.BonusMaxHealth;
                totalHullHp += effectiveBlockMaxHp;
                float blockShield = 0f;
                if (def.ShieldCapacity > 0.01f)
                {
                    ShieldUpgradeModifiers sMods = logistics.GetShieldUpgradeModifiers(i);
                    blockShield = def.ShieldCapacity * blockPowerEff * Mathf.Max(0.5f, sMods.CapacityMultiplier);
                    totalShield += blockShield;
                    shieldRegenWeightedSum += blockShield * 0.05f * Mathf.Max(0.5f, sMods.RegenRateMultiplier);
                    shieldDelayWeightedSum += blockShield * (4.0f * Mathf.Clamp(sMods.DelayMultiplier, 0.35f, 1f));
                    shieldResistWeightedSum += blockShield * Mathf.Clamp(sMods.DamageResistance, 0f, 0.55f);
                    shieldRebootWeightedSum += blockShield * (0.25f * Mathf.Clamp(sMods.RebootThresholdMult, 0.40f, 1f));
                }
                float blockAmmoContrib = 0f;
                float blockCargoContrib = 0f;
                if (def.AmmoCapacity > 0.01f)
                {
                    AmmoKind storageKind = WeaponLogisticsSolver.ResolveDepotOrConveyorKind(def);
                    if (storageKind == AmmoKind.Fuel)
                    {
                        totalFuel += def.AmmoCapacity;
                        blockAmmoContrib = def.AmmoCapacity;
                    }
                    else if (storageKind == AmmoKind.Cargo)
                    {
                        if (logistics.DepotToAmmoCluster.TryGetValue(i, out AmmoClusterInfo cargoCl)
                            && activeCargoClusterIds.Contains(cargoCl.ClusterId))
                        {
                            totalCargo += def.AmmoCapacity;
                            blockCargoContrib = def.AmmoCapacity;
                        }
                    }
                    else
                    {
                        totalAmmo += def.AmmoCapacity;
                        blockAmmoContrib = def.AmmoCapacity;
                    }
                }

                if (def.Category == BlockCategory.Hull || def.Category == BlockCategory.Slope)
                {
                    armorWeightedSum += def.ArmorValue;
                    ricochetWeightedSum += def.RicochetAngleBonus;
                    structuralCount += 1f;
                }

                float blockThrustContrib = 0f;
                float blockGyroContrib = def.GyroTorque * blockPowerEff;
                totalGyroTorque += blockGyroContrib;
                TurretMount spawnedTurret = null;
                EngineThruster spawnedEngine = null;
                GameObject spawnedReactorGlow = null;

                // Stage 1 vs Stage 2 routing
                if (def.Category == BlockCategory.Weapon)
                {
                    AmmoKind reqAmmo = WeaponLogisticsSolver.ResolveWeaponAmmoKind(def);
                    RuntimeAmmoPool linkedPool = null;
                    if (reqAmmo != AmmoKind.None && logistics.WeaponToAmmoCluster.TryGetValue(i, out AmmoClusterInfo cluster))
                    {
                        clusterPools.TryGetValue(cluster.ClusterId, out linkedPool);
                    }
                    WeaponUpgradeModifiers upgrades = logistics.GetUpgradeModifiers(i);

                    bool isFixedCasemate = !def.HasGunBase && def.WeaponDefinition != null && def.WeaponDefinition.IsFixedArc;
                    if (def.HasGunBase && def.Dimensions.y > 1)
                    {
                        // Bake the solid square Gun Base (local y == 0 layer) into the static hull mesh so it sits flush
                        // with neighboring blocks and acts as the physical mount & armor pedestal for the barbette.
                        staticEntries.Add(new StaticBlockEntry
                        {
                            BlockIndex = i,
                            Definition = def,
                            Data = data,
                            OverrideBoxDimensions = new Vector3Int(def.Dimensions.x, 1, def.Dimensions.z)
                        });
                    }
                    else if (isFixedCasemate)
                    {
                        // Bake the rear armored breech (half length along Z) flush into the static hull mesh,
                        // while the dynamic TurretMount attaches the long X-Wing-style ±10° gimbaled laser barrel
                        // extending forward out of the small front (X x Y) face!
                        int rearLen = Mathf.Max(1, def.Dimensions.z / 2);
                        staticEntries.Add(new StaticBlockEntry
                        {
                            BlockIndex = i,
                            Definition = def,
                            Data = data,
                            OverrideBoxDimensions = new Vector3Int(def.Dimensions.x, def.Dimensions.y, rearLen)
                        });
                    }

                    spawnedTurret = SpawnDynamicTurret(def, data, gridScale, blockAvgLocalPos, forwardAlign, blockPowerEff, reqAmmo, linkedPool, upgrades, dynamicContainer, compiled);
                }
                else if (def.Category == BlockCategory.Engine)
                {
                    float exhaustMult = EvaluateThrusterExhaustMultiplier(i, data, cells, occupancyMap);
                    ThrusterUpgradeModifiers tMods = logistics.GetThrusterUpgradeModifiers(i);
                    float finalEngineMult = exhaustMult * blockPowerEff;
                    Vector3 thrustDir = (forwardAlign * (data.Rotation.ToQuaternion() * Vector3.forward)).normalized;
                    blockThrustContrib = def.ThrustForce * finalEngineMult * Mathf.Max(0.5f, tMods.ThrustMultiplier);
                    float effectiveRampUp = Mathf.Max(0.15f, (def.ThrusterRampUpSeconds > 0.01f ? def.ThrusterRampUpSeconds : 0.65f) * Mathf.Clamp(tMods.RampUpMultiplier, 0.25f, 1f));

                    if (tMods.BonusVectorTorque > 0.01f && finalEngineMult > 0.01f)
                    {
                        float vectorBonus = tMods.BonusVectorTorque * finalEngineMult;
                        blockGyroContrib += vectorBonus;
                        totalGyroTorque += vectorBonus;
                    }

                    thrusterSamples.Add(new ThrusterSample
                    {
                        LocalPosRelativeToCom = blockAvgLocalPos,
                        LocalThrustDir = thrustDir,
                        EffectiveThrustKN = blockThrustContrib,
                        RampUpSeconds = effectiveRampUp
                    });

                    // Bake engine housing into static hull if BakeIntoStaticHull is enabled, or attach dynamic housing + plume
                    if (def.BakeIntoStaticHull && def.RuntimePrefab == null)
                    {
                        staticEntries.Add(new StaticBlockEntry { BlockIndex = i, Definition = def, Data = data });
                    }
                    spawnedEngine = SpawnDynamicEngine(def, data, gridScale, comOffset, forwardAlign, finalEngineMult, thrustDir, blockAvgLocalPos, dynamicContainer, compiled);
                }
                else
                {
                    // Hull, Slope, Cockpit, Reactor, AmmoDepot, Shield, PowerConduit, Utility bake into unified static hull mesh
                    staticEntries.Add(new StaticBlockEntry { BlockIndex = i, Definition = def, Data = data });

                    if (ProceduralBlockMesh.IsLargeSphereReactor(def))
                    {
                        var glowHost = new GameObject($"ReactorGlow_{def.BlockId}_{i}");
                        glowHost.transform.SetParent(dynamicContainer, false);
                        Vector3 localOrigin = forwardAlign * (GridMath.GridToWorld(data.Position, gridScale) - comOffset);
                        glowHost.transform.localPosition = localOrigin;
                        glowHost.transform.localRotation = forwardAlign * data.Rotation.ToQuaternion();
                        glowHost.transform.localScale = Vector3.one * gridScale;
                        ProceduralBlockMesh.BuildReactorGlowVisual(glowHost.transform, def.Dimensions);
                        spawnedReactorGlow = glowHost;
                    }
                    else if (ProceduralBlockMesh.IsExteriorCargoBay(def))
                    {
                        var fieldHost = new GameObject($"CargoBayField_{def.BlockId}_{i}");
                        fieldHost.transform.SetParent(dynamicContainer, false);
                        Vector3 localOrigin = forwardAlign * (GridMath.GridToWorld(data.Position, gridScale) - comOffset);
                        fieldHost.transform.localPosition = localOrigin;
                        fieldHost.transform.localRotation = forwardAlign * data.Rotation.ToQuaternion();
                        fieldHost.transform.localScale = Vector3.one * gridScale;
                        ProceduralBlockMesh.BuildCargoBayForcefieldVisual(fieldHost.transform, def.Dimensions);
                        spawnedReactorGlow = fieldHost;
                    }
                }

                RuntimeAmmoPool depotPool = null;
                if (def.AmmoCapacity > 0f && logistics.DepotToAmmoCluster.TryGetValue(i, out AmmoClusterInfo depotCluster))
                {
                    clusterPools.TryGetValue(depotCluster.ClusterId, out depotPool);
                }

                RuntimeAmmoPool reactorFuelPool = null;
                if (def.Category == BlockCategory.Reactor && logistics.ReactorToFuelCluster.TryGetValue(i, out AmmoClusterInfo fuelCluster))
                {
                    clusterPools.TryGetValue(fuelCluster.ClusterId, out reactorFuelPool);
                }

                runtimeBlocks.Add(new RuntimeBlockState
                {
                    BlockIndex = i,
                    Definition = def,
                    OccupiedGridCells = cells,
                    StructuralCells = GridMath.GetFeedPortCells(data.Position, def, data.Rotation, cells),
                    LocalCenterPos = blockAvgLocalPos,
                    MaxHp = effectiveBlockMaxHp,
                    CurrentHp = effectiveBlockMaxHp,
                    ArmorValue = def.ArmorValue,
                    RicochetAngleBonus = def.RicochetAngleBonus,
                    OriginalColor = data.GetColor(),
                    ShieldContribution = blockShield,
                    ThrustContribution = blockThrustContrib,
                    GyroTorqueContribution = blockGyroContrib,
                    PowerGenContribution = powerNodes[i].EffectivePowerGeneration,
                    AmmoCapacityContribution = blockAmmoContrib,
                    CargoCapacityContribution = blockCargoContrib,
                    IsActiveCargoBay = activeCargoBayIndices.Contains(i),
                    LinkedAmmoPool = depotPool,
                    LinkedFuelPool = reactorFuelPool,
                    LinkedTurret = spawnedTurret,
                    LinkedEngine = spawnedEngine,
                    LinkedReactorGlow = spawnedReactorGlow,
                    VolatileBlastRadiusMult = rModsBlock.BlastRadiusMultiplier
                });

                // Stage 3 volatile tracking (Cargo Holds are explicitly non-volatile!)
                bool isCargoStorage = WeaponLogisticsSolver.ResolveDepotOrConveyorKind(def) == AmmoKind.Cargo;
                if (!isCargoStorage && (def.IsVolatile || def.Category == BlockCategory.Reactor || def.Category == BlockCategory.AmmoDepot))
                {
                    volatileNodes.Add(new VolatileBlockNode
                    {
                        Definition = def,
                        Data = data,
                        ClusterType = def.Category == BlockCategory.AmmoDepot
                            ? VolatileClusterType.AmmoDepot
                            : VolatileClusterType.Reactor,
                        OccupiedCells = cells
                    });
                }
            }

            // --- STAGE 1: Static Hull Baking ---
            BakedHullResult baked = MeshBaker.BakeStaticHull(
                staticEntries,
                gridScale,
                comOffset,
                defaultBakedHullMaterial,
                forwardAlign
            );

            var hullGo = new GameObject("BakedStaticHull");
            hullGo.transform.SetParent(shipGo.transform, false);

            var mf = hullGo.AddComponent<MeshFilter>();
            mf.sharedMesh = baked.CombinedMesh;

            var mr = hullGo.AddComponent<MeshRenderer>();
            mr.sharedMaterials = baked.Materials;

            var mc = hullGo.AddComponent<MeshCollider>();
            mc.sharedMesh = baked.CombinedMesh;
            mc.convex = useConvexHullCollider;

            compiled.BakedHullMeshFilter = mf;
            compiled.BakedHullMeshRenderer = mr;
            compiled.HullCollider = mc;
            compiled.LocalBounds = boundsInitialized ? overallBounds : baked.LocalBounds;
            compiled.BakedVertexCount = baked.VertexCount;
            compiled.BakedTriangleCount = baked.TriangleCount;
            compiled.BakedSubmeshCount = baked.Materials.Length;

            // --- STAGE 2B: Shield Emitter Ellipsoid ---
            if (totalShield > 0f)
            {
                var shieldGo = new GameObject("ShieldEmitter");
                shieldGo.transform.SetParent(shipGo.transform, false);
                var shield = shieldGo.AddComponent<ShieldBubble>();
                shield.Initialize(stats, compiled.LocalBounds, allLocalCellCenters, gridScale);
                compiled.Shield = shield;
            }

            // --- STAGE 3: Internal Critical Hitboxes ---
            int critLayer = ResolveCriticalLayer();
            List<CriticalComponentHitbox> hitboxes = HitboxGenerator.GenerateCriticalHitboxes(
                criticalContainer,
                stats,
                volatileNodes,
                gridScale,
                comOffset,
                critLayer,
                forwardAlign
            );
            compiled.CriticalHitboxes.AddRange(hitboxes);

            // --- STAGE 4: Bake Final Combat Stats ---
            float safeMass = Mathf.Max(1f, totalMass);
            PropulsionProfile prop = PropulsionCalculator.Calculate(safeMass, momentOfInertia, thrusterSamples, commandEfficiency, totalGyroTorque);

            stats.BlueprintId = blueprint.BlueprintId;
            stats.ShipName = blueprint.ShipName;
            stats.ShipClass = blueprint.ShipClass;
            stats.TeamId = teamId;

            stats.TotalMass = safeMass;
            stats.MomentOfInertia = prop.MomentOfInertia;
            stats.EffectiveThrust = prop.TotalEffectiveThrust;
            stats.ForwardThrust = prop.ForwardThrust;
            stats.ReverseThrust = prop.ReverseThrust;
            stats.LateralThrust = prop.LeftThrust + prop.RightThrust;
            stats.VerticalThrust = prop.UpThrust + prop.DownThrust;

            stats.MaxSpeed = prop.MaxSpeed;
            stats.ForwardAccel = prop.ForwardAccel;
            stats.ReverseAccel = prop.ReverseAccel;
            stats.RightAccel = prop.RightAccel;
            stats.LeftAccel = prop.LeftAccel;
            stats.UpAccel = prop.UpAccel;
            stats.DownAccel = prop.DownAccel;
            stats.BrakingDecel = prop.BrakingDecel;
            stats.Acceleration = Mathf.Max(prop.ForwardAccel, prop.BrakingDecel);
            stats.TurnRateDegPerSec = prop.TurnRateDegPerSec;
            stats.EffectiveGyroTorque = prop.TotalGyroTorque;
            stats.ThrusterRampUpSeconds = prop.EffectiveRampUpSeconds > 0.01f ? prop.EffectiveRampUpSeconds : 0.65f;

            stats.CommandPointsProvided = commandProvided;
            stats.CommandPointsUsed = commandUsed;
            stats.CommandEfficiency = commandEfficiency;
            stats.UnpoweredBlockCount = powerNet.UnpoweredBlockIndices.Count;
            stats.OverloadedCableCount = powerNet.OverloadedCells.Count;

            stats.MaxHull = Mathf.Max(50f, totalHullHp);
            stats.AverageArmorValue = structuralCount > 0f ? armorWeightedSum / structuralCount : 10f;
            stats.AverageRicochetBonus = structuralCount > 0f ? ricochetWeightedSum / structuralCount : 0f;

            stats.MaxShield = totalShield;
            stats.ShieldRegenPerSec = (totalShield > 0.01f ? shieldRegenWeightedSum : 0f) * commandEfficiency;
            stats.ShieldRegenDelay = totalShield > 0.01f ? Mathf.Clamp(shieldDelayWeightedSum / totalShield, 1.4f, 5f) : 4f;
            stats.ShieldDamageResistance = totalShield > 0.01f ? Mathf.Clamp(shieldResistWeightedSum / totalShield, 0f, 0.55f) : 0f;
            stats.ShieldRebootFraction = totalShield > 0.01f ? Mathf.Clamp(shieldRebootWeightedSum / totalShield, 0.10f, 0.30f) : 0.25f;

            float netPower = Mathf.Max(0f, powerGen - powerConsume * 0.35f);
            stats.MaxPower = Mathf.Max(20f, powerGen * 4f);
            stats.PowerRegenPerSec = netPower;

            stats.MaxAmmo = totalAmmo;
            stats.MaxFuel = totalFuel;
            stats.CurrentFuel = totalFuel;
            stats.MaxCargo = totalCargo;
            stats.CurrentCargo = totalCargo;
            stats.ActiveCargoBayCount = activeCargoBayCount;
            stats.BoundingRadius = Mathf.Max(1.5f, compiled.LocalBounds.extents.magnitude);

            // Guarantee a ship's fire-control SensorRange always exceeds its longest (including upgraded) weapon range
            float maxShipWeaponRange = 0f;
            for (int i = 0; i < compiled.Turrets.Count; i++)
            {
                TurretMount tm = compiled.Turrets[i];
                if (tm == null || tm.SourceDefinition == null || tm.SourceDefinition.WeaponDefinition == null) continue;
                float r = tm.SourceDefinition.WeaponDefinition.Range * Mathf.Max(1f, tm.UpgradeModifiers.RangeMultiplier);
                if (r > maxShipWeaponRange) maxShipWeaponRange = r;
            }
            float baseSensor = Mathf.Lerp(210f, 360f, Mathf.InverseLerp(50f, 2000f, safeMass));
            stats.SensorRange = Mathf.Max(baseSensor, maxShipWeaponRange + 45f);

            stats.ResetLivePools();

            // --- STAGE 5: Attach Localized Voxel Armor & Citadel Damage Grid ---
            if (baked.BlockVertexRanges != null)
            {
                for (int i = 0; i < runtimeBlocks.Count; i++)
                {
                    if (baked.BlockVertexRanges.TryGetValue(runtimeBlocks[i].BlockIndex, out var range))
                    {
                        runtimeBlocks[i].BakedVertexStart = range.vertexStart;
                        runtimeBlocks[i].BakedVertexCount = range.vertexCount;
                    }
                }
            }

            var voxelGrid = shipGo.AddComponent<ShipVoxelDamageGrid>();
            voxelGrid.Initialize(gridScale, comOffset, forwardAlign, baked.CombinedMesh, mc, runtimeBlocks, prop.TotalEffectiveThrust);
            compiled.VoxelDamageGrid = voxelGrid;

            return compiled;
        }

        private TurretMount SpawnDynamicTurret(
            BlockDefinitionSO def,
            PlacedBlockData data,
            float gridScale,
            Vector3 blockCenterLocalPos,
            Quaternion forwardAlign,
            float powerEfficiency,
            AmmoKind requiredAmmoKind,
            RuntimeAmmoPool linkedAmmoPool,
            WeaponUpgradeModifiers upgrades,
            Transform container,
            CompiledShip compiled)
        {
            Quaternion localRot = forwardAlign * data.Rotation.ToQuaternion();

            GameObject turretGo;
            TurretMount mount;

            if (def.RuntimePrefab != null)
            {
                turretGo = Instantiate(def.RuntimePrefab, container);
                mount = turretGo.GetComponent<TurretMount>() ?? turretGo.AddComponent<TurretMount>();
                mount.SourceDefinition = def;
            }
            else
            {
                turretGo = new GameObject($"Turret_{def.BlockId}");
                turretGo.transform.SetParent(container, false);
                mount = turretGo.AddComponent<TurretMount>();
                Material turretMat = def.Material != null ? def.Material : GetDynamicFallbackMaterial();
                mount.InitializePlaceholder(def, data.GetColor(), turretMat);
            }

            bool isFixedCasemate = def != null && !def.HasGunBase && def.WeaponDefinition != null && def.WeaponDefinition.IsFixedArc;
            Vector3 turretLocalPos = blockCenterLocalPos;
            float dimScale;

            if (isFixedCasemate)
            {
                // Fixed casemate emitters already size themselves from def.Dimensions inside BuildFixedLaserArrayVisual.
                dimScale = 1f;
            }
            else if (def != null && def.HasGunBase && def.Dimensions.y > 1)
            {
                // Lower y == 0 layer is the baked square Gun Base; shift the barbette/turret up onto the upper layers.
                Vector3 localUp = localRot * Vector3.up;
                turretLocalPos = blockCenterLocalPos + localUp * (0.5f * gridScale);
                dimScale = Mathf.Max(1f, (def.Dimensions.x + (def.Dimensions.y - 1) + def.Dimensions.z) / 3f);
            }
            else
            {
                dimScale = def != null
                    ? Mathf.Max(1f, (def.Dimensions.x + def.Dimensions.y + def.Dimensions.z) / 3f)
                    : 1f;
            }

            mount.PowerEfficiency = powerEfficiency;
            mount.RequiredAmmoKind = requiredAmmoKind;
            mount.LinkedAmmoPool = linkedAmmoPool;
            mount.UpgradeModifiers = upgrades;
            turretGo.transform.localPosition = turretLocalPos;
            turretGo.transform.localRotation = localRot;
            turretGo.transform.localScale = Vector3.one * (gridScale * dimScale);

            compiled.Turrets.Add(mount);
            return mount;
        }

        private EngineThruster SpawnDynamicEngine(
            BlockDefinitionSO def,
            PlacedBlockData data,
            float gridScale,
            Vector3 comOffset,
            Quaternion forwardAlign,
            float exhaustMultiplier,
            Vector3 localThrustDir,
            Vector3 localPosRelCom,
            Transform container,
            CompiledShip compiled)
        {
            Vector3 localPos = forwardAlign * (GridMath.GridToWorld(data.Position, gridScale) - comOffset);
            Quaternion localRot = forwardAlign * data.Rotation.ToQuaternion();

            GameObject engineGo;
            EngineThruster thruster;

            if (def.RuntimePrefab != null)
            {
                engineGo = Instantiate(def.RuntimePrefab, container);
                thruster = engineGo.GetComponent<EngineThruster>() ?? engineGo.AddComponent<EngineThruster>();
                thruster.SourceDefinition = def;
                thruster.EffectiveOutputMultiplier = exhaustMultiplier;
            }
            else
            {
                engineGo = new GameObject($"Engine_{def.BlockId}");
                engineGo.transform.SetParent(container, false);

                // If not baked into static hull, spawn a visual body
                if (!def.BakeIntoStaticHull)
                {
                    GameObject visual = ProceduralBlockMesh.CreateFallbackVisual(def, GetDynamicFallbackMaterial(), addCollider: false);
                    visual.transform.SetParent(engineGo.transform, false);
                    var mpb = new MaterialPropertyBlock();
                    mpb.SetColor("_BaseColor", data.GetColor());
                    mpb.SetColor("_Color", data.GetColor());
                    foreach (Renderer r in visual.GetComponentsInChildren<Renderer>()) r.SetPropertyBlock(mpb);
                }

                thruster = engineGo.AddComponent<EngineThruster>();
                thruster.InitializeProceduralExhaust(def, exhaustMultiplier, GetThrusterParticleMaterial());
            }

            thruster.LocalThrustDir = localThrustDir;
            thruster.LocalPosRelativeToCom = localPosRelCom;

            engineGo.transform.localPosition = localPos;
            engineGo.transform.localRotation = localRot;
            engineGo.transform.localScale = Vector3.one * gridScale;

            compiled.Engines.Add(thruster);
            return thruster;
        }

        private float EvaluateThrusterExhaustMultiplier(
            int selfIdx,
            PlacedBlockData data,
            Vector3Int[] cells,
            Dictionary<Vector3Int, int> occupancyMap)
        {
            Vector3 exhaustVec = data.Rotation.ToQuaternion() * Vector3.back;
            Vector3Int exhaustDir = new Vector3Int(
                Mathf.RoundToInt(exhaustVec.x),
                Mathf.RoundToInt(exhaustVec.y),
                Mathf.RoundToInt(exhaustVec.z)
            );
            if (exhaustDir == Vector3Int.zero) return 1f;

            int closestHit = int.MaxValue;
            for (int c = 0; c < cells.Length; c++)
            {
                if (occupancyMap.TryGetValue(cells[c] + exhaustDir, out int immediate) && immediate == selfIdx)
                    continue;

                for (int step = 1; step <= thrusterClearanceCells; step++)
                {
                    if (occupancyMap.TryGetValue(cells[c] + exhaustDir * step, out int hitIdx) && hitIdx != selfIdx)
                    {
                        if (step < closestHit) closestHit = step;
                        break;
                    }
                }
            }

            if (closestHit <= thrusterSevereBlockDistance) return 0f;
            if (closestHit <= thrusterClearanceCells) return 0.5f;
            return 1f;
        }

        private static bool IsCargoBayFrontClear(
            int selfIdx,
            PlacedBlockData data,
            Vector3Int[] cells,
            Dictionary<Vector3Int, int> occupancyMap,
            int clearanceCells)
        {
            Vector3 doorVec = data.Rotation.ToQuaternion() * Vector3.forward;
            Vector3Int doorDir = new Vector3Int(
                Mathf.RoundToInt(doorVec.x),
                Mathf.RoundToInt(doorVec.y),
                Mathf.RoundToInt(doorVec.z)
            );
            if (doorDir == Vector3Int.zero) return true;

            for (int c = 0; c < cells.Length; c++)
            {
                if (occupancyMap.TryGetValue(cells[c] + doorDir, out int immediate) && immediate == selfIdx)
                    continue;

                for (int step = 1; step <= clearanceCells; step++)
                {
                    if (occupancyMap.TryGetValue(cells[c] + doorDir * step, out int hitIdx) && hitIdx != selfIdx)
                        return false;
                }
            }
            return true;
        }

        private static bool IsBlockCompletelyEnclosed(
            int selfIdx,
            Vector3Int[] cells,
            Dictionary<Vector3Int, int> occupancyMap,
            List<(BlockDefinitionSO def, PlacedBlockData data, Vector3Int[] cells)> resolved)
        {
            for (int c = 0; c < cells.Length; c++)
            {
                for (int d = 0; d < CardinalDirs.Length; d++)
                {
                    if (!occupancyMap.TryGetValue(cells[c] + CardinalDirs[d], out int neighborIdx))
                    {
                        return false; // Exposed face
                    }
                    if (neighborIdx != selfIdx && resolved[neighborIdx].def.HeatDissipation > 0f)
                    {
                        return false; // Adjacent cooler
                    }
                }
            }
            return true;
        }

        private int ResolveCriticalLayer()
        {
            int layer = LayerMask.NameToLayer(criticalHitboxLayerName);
            return layer >= 0 ? layer : 2; // Fallback to Ignore Raycast if custom layer isn't created yet
        }

        private Material GetDynamicFallbackMaterial()
        {
            if (dynamicPartFallbackMaterial != null) return dynamicPartFallbackMaterial;
            if (_runtimeDynamicMat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _runtimeDynamicMat = new Material(shader) { name = "DynamicPartFallbackMat" };
            }
            return _runtimeDynamicMat;
        }

        private Material GetThrusterParticleMaterial()
        {
            if (_runtimeThrusterParticleMat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                _runtimeThrusterParticleMat = new Material(shader) { name = "ThrusterPlumeMat" };
                _runtimeThrusterParticleMat.SetFloat("_Surface", 1f);
                _runtimeThrusterParticleMat.SetFloat("_Blend", 2f); // Additive
                _runtimeThrusterParticleMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                _runtimeThrusterParticleMat.SetFloat("_DstBlend", (float)BlendMode.One);
                _runtimeThrusterParticleMat.SetFloat("_ZWrite", 0f);
                _runtimeThrusterParticleMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _runtimeThrusterParticleMat.renderQueue = (int)RenderQueue.Transparent;
                _runtimeThrusterParticleMat.SetColor("_BaseColor", Color.white);
            }
            return _runtimeThrusterParticleMat;
        }
    }
}