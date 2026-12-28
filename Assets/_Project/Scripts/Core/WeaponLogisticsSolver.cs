using System.Collections.Generic;
using UnityEngine;

namespace VoxelStarship.Core
{
    public struct LogisticsBlockNode
    {
        public int BlockIndex;
        public BlockDefinitionSO Definition;
        public Vector3Int[] OccupiedCells;
        public float PowerEfficiency;
    }

    public class AmmoClusterInfo
    {
        public int ClusterId;
        public AmmoKind Kind;
        public float TotalCapacity;
        public readonly List<int> DepotBlockIndices = new();
        public readonly List<int> ConveyorBlockIndices = new();
        public readonly List<int> WeaponBlockIndices = new();
    }

    public struct WeaponUpgradeModifiers
    {
        public int ConnectedHubCount;
        public int ConnectedUpgradeCount;
        public float RangeMultiplier;
        public float FireRateMultiplier;
        public float DamageMultiplier;
        public float BonusArmorPenetration;
        public float BonusHullMultiplier;
        public float ShotPowerCostMultiplier;

        public static WeaponUpgradeModifiers Identity => new WeaponUpgradeModifiers
        {
            RangeMultiplier = 1f,
            FireRateMultiplier = 1f,
            DamageMultiplier = 1f,
            BonusArmorPenetration = 0f,
            BonusHullMultiplier = 0f,
            ShotPowerCostMultiplier = 1f
        };

        public bool HasAnyUpgrade => ConnectedUpgradeCount > 0;
    }

    public struct ShieldUpgradeModifiers
    {
        public int ConnectedHubCount;
        public int ConnectedUpgradeCount;
        public float CapacityMultiplier;
        public float RegenRateMultiplier;
        public float DelayMultiplier;
        public float DamageResistance;    // 0..0.55 damage reduction on shield hits
        public float RebootThresholdMult; // < 1.0 means faster shield reboot after shatter

        public static ShieldUpgradeModifiers Identity => new ShieldUpgradeModifiers
        {
            CapacityMultiplier = 1f,
            RegenRateMultiplier = 1f,
            DelayMultiplier = 1f,
            DamageResistance = 0f,
            RebootThresholdMult = 1f
        };

        public bool HasAnyUpgrade => ConnectedUpgradeCount > 0;
    }

    public struct ThrusterUpgradeModifiers
    {
        public int ConnectedHubCount;
        public int ConnectedUpgradeCount;
        public float ThrustMultiplier;
        public float RampUpMultiplier;     // < 1.0 means faster spool-up
        public float BonusVectorTorque;    // Added rotational torque (kN·m)

        public static ThrusterUpgradeModifiers Identity => new ThrusterUpgradeModifiers
        {
            ThrustMultiplier = 1f,
            RampUpMultiplier = 1f,
            BonusVectorTorque = 0f
        };

        public bool HasAnyUpgrade => ConnectedUpgradeCount > 0;
    }

    public struct ReactorUpgradeModifiers
    {
        public int ConnectedHubCount;
        public int ConnectedUpgradeCount;
        public float BonusPowerMW;          // Capped flat MW gain from Output Overchargers
        public float HeatReduction;         // Capped flat Heat Gen reduction from Cryo Coolers
        public float BonusMaxHealth;        // Capped flat HP gain from Containment Coils
        public float BlastRadiusMultiplier; // < 1.0 means dampened volatile blast radius

        public static ReactorUpgradeModifiers Identity => new ReactorUpgradeModifiers
        {
            BonusPowerMW = 0f,
            HeatReduction = 0f,
            BonusMaxHealth = 0f,
            BlastRadiusMultiplier = 1f
        };

        public bool HasAnyUpgrade => ConnectedUpgradeCount > 0;
    }

    public struct MultistructureLink
    {
        public int FromBlockIndex;
        public int ToBlockIndex;
        public BlockUpgradeTarget SystemType;
    }

    public struct LogisticsLink
    {
        public int FromBlockIndex;
        public int ToBlockIndex;
        public AmmoKind Kind;
    }

    public class WeaponLogisticsResult
    {
        public readonly List<AmmoClusterInfo> AmmoClusters = new();
        public readonly Dictionary<int, AmmoClusterInfo> WeaponToAmmoCluster = new();
        public readonly Dictionary<int, AmmoClusterInfo> ReactorToFuelCluster = new();
        public readonly Dictionary<int, AmmoClusterInfo> CargoBayToCluster = new();
        public readonly Dictionary<int, List<AmmoClusterInfo>> CargoBayToAllClusters = new();
        public readonly Dictionary<int, AmmoClusterInfo> DepotToAmmoCluster = new();
        public readonly HashSet<int> UnfedAmmoWeaponIndices = new();
        public readonly HashSet<int> UnfedReactorIndices = new();
        public readonly HashSet<int> UnfedCargoBayIndices = new();
        public readonly HashSet<int> LinkedCargoHoldIndices = new();
        public readonly HashSet<int> UnlinkedCargoHoldIndices = new();
        public readonly Dictionary<int, WeaponUpgradeModifiers> WeaponUpgrades = new();
        public readonly Dictionary<int, ShieldUpgradeModifiers> ShieldUpgrades = new();
        public readonly Dictionary<int, ThrusterUpgradeModifiers> ThrusterUpgrades = new();
        public readonly Dictionary<int, ReactorUpgradeModifiers> ReactorUpgrades = new();

        // Connection tracking for ALL multistructure Hubs & Upgrade Modules (Weapon, Shield, Thruster, Reactor)
        public readonly Dictionary<int, int> EnhancerConnectedHostCount = new();
        public readonly HashSet<int> UnconnectedEnhancerIndices = new();
        public readonly List<MultistructureLink> ActiveEnhancerLinks = new();

        // Visual connection edges for ALL Logistics networks (Shells, Rockets, Fuel): Storage <-> Cable/Conveyor <-> Consumer
        public readonly List<LogisticsLink> ActiveLogisticsLinks = new();
        public readonly HashSet<int> ConnectedLogisticsIndices = new();

        public WeaponUpgradeModifiers GetUpgradeModifiers(int blockIndex) =>
            WeaponUpgrades.TryGetValue(blockIndex, out WeaponUpgradeModifiers mods) ? mods : WeaponUpgradeModifiers.Identity;

        public ShieldUpgradeModifiers GetShieldUpgradeModifiers(int blockIndex) =>
            ShieldUpgrades.TryGetValue(blockIndex, out ShieldUpgradeModifiers mods) ? mods : ShieldUpgradeModifiers.Identity;

        public ThrusterUpgradeModifiers GetThrusterUpgradeModifiers(int blockIndex) =>
            ThrusterUpgrades.TryGetValue(blockIndex, out ThrusterUpgradeModifiers mods) ? mods : ThrusterUpgradeModifiers.Identity;

        public ReactorUpgradeModifiers GetReactorUpgradeModifiers(int blockIndex) =>
            ReactorUpgrades.TryGetValue(blockIndex, out ReactorUpgradeModifiers mods) ? mods : ReactorUpgradeModifiers.Identity;

        public int GetEnhancerHostCount(int blockIndex) =>
            EnhancerConnectedHostCount.TryGetValue(blockIndex, out int count) ? count : 0;
    }

    /// <summary>
    /// Shared solver for:
    /// 1) Physical Ammunition Logistics (Shells vs Rockets): connects matching Depots & Conveyors to
    ///    weapon Ammo Ports. Unconnected physical weapons cannot fire; each cluster has its own live depot pool.
    /// 2) Energy Weapon Multistructures: links Energy Weapons to Upgrade Modules through Energy Weapon Hubs.
    /// </summary>
    public static class WeaponLogisticsSolver
    {
        private static readonly Vector3Int[] CardinalDirs =
        {
            Vector3Int.right, Vector3Int.left,
            Vector3Int.up, Vector3Int.down,
            Vector3Int.forward, Vector3Int.back
        };

        public static AmmoKind ResolveWeaponAmmoKind(BlockDefinitionSO def)
        {
            if (def == null || def.Category != BlockCategory.Weapon) return AmmoKind.None;
            if (def.AmmoType != AmmoKind.None) return def.AmmoType;

            if (def.WeaponDefinition != null)
            {
                if (def.WeaponDefinition.AmmoCostPerShot <= 0f) return AmmoKind.None;
                return def.WeaponDefinition.Archetype == WeaponArchetype.MissileTorpedo
                    ? AmmoKind.Rockets
                    : AmmoKind.Shells;
            }

            string id = (def.BlockId ?? string.Empty).ToLowerInvariant();
            if (id.Contains("ion") || id.Contains("emp") || id.Contains("laser")) return AmmoKind.None;
            if (id.Contains("missile") || id.Contains("rocket") || id.Contains("launcher")) return AmmoKind.Rockets;
            return AmmoKind.Shells;
        }

        public static AmmoKind ResolveDepotOrConveyorKind(BlockDefinitionSO def)
        {
            if (def == null) return AmmoKind.None;
            if (def.AmmoType != AmmoKind.None) return def.AmmoType;

            if (def.Category == BlockCategory.AmmoDepot || def.AmmoCapacity > 0f || def.IsAmmoConveyor)
            {
                string id = (def.BlockId ?? string.Empty).ToLowerInvariant();
                if (id.Contains("cargo")) return AmmoKind.Cargo;
                if (id.Contains("fuel")) return AmmoKind.Fuel;
                return (id.Contains("rocket") || id.Contains("missile")) ? AmmoKind.Rockets : AmmoKind.Shells;
            }
            return AmmoKind.None;
        }

        public static bool IsEnergyWeapon(BlockDefinitionSO def)
        {
            return def != null
                   && def.Category == BlockCategory.Weapon
                   && ResolveWeaponAmmoKind(def) == AmmoKind.None;
        }

        public static WeaponLogisticsResult Solve(IReadOnlyList<LogisticsBlockNode> nodes)
        {
            var result = new WeaponLogisticsResult();
            if (nodes == null || nodes.Count == 0) return result;

            var cellToNode = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                Vector3Int[] cells = nodes[i].OccupiedCells;
                if (cells == null) continue;
                for (int c = 0; c < cells.Length; c++)
                    cellToNode[cells[c]] = i;
            }

            SolveAmmoNetworks(nodes, cellToNode, AmmoKind.Shells, result);
            SolveAmmoNetworks(nodes, cellToNode, AmmoKind.Rockets, result);
            SolveAmmoNetworks(nodes, cellToNode, AmmoKind.Fuel, result);
            SolveAmmoNetworks(nodes, cellToNode, AmmoKind.Cargo, result);
            SolveEnergyWeaponMultistructures(nodes, cellToNode, result);
            SolveShieldMultistructures(nodes, cellToNode, result);
            SolveThrusterMultistructures(nodes, cellToNode, result);
            SolveReactorMultistructures(nodes, cellToNode, result);
            FinalizeEnhancerConnectionStatus(nodes, result);

            return result;
        }

        /// <summary>
        /// Pre-pass for Reactor multistructure upgrades AND Reactor Fuel supply so boosted/fueled reactor MW
        /// feeds accurately into PowerNetworkSolver.
        /// </summary>
        public static WeaponLogisticsResult SolveReactorPrePass(IReadOnlyList<LogisticsBlockNode> nodes)
        {
            var tempResult = new WeaponLogisticsResult();
            if (nodes == null || nodes.Count == 0) return tempResult;

            var cellToNode = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < nodes.Count; i++)
            {
                Vector3Int[] cells = nodes[i].OccupiedCells;
                if (cells == null) continue;
                for (int c = 0; c < cells.Length; c++)
                    cellToNode[cells[c]] = i;
            }

            SolveAmmoNetworks(nodes, cellToNode, AmmoKind.Fuel, tempResult);
            SolveReactorMultistructures(nodes, cellToNode, tempResult);
            return tempResult;
        }

        public static Dictionary<int, ReactorUpgradeModifiers> SolveReactorUpgradesOnly(IReadOnlyList<LogisticsBlockNode> nodes)
        {
            return SolveReactorPrePass(nodes).ReactorUpgrades;
        }

        public static float ResolveEffectiveMaxFlatGain(BlockDefinitionSO def)
        {
            if (def == null) return 0f;
            if (def.UpgradeMaxFlatGain > 0.001f) return def.UpgradeMaxFlatGain;

            if (def.UpgradeTarget == BlockUpgradeTarget.Weapon)
            {
                return def.UpgradeStat switch
                {
                    WeaponUpgradeStat.Damage => 15f,
                    WeaponUpgradeStat.Range => 28f,
                    WeaponUpgradeStat.FireRate => 0.45f,
                    _ => 0f
                };
            }
            if (def.UpgradeTarget == BlockUpgradeTarget.Shield)
            {
                return def.ShieldUpgradeStat switch
                {
                    ShieldUpgradeStat.Capacity => 220f,
                    ShieldUpgradeStat.RechargeRate => 20f,
                    _ => 0f
                };
            }
            if (def.UpgradeTarget == BlockUpgradeTarget.Engine)
            {
                return def.ThrusterUpgradeStat switch
                {
                    ThrusterUpgradeStat.ThrustBoost => 140f,
                    ThrusterUpgradeStat.Efficiency => 100f,
                    _ => 0f
                };
            }
            if (def.UpgradeTarget == BlockUpgradeTarget.Reactor)
            {
                return def.ReactorUpgradeStat switch
                {
                    ReactorUpgradeStat.PowerOutput => 55f,
                    ReactorUpgradeStat.HeatCooling => 25f,
                    ReactorUpgradeStat.Containment => 240f,
                    _ => 0f
                };
            }
            return 0f;
        }

        public static float ComputeCappedFlatGain(float hostBaseStat, float pctBonus, float maxFlatGain, float scale)
        {
            float rawFlat = Mathf.Max(0f, hostBaseStat) * pctBonus * scale;
            if (maxFlatGain > 0.001f)
            {
                return Mathf.Min(rawFlat, maxFlatGain * scale);
            }
            return rawFlat;
        }

        public static float ComputeCappedPercentGain(float hostBaseStat, float pctBonus, float maxFlatGain, float scale)
        {
            float rawPct = pctBonus * scale;
            if (maxFlatGain > 0.001f && hostBaseStat > 0.001f)
            {
                float cappedPct = (maxFlatGain * scale) / hostBaseStat;
                return Mathf.Min(rawPct, cappedPct);
            }
            return rawPct;
        }

        public static bool IsEnhancerOrHubBlock(BlockDefinitionSO def)
        {
            if (def == null) return false;
            if (def.IsMultistructureHub && def.UpgradeTarget != BlockUpgradeTarget.None) return true;
            if (def.UpgradeTarget == BlockUpgradeTarget.Weapon && def.UpgradeStat != WeaponUpgradeStat.None) return true;
            if (def.UpgradeTarget == BlockUpgradeTarget.Shield && def.ShieldUpgradeStat != ShieldUpgradeStat.None) return true;
            if (def.UpgradeTarget == BlockUpgradeTarget.Engine && def.ThrusterUpgradeStat != ThrusterUpgradeStat.None) return true;
            if (def.UpgradeTarget == BlockUpgradeTarget.Reactor && def.ReactorUpgradeStat != ReactorUpgradeStat.None) return true;
            return false;
        }

        private static void FinalizeEnhancerConnectionStatus(IReadOnlyList<LogisticsBlockNode> nodes, WeaponLogisticsResult result)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                if (!IsEnhancerOrHubBlock(nodes[i].Definition)) continue;
                int blockIdx = nodes[i].BlockIndex;
                if (!result.EnhancerConnectedHostCount.TryGetValue(blockIdx, out int hosts) || hosts <= 0)
                {
                    result.UnconnectedEnhancerIndices.Add(blockIdx);
                }
            }
        }

        private static void RecordEnhancerLinks(
            IReadOnlyList<LogisticsBlockNode> nodes,
            Dictionary<Vector3Int, int> cellToNode,
            List<int> hubIndices,
            HashSet<int> hostNodeIndices,
            HashSet<int> upgradeNodeIndices,
            BlockUpgradeTarget systemType,
            WeaponLogisticsResult result)
        {
            if (hostNodeIndices.Count == 0) return;

            var hubSet = new HashSet<int>(hubIndices);
            int hostCount = hostNodeIndices.Count;

            // Mark every hub and upgrade module in this cluster as connected to hostCount hosts
            for (int h = 0; h < hubIndices.Count; h++)
            {
                int bIdx = nodes[hubIndices[h]].BlockIndex;
                result.EnhancerConnectedHostCount[bIdx] = Mathf.Max(result.GetEnhancerHostCount(bIdx), hostCount);
            }
            foreach (int upIdx in upgradeNodeIndices)
            {
                int bIdx = nodes[upIdx].BlockIndex;
                result.EnhancerConnectedHostCount[bIdx] = Mathf.Max(result.GetEnhancerHostCount(bIdx), hostCount);
            }

            // Record direct adjacent visual edges (Hub -> Host, Hub -> Upgrade, Hub -> Hub)
            var seenEdges = new HashSet<long>();
            for (int h = 0; h < hubIndices.Count; h++)
            {
                int hNode = hubIndices[h];
                int hBlock = nodes[hNode].BlockIndex;
                Vector3Int[] cells = nodes[hNode].OccupiedCells;
                if (cells == null) continue;

                for (int c = 0; c < cells.Length; c++)
                {
                    for (int dir = 0; dir < CardinalDirs.Length; dir++)
                    {
                        if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                        if (nbIdx == hNode) continue;

                        bool isHost = hostNodeIndices.Contains(nbIdx);
                        bool isUpgrade = upgradeNodeIndices.Contains(nbIdx);
                        bool isSiblingHub = hubSet.Contains(nbIdx);
                        if (!isHost && !isUpgrade && !isSiblingHub) continue;

                        int nbBlock = nodes[nbIdx].BlockIndex;
                        int lo = Mathf.Min(hBlock, nbBlock);
                        int hi = Mathf.Max(hBlock, nbBlock);
                        long key = ((long)lo << 32) | (uint)hi;
                        if (seenEdges.Add(key))
                        {
                            result.ActiveEnhancerLinks.Add(new MultistructureLink
                            {
                                FromBlockIndex = hBlock,
                                ToBlockIndex = nbBlock,
                                SystemType = systemType
                            });
                        }
                    }
                }
            }
        }

        private static void SolveAmmoNetworks(
            IReadOnlyList<LogisticsBlockNode> nodes,
            Dictionary<Vector3Int, int> cellToNode,
            AmmoKind kind,
            WeaponLogisticsResult result)
        {
            var visited = new HashSet<int>();
            var nodeToCluster = new Dictionary<int, AmmoClusterInfo>();
            var seenEdges = new HashSet<long>();

            void AddLogisticsEdge(int blockA, int blockB)
            {
                int lo = Mathf.Min(blockA, blockB);
                int hi = Mathf.Max(blockA, blockB);
                long key = ((long)lo << 32) | (uint)hi;
                if (seenEdges.Add(key))
                {
                    result.ActiveLogisticsLinks.Add(new LogisticsLink
                    {
                        FromBlockIndex = blockA,
                        ToBlockIndex = blockB,
                        Kind = kind
                    });
                }
            }

            // 1. Build connected components of matching Depots + Conveyors/Pipes
            for (int i = 0; i < nodes.Count; i++)
            {
                BlockDefinitionSO d = nodes[i].Definition;
                if (d == null || visited.Contains(i)) continue;

                bool isMatchingDepot = d.AmmoCapacity > 0f && ResolveDepotOrConveyorKind(d) == kind;
                bool isMatchingConveyor = d.IsAmmoConveyor && ResolveDepotOrConveyorKind(d) == kind;
                if (!isMatchingDepot && !isMatchingConveyor) continue;

                var cluster = new AmmoClusterInfo
                {
                    ClusterId = result.AmmoClusters.Count,
                    Kind = kind
                };

                var clusterNodeIndices = new List<int>();
                var queue = new Queue<int>();
                visited.Add(i);
                queue.Enqueue(i);

                while (queue.Count > 0)
                {
                    int curIdx = queue.Dequeue();
                    clusterNodeIndices.Add(curIdx);
                    LogisticsBlockNode cur = nodes[curIdx];
                    BlockDefinitionSO cd = cur.Definition;

                    nodeToCluster[curIdx] = cluster;
                    if (cd.AmmoCapacity > 0f)
                    {
                        cluster.TotalCapacity += cd.AmmoCapacity;
                        cluster.DepotBlockIndices.Add(cur.BlockIndex);
                        result.DepotToAmmoCluster[cur.BlockIndex] = cluster;
                    }
                    else if (cd.IsAmmoConveyor)
                    {
                        cluster.ConveyorBlockIndices.Add(cur.BlockIndex);
                    }

                    for (int c = 0; c < cur.OccupiedCells.Length; c++)
                    {
                        Vector3Int cell = cur.OccupiedCells[c];
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cell + CardinalDirs[dir], out int nbIdx)) continue;
                            if (nbIdx == curIdx) continue;

                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd == null) continue;

                            bool nbMatch = (nd.AmmoCapacity > 0f || nd.IsAmmoConveyor) && ResolveDepotOrConveyorKind(nd) == kind;
                            if (nbMatch)
                            {
                                AddLogisticsEdge(cur.BlockIndex, nodes[nbIdx].BlockIndex);
                                if (visited.Add(nbIdx))
                                {
                                    queue.Enqueue(nbIdx);
                                }
                            }
                        }
                    }
                }

                if (cluster.TotalCapacity > 0f)
                {
                    result.AmmoClusters.Add(cluster);
                    for (int k = 0; k < clusterNodeIndices.Count; k++)
                        result.ConnectedLogisticsIndices.Add(nodes[clusterNodeIndices[k]].BlockIndex);
                }
            }

            // 2. Connect every matching consumer (Physical Weapon for Shells/Rockets, Reactor for Fuel, Exterior Cargo Bay for Cargo)
            var activeCargoClusters = new HashSet<AmmoClusterInfo>();
            for (int i = 0; i < nodes.Count; i++)
            {
                LogisticsBlockNode cNode = nodes[i];
                bool isConsumer;
                if (kind == AmmoKind.Fuel)
                    isConsumer = cNode.Definition != null && cNode.Definition.Category == BlockCategory.Reactor && cNode.Definition.PowerGeneration > 0.01f;
                else if (kind == AmmoKind.Cargo)
                    isConsumer = cNode.Definition != null && cNode.Definition.IsCargoBay;
                else
                    isConsumer = ResolveWeaponAmmoKind(cNode.Definition) == kind;

                if (!isConsumer) continue;

                AmmoClusterInfo bestCluster = null;
                List<AmmoClusterInfo> allTouchingCargo = kind == AmmoKind.Cargo ? new List<AmmoClusterInfo>(2) : null;
                for (int c = 0; c < cNode.OccupiedCells.Length; c++)
                {
                    Vector3Int cell = cNode.OccupiedCells[c];
                    for (int dir = 0; dir < CardinalDirs.Length; dir++)
                    {
                        if (!cellToNode.TryGetValue(cell + CardinalDirs[dir], out int nbIdx)) continue;
                        if (nodeToCluster.TryGetValue(nbIdx, out AmmoClusterInfo cand) && cand.TotalCapacity > 0f)
                        {
                            AddLogisticsEdge(nodes[nbIdx].BlockIndex, cNode.BlockIndex);
                            if (kind == AmmoKind.Cargo)
                            {
                                activeCargoClusters.Add(cand);
                                if (!allTouchingCargo.Contains(cand)) allTouchingCargo.Add(cand);
                            }
                            if (bestCluster == null || cand.TotalCapacity > bestCluster.TotalCapacity)
                                bestCluster = cand;
                        }
                    }
                }

                if (bestCluster != null)
                {
                    bestCluster.WeaponBlockIndices.Add(cNode.BlockIndex);
                    if (kind == AmmoKind.Fuel)
                        result.ReactorToFuelCluster[cNode.BlockIndex] = bestCluster;
                    else if (kind == AmmoKind.Cargo)
                    {
                        result.CargoBayToCluster[cNode.BlockIndex] = bestCluster;
                        result.CargoBayToAllClusters[cNode.BlockIndex] = allTouchingCargo;
                    }
                    else
                        result.WeaponToAmmoCluster[cNode.BlockIndex] = bestCluster;
                }
                else
                {
                    if (kind == AmmoKind.Fuel)
                        result.UnfedReactorIndices.Add(cNode.BlockIndex);
                    else if (kind == AmmoKind.Cargo)
                        result.UnfedCargoBayIndices.Add(cNode.BlockIndex);
                    else
                        result.UnfedAmmoWeaponIndices.Add(cNode.BlockIndex);
                }
            }

            // 3. For Cargo Holds: mark holds linked to an Exterior Cargo Bay vs. isolated/unlinked holds (0 usable capacity!)
            if (kind == AmmoKind.Cargo)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    BlockDefinitionSO d = nodes[i].Definition;
                    if (d == null || d.AmmoCapacity <= 0.01f || ResolveDepotOrConveyorKind(d) != AmmoKind.Cargo)
                        continue;

                    if (nodeToCluster.TryGetValue(i, out AmmoClusterInfo cluster) && activeCargoClusters.Contains(cluster))
                        result.LinkedCargoHoldIndices.Add(nodes[i].BlockIndex);
                    else
                        result.UnlinkedCargoHoldIndices.Add(nodes[i].BlockIndex);
                }
            }
        }

        private static void SolveEnergyWeaponMultistructures(
            IReadOnlyList<LogisticsBlockNode> nodes,
            Dictionary<Vector3Int, int> cellToNode,
            WeaponLogisticsResult result)
        {
            var visitedHubs = new HashSet<int>();

            for (int i = 0; i < nodes.Count; i++)
            {
                BlockDefinitionSO d = nodes[i].Definition;
                if (d == null || !d.IsMultistructureHub || d.UpgradeTarget != BlockUpgradeTarget.Weapon)
                    continue;
                if (visitedHubs.Contains(i)) continue;

                // BFS all contiguous Energy Weapon Hubs
                var hubIndices = new List<int>();
                var queue = new Queue<int>();
                visitedHubs.Add(i);
                queue.Enqueue(i);

                while (queue.Count > 0)
                {
                    int curIdx = queue.Dequeue();
                    hubIndices.Add(curIdx);

                    Vector3Int[] cells = nodes[curIdx].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            if (visitedHubs.Contains(nbIdx)) continue;

                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd != null && nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Weapon)
                            {
                                visitedHubs.Add(nbIdx);
                                queue.Enqueue(nbIdx);
                            }
                        }
                    }
                }

                // Collect all adjacent Energy Weapons and all adjacent powered Upgrade Modules
                var connectedWeapons = new HashSet<int>();
                var connectedUpgrades = new HashSet<int>();

                for (int h = 0; h < hubIndices.Count; h++)
                {
                    Vector3Int[] cells = nodes[hubIndices[h]].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd == null) continue;

                            if (IsEnergyWeapon(nd))
                            {
                                connectedWeapons.Add(nbIdx);
                            }
                            else if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Weapon && nd.UpgradeStat != WeaponUpgradeStat.None)
                            {
                                connectedUpgrades.Add(nbIdx);
                            }
                        }
                    }
                }

                if (connectedWeapons.Count > 0)
                {
                    RecordEnhancerLinks(nodes, cellToNode, hubIndices, connectedWeapons, connectedUpgrades, BlockUpgradeTarget.Weapon, result);
                }

                if (connectedWeapons.Count == 0 || connectedUpgrades.Count == 0)
                    continue;

                // Apply capped upgrade bonuses per connected weapon, divided linearly by host count (1/N: e.g. 3 guns = 33% each)
                float shareScale = 1f / Mathf.Max(1, connectedWeapons.Count);

                foreach (int wNodeIdx in connectedWeapons)
                {
                    BlockDefinitionSO wDef = nodes[wNodeIdx].Definition;
                    WeaponDefinitionSO wep = wDef != null ? wDef.WeaponDefinition : null;
                    float baseRange = wep != null ? wep.Range : 120f;
                    float baseFireRate = wep != null ? (1f / Mathf.Max(0.05f, wep.FireCooldownSeconds)) : 1f;
                    float baseDamage = wep != null ? wep.BaseDamage : 20f;

                    float addRange = 0f;
                    float addFireRate = 0f;
                    float addDamage = 0f;
                    float addPen = 0f;
                    float addHullMult = 0f;
                    float addShotPower = 0f;
                    int activeUpgrades = 0;

                    foreach (int upIdx in connectedUpgrades)
                    {
                        LogisticsBlockNode up = nodes[upIdx];
                        float eff = up.PowerEfficiency;
                        if (eff <= 0.01f) continue;

                        activeUpgrades++;
                        float scale = eff * shareScale;
                        float maxFlat = ResolveEffectiveMaxFlatGain(up.Definition);
                        addShotPower += up.Definition.UpgradeShotPowerMultiplier * eff;

                        switch (up.Definition.UpgradeStat)
                        {
                            case WeaponUpgradeStat.Range:
                                addRange += ComputeCappedPercentGain(baseRange, up.Definition.UpgradeBonusValue, maxFlat, scale);
                                break;
                            case WeaponUpgradeStat.FireRate:
                                addFireRate += ComputeCappedPercentGain(baseFireRate, up.Definition.UpgradeBonusValue, maxFlat, scale);
                                break;
                            case WeaponUpgradeStat.Damage:
                                addDamage += ComputeCappedPercentGain(baseDamage, up.Definition.UpgradeBonusValue, maxFlat, scale);
                                break;
                            case WeaponUpgradeStat.ArmorPenetration:
                                addPen += up.Definition.UpgradeBonusValue * scale;
                                addHullMult += 0.20f * scale;
                                break;
                        }
                    }

                    if (activeUpgrades == 0) continue;

                    int blockIdx = nodes[wNodeIdx].BlockIndex;
                    WeaponUpgradeModifiers mods = result.GetUpgradeModifiers(blockIdx);
                    mods.ConnectedHubCount += hubIndices.Count;
                    mods.ConnectedUpgradeCount += activeUpgrades;
                    mods.RangeMultiplier += addRange;
                    mods.FireRateMultiplier += addFireRate;
                    mods.DamageMultiplier += addDamage;
                    mods.BonusArmorPenetration += addPen;
                    mods.BonusHullMultiplier += addHullMult;
                    mods.ShotPowerCostMultiplier += addShotPower;
                    result.WeaponUpgrades[blockIdx] = mods;
                }
            }
        }

        private static void SolveShieldMultistructures(
            IReadOnlyList<LogisticsBlockNode> nodes,
            Dictionary<Vector3Int, int> cellToNode,
            WeaponLogisticsResult result)
        {
            var visitedHubs = new HashSet<int>();

            for (int i = 0; i < nodes.Count; i++)
            {
                BlockDefinitionSO d = nodes[i].Definition;
                if (d == null || !d.IsMultistructureHub || d.UpgradeTarget != BlockUpgradeTarget.Shield)
                    continue;
                if (visitedHubs.Contains(i)) continue;

                // BFS all contiguous Shield Hubs
                var hubIndices = new List<int>();
                var queue = new Queue<int>();
                visitedHubs.Add(i);
                queue.Enqueue(i);

                while (queue.Count > 0)
                {
                    int curIdx = queue.Dequeue();
                    hubIndices.Add(curIdx);

                    Vector3Int[] cells = nodes[curIdx].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            if (visitedHubs.Contains(nbIdx)) continue;

                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd != null && nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Shield)
                            {
                                visitedHubs.Add(nbIdx);
                                queue.Enqueue(nbIdx);
                            }
                        }
                    }
                }

                // Collect all adjacent Shield Generators and all adjacent powered Shield Upgrade Modules
                var connectedShields = new HashSet<int>();
                var connectedUpgrades = new HashSet<int>();

                for (int h = 0; h < hubIndices.Count; h++)
                {
                    Vector3Int[] cells = nodes[hubIndices[h]].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd == null) continue;

                            if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Shield && nd.ShieldUpgradeStat != ShieldUpgradeStat.None)
                            {
                                connectedUpgrades.Add(nbIdx);
                            }
                            else if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.None && nd.ShieldCapacity > 0.01f)
                            {
                                connectedShields.Add(nbIdx);
                            }
                        }
                    }
                }

                if (connectedShields.Count > 0)
                {
                    RecordEnhancerLinks(nodes, cellToNode, hubIndices, connectedShields, connectedUpgrades, BlockUpgradeTarget.Shield, result);
                }

                if (connectedShields.Count == 0 || connectedUpgrades.Count == 0)
                    continue;

                float shareScale = 1f / Mathf.Max(1, connectedShields.Count);

                foreach (int sNodeIdx in connectedShields)
                {
                    BlockDefinitionSO sDef = nodes[sNodeIdx].Definition;
                    float baseCap = sDef != null ? sDef.ShieldCapacity : 480f;
                    float baseRegen = baseCap * 0.05f;

                    float addCap = 0f;
                    float addRegen = 0f;
                    float delayReduction = 0f;
                    float addResist = 0f;
                    float rebootReduction = 0f;
                    int activeUpgrades = 0;

                    foreach (int upIdx in connectedUpgrades)
                    {
                        LogisticsBlockNode up = nodes[upIdx];
                        float eff = up.PowerEfficiency;
                        if (eff <= 0.01f) continue;

                        activeUpgrades++;
                        float scale = eff * shareScale;
                        float maxFlat = ResolveEffectiveMaxFlatGain(up.Definition);

                        switch (up.Definition.ShieldUpgradeStat)
                        {
                            case ShieldUpgradeStat.Capacity:
                                addCap += ComputeCappedPercentGain(baseCap, up.Definition.UpgradeBonusValue, maxFlat, scale);
                                break;
                            case ShieldUpgradeStat.RechargeRate:
                                addRegen += ComputeCappedPercentGain(baseRegen, up.Definition.UpgradeBonusValue, maxFlat, scale);
                                delayReduction += 0.14f * scale;
                                break;
                            case ShieldUpgradeStat.DamageResistance:
                                addResist += up.Definition.UpgradeBonusValue * scale;
                                break;
                            case ShieldUpgradeStat.FastReboot:
                                rebootReduction += up.Definition.UpgradeBonusValue * scale;
                                addRegen += ComputeCappedPercentGain(baseRegen, 0.20f, 12f, scale);
                                break;
                        }
                    }

                    if (activeUpgrades == 0) continue;

                    int blockIdx = nodes[sNodeIdx].BlockIndex;
                    ShieldUpgradeModifiers mods = result.GetShieldUpgradeModifiers(blockIdx);
                    mods.ConnectedHubCount += hubIndices.Count;
                    mods.ConnectedUpgradeCount += activeUpgrades;
                    mods.CapacityMultiplier += addCap;
                    mods.RegenRateMultiplier += addRegen;
                    mods.DelayMultiplier = Mathf.Clamp(mods.DelayMultiplier - delayReduction, 0.35f, 1f);
                    mods.DamageResistance = Mathf.Clamp(mods.DamageResistance + addResist, 0f, 0.55f);
                    mods.RebootThresholdMult = Mathf.Clamp(mods.RebootThresholdMult - rebootReduction, 0.40f, 1f);
                    result.ShieldUpgrades[blockIdx] = mods;
                }
            }
        }

        private static void SolveThrusterMultistructures(
            IReadOnlyList<LogisticsBlockNode> nodes,
            Dictionary<Vector3Int, int> cellToNode,
            WeaponLogisticsResult result)
        {
            var visitedHubs = new HashSet<int>();

            for (int i = 0; i < nodes.Count; i++)
            {
                BlockDefinitionSO d = nodes[i].Definition;
                if (d == null || !d.IsMultistructureHub || d.UpgradeTarget != BlockUpgradeTarget.Engine)
                    continue;
                if (visitedHubs.Contains(i)) continue;

                // BFS all contiguous Thruster Manifold Hubs
                var hubIndices = new List<int>();
                var queue = new Queue<int>();
                visitedHubs.Add(i);
                queue.Enqueue(i);

                while (queue.Count > 0)
                {
                    int curIdx = queue.Dequeue();
                    hubIndices.Add(curIdx);

                    Vector3Int[] cells = nodes[curIdx].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            if (visitedHubs.Contains(nbIdx)) continue;

                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd != null && nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Engine)
                            {
                                visitedHubs.Add(nbIdx);
                                queue.Enqueue(nbIdx);
                            }
                        }
                    }
                }

                // Collect all adjacent Thrusters and all adjacent Thruster Upgrade Modules
                var connectedThrusters = new HashSet<int>();
                var connectedUpgrades = new HashSet<int>();

                for (int h = 0; h < hubIndices.Count; h++)
                {
                    Vector3Int[] cells = nodes[hubIndices[h]].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd == null) continue;

                            if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Engine && nd.ThrusterUpgradeStat != ThrusterUpgradeStat.None)
                            {
                                connectedUpgrades.Add(nbIdx);
                            }
                            else if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.None && nd.ThrustForce > 0.01f)
                            {
                                connectedThrusters.Add(nbIdx);
                            }
                        }
                    }
                }

                if (connectedThrusters.Count > 0)
                {
                    RecordEnhancerLinks(nodes, cellToNode, hubIndices, connectedThrusters, connectedUpgrades, BlockUpgradeTarget.Engine, result);
                }

                if (connectedThrusters.Count == 0 || connectedUpgrades.Count == 0)
                    continue;

                float shareScale = 1f / Mathf.Max(1, connectedThrusters.Count);

                foreach (int tNodeIdx in connectedThrusters)
                {
                    BlockDefinitionSO tDef = nodes[tNodeIdx].Definition;
                    float baseThrust = tDef != null ? tDef.ThrustForce : 100f;

                    float addThrust = 0f;
                    float rampReduction = 0f;
                    float addVectorTorque = 0f;
                    int activeUpgrades = 0;

                    foreach (int upIdx in connectedUpgrades)
                    {
                        LogisticsBlockNode up = nodes[upIdx];
                        float eff = up.PowerEfficiency;
                        if (eff <= 0.01f) continue;

                        activeUpgrades++;
                        float scale = eff * shareScale;
                        float maxFlat = ResolveEffectiveMaxFlatGain(up.Definition);

                        switch (up.Definition.ThrusterUpgradeStat)
                        {
                            case ThrusterUpgradeStat.ThrustBoost:
                                addThrust += ComputeCappedPercentGain(baseThrust, up.Definition.UpgradeBonusValue, maxFlat, scale);
                                break;
                            case ThrusterUpgradeStat.RampUpSpeed:
                                rampReduction += up.Definition.UpgradeBonusValue * scale;
                                break;
                            case ThrusterUpgradeStat.Efficiency:
                                addThrust += ComputeCappedPercentGain(baseThrust, up.Definition.UpgradeBonusValue, maxFlat, scale);
                                rampReduction += 0.08f * scale;
                                break;
                            case ThrusterUpgradeStat.VectorTorque:
                                addVectorTorque += up.Definition.UpgradeBonusValue * scale;
                                break;
                        }
                    }

                    if (activeUpgrades == 0) continue;

                    int blockIdx = nodes[tNodeIdx].BlockIndex;
                    ThrusterUpgradeModifiers mods = result.GetThrusterUpgradeModifiers(blockIdx);
                    mods.ConnectedHubCount += hubIndices.Count;
                    mods.ConnectedUpgradeCount += activeUpgrades;
                    mods.ThrustMultiplier += addThrust;
                    mods.RampUpMultiplier = Mathf.Clamp(mods.RampUpMultiplier - rampReduction, 0.25f, 1f);
                    mods.BonusVectorTorque += addVectorTorque;
                    result.ThrusterUpgrades[blockIdx] = mods;
                }
            }
        }

        private static void SolveReactorMultistructures(
            IReadOnlyList<LogisticsBlockNode> nodes,
            Dictionary<Vector3Int, int> cellToNode,
            WeaponLogisticsResult result)
        {
            var visitedHubs = new HashSet<int>();

            for (int i = 0; i < nodes.Count; i++)
            {
                BlockDefinitionSO d = nodes[i].Definition;
                if (d == null || !d.IsMultistructureHub || d.UpgradeTarget != BlockUpgradeTarget.Reactor)
                    continue;
                if (visitedHubs.Contains(i)) continue;

                // BFS all contiguous Reactor Manifold Hubs
                var hubIndices = new List<int>();
                var queue = new Queue<int>();
                visitedHubs.Add(i);
                queue.Enqueue(i);

                while (queue.Count > 0)
                {
                    int curIdx = queue.Dequeue();
                    hubIndices.Add(curIdx);

                    Vector3Int[] cells = nodes[curIdx].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            if (visitedHubs.Contains(nbIdx)) continue;

                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd != null && nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Reactor)
                            {
                                visitedHubs.Add(nbIdx);
                                queue.Enqueue(nbIdx);
                            }
                        }
                    }
                }

                // Collect all adjacent Reactors and all adjacent Reactor Upgrade Modules
                var connectedReactors = new HashSet<int>();
                var connectedUpgrades = new HashSet<int>();

                for (int h = 0; h < hubIndices.Count; h++)
                {
                    Vector3Int[] cells = nodes[hubIndices[h]].OccupiedCells;
                    for (int c = 0; c < cells.Length; c++)
                    {
                        for (int dir = 0; dir < CardinalDirs.Length; dir++)
                        {
                            if (!cellToNode.TryGetValue(cells[c] + CardinalDirs[dir], out int nbIdx)) continue;
                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd == null) continue;

                            if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Reactor && nd.ReactorUpgradeStat != ReactorUpgradeStat.None)
                            {
                                connectedUpgrades.Add(nbIdx);
                            }
                            else if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.None && nd.Category == BlockCategory.Reactor && nd.PowerGeneration > 0.01f)
                            {
                                connectedReactors.Add(nbIdx);
                            }
                        }
                    }
                }

                if (connectedReactors.Count > 0)
                {
                    RecordEnhancerLinks(nodes, cellToNode, hubIndices, connectedReactors, connectedUpgrades, BlockUpgradeTarget.Reactor, result);
                }

                if (connectedReactors.Count == 0 || connectedUpgrades.Count == 0)
                    continue;

                float shareScale = 1f / Mathf.Max(1, connectedReactors.Count);

                foreach (int rNodeIdx in connectedReactors)
                {
                    BlockDefinitionSO rDef = nodes[rNodeIdx].Definition;
                    float basePower = rDef != null ? rDef.PowerGeneration : 80f;
                    float baseHeat = rDef != null ? rDef.HeatGeneration : 15f;
                    float baseHp = rDef != null ? rDef.MaxHealth : 140f;

                    float bonusPower = 0f;
                    float heatReduction = 0f;
                    float bonusHp = 0f;
                    float blastReduction = 0f;
                    int activeUpgrades = 0;

                    foreach (int upIdx in connectedUpgrades)
                    {
                        LogisticsBlockNode up = nodes[upIdx];
                        activeUpgrades++;
                        float maxFlat = ResolveEffectiveMaxFlatGain(up.Definition);

                        switch (up.Definition.ReactorUpgradeStat)
                        {
                            case ReactorUpgradeStat.PowerOutput:
                                bonusPower += ComputeCappedFlatGain(basePower, up.Definition.UpgradeBonusValue, maxFlat, shareScale);
                                break;
                            case ReactorUpgradeStat.HeatCooling:
                                heatReduction += ComputeCappedFlatGain(baseHeat, up.Definition.UpgradeBonusValue, maxFlat, shareScale);
                                break;
                            case ReactorUpgradeStat.Containment:
                                bonusHp += ComputeCappedFlatGain(baseHp, up.Definition.UpgradeBonusValue, maxFlat, shareScale);
                                blastReduction += 0.15f * shareScale;
                                break;
                        }
                    }

                    if (activeUpgrades == 0) continue;

                    int blockIdx = nodes[rNodeIdx].BlockIndex;
                    ReactorUpgradeModifiers mods = result.GetReactorUpgradeModifiers(blockIdx);
                    mods.ConnectedHubCount += hubIndices.Count;
                    mods.ConnectedUpgradeCount += activeUpgrades;
                    mods.BonusPowerMW += bonusPower;
                    mods.HeatReduction += heatReduction;
                    mods.BonusMaxHealth += bonusHp;
                    mods.BlastRadiusMultiplier = Mathf.Clamp(mods.BlastRadiusMultiplier - blastReduction, 0.45f, 1f);
                    result.ReactorUpgrades[blockIdx] = mods;
                }
            }
        }
    }
}
