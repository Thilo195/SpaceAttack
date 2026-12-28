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

    public struct MultistructureLink
    {
        public int FromBlockIndex;
        public int ToBlockIndex;
        public BlockUpgradeTarget SystemType;
    }

    public class WeaponLogisticsResult
    {
        public readonly List<AmmoClusterInfo> AmmoClusters = new();
        public readonly Dictionary<int, AmmoClusterInfo> WeaponToAmmoCluster = new();
        public readonly Dictionary<int, AmmoClusterInfo> DepotToAmmoCluster = new();
        public readonly HashSet<int> UnfedAmmoWeaponIndices = new();
        public readonly Dictionary<int, WeaponUpgradeModifiers> WeaponUpgrades = new();
        public readonly Dictionary<int, ShieldUpgradeModifiers> ShieldUpgrades = new();
        public readonly Dictionary<int, ThrusterUpgradeModifiers> ThrusterUpgrades = new();

        // Connection tracking for ALL multistructure Hubs & Upgrade Modules (Weapon, Shield, Thruster)
        public readonly Dictionary<int, int> EnhancerConnectedHostCount = new();
        public readonly HashSet<int> UnconnectedEnhancerIndices = new();
        public readonly List<MultistructureLink> ActiveEnhancerLinks = new();

        public WeaponUpgradeModifiers GetUpgradeModifiers(int blockIndex) =>
            WeaponUpgrades.TryGetValue(blockIndex, out WeaponUpgradeModifiers mods) ? mods : WeaponUpgradeModifiers.Identity;

        public ShieldUpgradeModifiers GetShieldUpgradeModifiers(int blockIndex) =>
            ShieldUpgrades.TryGetValue(blockIndex, out ShieldUpgradeModifiers mods) ? mods : ShieldUpgradeModifiers.Identity;

        public ThrusterUpgradeModifiers GetThrusterUpgradeModifiers(int blockIndex) =>
            ThrusterUpgrades.TryGetValue(blockIndex, out ThrusterUpgradeModifiers mods) ? mods : ThrusterUpgradeModifiers.Identity;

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
            SolveEnergyWeaponMultistructures(nodes, cellToNode, result);
            SolveShieldMultistructures(nodes, cellToNode, result);
            SolveThrusterMultistructures(nodes, cellToNode, result);
            FinalizeEnhancerConnectionStatus(nodes, result);

            return result;
        }

        public static bool IsEnhancerOrHubBlock(BlockDefinitionSO def)
        {
            if (def == null) return false;
            if (def.IsMultistructureHub && def.UpgradeTarget != BlockUpgradeTarget.None) return true;
            if (def.UpgradeTarget == BlockUpgradeTarget.Weapon && def.UpgradeStat != WeaponUpgradeStat.None) return true;
            if (def.UpgradeTarget == BlockUpgradeTarget.Shield && def.ShieldUpgradeStat != ShieldUpgradeStat.None) return true;
            if (def.UpgradeTarget == BlockUpgradeTarget.Engine && def.ThrusterUpgradeStat != ThrusterUpgradeStat.None) return true;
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

            // 1. Build connected components of matching Depots + Conveyors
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

                var queue = new Queue<int>();
                visited.Add(i);
                queue.Enqueue(i);

                while (queue.Count > 0)
                {
                    int curIdx = queue.Dequeue();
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
                            if (visited.Contains(nbIdx)) continue;

                            BlockDefinitionSO nd = nodes[nbIdx].Definition;
                            if (nd == null) continue;

                            bool nbMatch = (nd.AmmoCapacity > 0f || nd.IsAmmoConveyor) && ResolveDepotOrConveyorKind(nd) == kind;
                            if (nbMatch)
                            {
                                visited.Add(nbIdx);
                                queue.Enqueue(nbIdx);
                            }
                        }
                    }
                }

                if (cluster.TotalCapacity > 0f)
                {
                    result.AmmoClusters.Add(cluster);
                }
            }

            // 2. Connect every matching physical-ammo Weapon to an adjacent Depot/Conveyor cluster
            for (int i = 0; i < nodes.Count; i++)
            {
                LogisticsBlockNode wNode = nodes[i];
                if (ResolveWeaponAmmoKind(wNode.Definition) != kind) continue;

                AmmoClusterInfo bestCluster = null;
                for (int c = 0; c < wNode.OccupiedCells.Length; c++)
                {
                    Vector3Int cell = wNode.OccupiedCells[c];
                    for (int dir = 0; dir < CardinalDirs.Length; dir++)
                    {
                        if (!cellToNode.TryGetValue(cell + CardinalDirs[dir], out int nbIdx)) continue;
                        if (nodeToCluster.TryGetValue(nbIdx, out AmmoClusterInfo cand) && cand.TotalCapacity > 0f)
                        {
                            if (bestCluster == null || cand.TotalCapacity > bestCluster.TotalCapacity)
                                bestCluster = cand;
                        }
                    }
                }

                if (bestCluster != null)
                {
                    bestCluster.WeaponBlockIndices.Add(wNode.BlockIndex);
                    result.WeaponToAmmoCluster[wNode.BlockIndex] = bestCluster;
                }
                else
                {
                    result.UnfedAmmoWeaponIndices.Add(wNode.BlockIndex);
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

                // Sum upgrade bonuses (weighted by each upgrade module's power efficiency; shared across multiple guns on the same hub)
                float shareScale = 1f / Mathf.Sqrt(connectedWeapons.Count);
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
                    float val = up.Definition.UpgradeBonusValue * eff * shareScale;
                    addShotPower += up.Definition.UpgradeShotPowerMultiplier * eff;

                    switch (up.Definition.UpgradeStat)
                    {
                        case WeaponUpgradeStat.Range:
                            addRange += val;
                            break;
                        case WeaponUpgradeStat.FireRate:
                            addFireRate += val;
                            break;
                        case WeaponUpgradeStat.Damage:
                            addDamage += val;
                            break;
                        case WeaponUpgradeStat.ArmorPenetration:
                            addPen += val;
                            addHullMult += 0.20f * eff * shareScale;
                            break;
                    }
                }

                if (activeUpgrades == 0) continue;

                foreach (int wNodeIdx in connectedWeapons)
                {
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

                            if (nd.Category == BlockCategory.Shield || nd.ShieldCapacity > 0.01f)
                            {
                                connectedShields.Add(nbIdx);
                            }
                            else if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Shield && nd.ShieldUpgradeStat != ShieldUpgradeStat.None)
                            {
                                connectedUpgrades.Add(nbIdx);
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

                float shareScale = 1f / Mathf.Sqrt(connectedShields.Count);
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
                    float val = up.Definition.UpgradeBonusValue * eff * shareScale;

                    switch (up.Definition.ShieldUpgradeStat)
                    {
                        case ShieldUpgradeStat.Capacity:
                            addCap += val;
                            break;
                        case ShieldUpgradeStat.RechargeRate:
                            addRegen += val;
                            delayReduction += 0.14f * eff * shareScale;
                            break;
                        case ShieldUpgradeStat.DamageResistance:
                            addResist += val;
                            break;
                        case ShieldUpgradeStat.FastReboot:
                            rebootReduction += val;
                            addRegen += 0.20f * eff * shareScale;
                            break;
                    }
                }

                if (activeUpgrades == 0) continue;

                foreach (int sNodeIdx in connectedShields)
                {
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

                            if (nd.Category == BlockCategory.Engine || nd.ThrustForce > 0.01f)
                            {
                                connectedThrusters.Add(nbIdx);
                            }
                            else if (!nd.IsMultistructureHub && nd.UpgradeTarget == BlockUpgradeTarget.Engine && nd.ThrusterUpgradeStat != ThrusterUpgradeStat.None)
                            {
                                connectedUpgrades.Add(nbIdx);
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

                float shareScale = 1f / Mathf.Sqrt(connectedThrusters.Count);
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
                    float val = up.Definition.UpgradeBonusValue * eff * shareScale;

                    switch (up.Definition.ThrusterUpgradeStat)
                    {
                        case ThrusterUpgradeStat.ThrustBoost:
                            addThrust += val;
                            break;
                        case ThrusterUpgradeStat.RampUpSpeed:
                            rampReduction += val;
                            break;
                        case ThrusterUpgradeStat.Efficiency:
                            addThrust += val;
                            rampReduction += 0.08f * eff * shareScale;
                            break;
                        case ThrusterUpgradeStat.VectorTorque:
                            addVectorTorque += val;
                            break;
                    }
                }

                if (activeUpgrades == 0) continue;

                foreach (int tNodeIdx in connectedThrusters)
                {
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
    }
}
