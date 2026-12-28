using System.Collections.Generic;
using UnityEngine;

namespace VoxelStarship.Core
{
    public struct PowerBlockNode
    {
        public int BlockIndex;
        public BlockDefinitionSO Definition;
        public Vector3Int[] OccupiedCells;
        public float EffectivePowerGeneration;
        public float PowerDemand;
    }

    public struct PowerFlowEdge
    {
        public Vector3Int FromCell;
        public Vector3Int ToCell;
        public int Depth;
        public float FlowMW;
        public float CapacityMW;
        public CableTier EmbeddedTier;
        public bool IsHeavyConduit;
        public bool IsConsumerFeed;
        public bool IsOverloaded => CapacityMW > 0f && FlowMW > CapacityMW + 0.01f;
    }

    public class PowerNetworkResult
    {
        public float TotalPowerGeneration;
        public float TotalPowerDemand;
        public float ConnectedPowerDemand;
        public float GlobalSupplyRatio = 1f;

        public readonly HashSet<int> GeneratorBlockIndices = new();
        public readonly HashSet<int> ConsumerBlockIndices = new();
        public readonly HashSet<int> PoweredBlockIndices = new();
        public readonly HashSet<int> UnpoweredBlockIndices = new();
        public readonly Dictionary<int, float> BlockPowerEfficiency = new();

        public readonly Dictionary<Vector3Int, int> CellDepth = new();
        public readonly Dictionary<Vector3Int, float> CellCapacityMW = new();
        public readonly Dictionary<Vector3Int, float> CellFlowMW = new();
        public readonly Dictionary<Vector3Int, CableTier> CellCableTier = new();
        public readonly HashSet<Vector3Int> HeavyConduitCells = new();
        public readonly HashSet<Vector3Int> GeneratorCells = new();
        public readonly HashSet<Vector3Int> OverloadedCells = new();
        public readonly List<PowerFlowEdge> FlowEdges = new();

        public float GetBlockEfficiency(int blockIndex) =>
            BlockPowerEfficiency.TryGetValue(blockIndex, out float eff) ? eff : 1f;
    }

    /// <summary>
    /// Shared BFS power-routing and cable-bandwidth solver used by both ShipValidator (Editor)
    /// and ShipCompiler (Combat). Computes hop-depths from Reactors, per-cell MW flow,
    /// cable overload bottlenecks, and per-block power efficiency.
    /// </summary>
    public static class PowerNetworkSolver
    {
        private static readonly Vector3Int[] CardinalDirs =
        {
            Vector3Int.right, Vector3Int.left,
            Vector3Int.up, Vector3Int.down,
            Vector3Int.forward, Vector3Int.back
        };

        public static PowerNetworkResult Solve(
            IReadOnlyList<PowerBlockNode> nodes,
            IReadOnlyDictionary<Vector3Int, CableTier> embeddedCables)
        {
            var result = new PowerNetworkResult();
            if (nodes == null || nodes.Count == 0) return result;

            var conductiveCapacity = new Dictionary<Vector3Int, float>();
            var cellToBlock = new Dictionary<Vector3Int, int>();

            // 1. Register all cells: Generators, Heavy Conduits, Embedded Cables, Consumers
            for (int i = 0; i < nodes.Count; i++)
            {
                PowerBlockNode n = nodes[i];
                if (n.Definition == null || n.OccupiedCells == null) continue;

                bool isGen = n.EffectivePowerGeneration > 0.01f;
                bool isConduit = n.Definition.BuiltInPowerTransferCapacity > 0.01f
                                 || n.Definition.Category == BlockCategory.PowerConduit;
                bool isConsumer = n.PowerDemand > 0.01f;

                if (isGen)
                {
                    result.GeneratorBlockIndices.Add(n.BlockIndex);
                    result.TotalPowerGeneration += n.EffectivePowerGeneration;
                }

                if (isConsumer)
                {
                    result.ConsumerBlockIndices.Add(n.BlockIndex);
                    result.TotalPowerDemand += n.PowerDemand;
                }

                for (int c = 0; c < n.OccupiedCells.Length; c++)
                {
                    Vector3Int cell = n.OccupiedCells[c];
                    cellToBlock[cell] = n.BlockIndex;

                    float cap = 0f;

                    if (isGen)
                    {
                        result.GeneratorCells.Add(cell);
                        cap = Mathf.Max(cap, Mathf.Max(200f, n.EffectivePowerGeneration * 4f));
                    }

                    if (isConduit)
                    {
                        result.HeavyConduitCells.Add(cell);
                        float busCap = n.Definition.BuiltInPowerTransferCapacity > 0.01f
                            ? n.Definition.BuiltInPowerTransferCapacity
                            : 2500f;
                        cap = Mathf.Max(cap, busCap);
                    }

                    if (embeddedCables != null && embeddedCables.TryGetValue(cell, out CableTier tier) && tier != CableTier.None)
                    {
                        result.CellCableTier[cell] = tier;
                        cap = Mathf.Max(cap, CableTierInfo.GetCapacityMW(tier));
                    }

                    if (cap > 0f)
                    {
                        conductiveCapacity[cell] = cap;
                        result.CellCapacityMW[cell] = cap;
                        result.CellFlowMW[cell] = 0f;
                    }
                }
            }

            // 2. Multi-source BFS outward from all Generator cells to compute reachability & CellDepth
            var baseParentMap = new Dictionary<Vector3Int, Vector3Int>();
            var queue = new Queue<Vector3Int>();

            foreach (Vector3Int genCell in result.GeneratorCells)
            {
                result.CellDepth[genCell] = 0;
                queue.Enqueue(genCell);
            }

            while (queue.Count > 0)
            {
                Vector3Int current = queue.Dequeue();
                int nextDepth = result.CellDepth[current] + 1;

                for (int d = 0; d < CardinalDirs.Length; d++)
                {
                    Vector3Int neighbor = current + CardinalDirs[d];
                    if (!conductiveCapacity.ContainsKey(neighbor)) continue;
                    if (result.CellDepth.ContainsKey(neighbor)) continue;

                    result.CellDepth[neighbor] = nextDepth;
                    baseParentMap[neighbor] = current;
                    queue.Enqueue(neighbor);
                }
            }

            // 3. Multi-path capacitated flow routing (splits large loads across parallel adjacent cables/conduits!)
            var remainingCap = new Dictionary<Vector3Int, float>(conductiveCapacity.Count);
            foreach (var kvp in conductiveCapacity)
            {
                remainingCap[kvp.Key] = result.GeneratorCells.Contains(kvp.Key) ? float.PositiveInfinity : kvp.Value;
            }

            var edgeFlow = new Dictionary<(Vector3Int from, Vector3Int to), float>();
            var consumerEdges = new List<(Vector3Int from, Vector3Int to, int depth, float demand)>();
            var consumerDelivered = new Dictionary<int, (float delivered, float demand)>();

            // Reusable scratch collections for per-consumer shortest-augmenting-path BFS
            var bfsParent = new Dictionary<Vector3Int, Vector3Int>();
            var bfsVisited = new HashSet<Vector3Int>();
            var bfsQueue = new Queue<Vector3Int>();

            bool TryFindSupplyPath(
                HashSet<Vector3Int> targetFeedCells,
                bool respectCapacity,
                out Vector3Int hitFeedCell,
                out List<Vector3Int> pathFromGenToFeed)
            {
                hitFeedCell = default;
                pathFromGenToFeed = null;

                bfsParent.Clear();
                bfsVisited.Clear();
                bfsQueue.Clear();

                foreach (Vector3Int genCell in result.GeneratorCells)
                {
                    if (targetFeedCells.Contains(genCell))
                    {
                        hitFeedCell = genCell;
                        pathFromGenToFeed = new List<Vector3Int> { genCell };
                        return true;
                    }
                    bfsVisited.Add(genCell);
                    bfsQueue.Enqueue(genCell);
                }

                while (bfsQueue.Count > 0)
                {
                    Vector3Int cur = bfsQueue.Dequeue();
                    for (int d = 0; d < CardinalDirs.Length; d++)
                    {
                        Vector3Int nb = cur + CardinalDirs[d];
                        if (!conductiveCapacity.ContainsKey(nb)) continue;
                        if (bfsVisited.Contains(nb)) continue;
                        if (respectCapacity && remainingCap[nb] <= 0.01f) continue;

                        bfsVisited.Add(nb);
                        bfsParent[nb] = cur;

                        if (targetFeedCells.Contains(nb))
                        {
                            hitFeedCell = nb;
                            pathFromGenToFeed = new List<Vector3Int>();
                            Vector3Int trace = nb;
                            int guard = 0;
                            while (guard++ < 4096)
                            {
                                pathFromGenToFeed.Add(trace);
                                if (!bfsParent.TryGetValue(trace, out Vector3Int prev)) break;
                                trace = prev;
                            }
                            pathFromGenToFeed.Reverse();
                            return true;
                        }

                        bfsQueue.Enqueue(nb);
                    }
                }

                return false;
            }

            void PushFlowAlongPath(List<Vector3Int> path, float amount, bool consumeCapacity)
            {
                for (int p = 0; p < path.Count; p++)
                {
                    Vector3Int cell = path[p];
                    if (result.CellFlowMW.ContainsKey(cell))
                        result.CellFlowMW[cell] += amount;

                    if (consumeCapacity && !result.GeneratorCells.Contains(cell))
                        remainingCap[cell] = Mathf.Max(0f, remainingCap[cell] - amount);

                    if (p > 0)
                    {
                        var edgeKey = (path[p - 1], cell);
                        edgeFlow.TryGetValue(edgeKey, out float prevFlow);
                        edgeFlow[edgeKey] = prevFlow + amount;
                    }
                }
            }

            for (int i = 0; i < nodes.Count; i++)
            {
                PowerBlockNode n = nodes[i];
                if (n.PowerDemand <= 0.01f || n.OccupiedCells == null) continue;

                // Collect ALL reachable conductive feed cells touching or inside this consumer
                var feedCellToConsumerCell = new Dictionary<Vector3Int, (Vector3Int consumerCell, bool isInside)>();
                var feedSet = new HashSet<Vector3Int>();

                for (int c = 0; c < n.OccupiedCells.Length; c++)
                {
                    Vector3Int cell = n.OccupiedCells[c];

                    if (result.CellDepth.ContainsKey(cell))
                    {
                        feedSet.Add(cell);
                        feedCellToConsumerCell[cell] = (cell, true);
                    }

                    for (int d = 0; d < CardinalDirs.Length; d++)
                    {
                        Vector3Int adj = cell + CardinalDirs[d];
                        if (!result.CellDepth.ContainsKey(adj)) continue;
                        if (feedSet.Add(adj))
                        {
                            feedCellToConsumerCell[adj] = (cell, false);
                        }
                    }
                }

                if (feedSet.Count == 0)
                {
                    result.UnpoweredBlockIndices.Add(n.BlockIndex);
                    result.BlockPowerEfficiency[n.BlockIndex] = 0f;
                    continue;
                }

                result.PoweredBlockIndices.Add(n.BlockIndex);
                result.ConnectedPowerDemand += n.PowerDemand;

                float remainingDemand = n.PowerDemand;
                float delivered = 0f;
                var feedUsed = new Dictionary<Vector3Int, float>();

                // Fast-path: trace along the already-computed shortest baseParentMap path from the shallowest feed cell.
                // If unsaturated, avoids running a full graph BFS per consumer (10x-30x faster on huge ships!).
                Vector3Int shallowestFeed = default;
                int bestDepth = int.MaxValue;
                foreach (Vector3Int fc in feedSet)
                {
                    if (result.CellDepth.TryGetValue(fc, out int fd) && fd < bestDepth)
                    {
                        bestDepth = fd;
                        shallowestFeed = fc;
                    }
                }

                if (bestDepth < int.MaxValue)
                {
                    var fastPath = new List<Vector3Int>(bestDepth + 1);
                    Vector3Int trace = shallowestFeed;
                    float fastBottleneck = remainingDemand;
                    bool validFastPath = true;
                    int guard = 0;

                    while (guard++ < 4096)
                    {
                        fastPath.Add(trace);
                        if (!result.GeneratorCells.Contains(trace))
                        {
                            float rem = remainingCap.TryGetValue(trace, out float rc) ? rc : 0f;
                            if (rem < fastBottleneck) fastBottleneck = rem;
                            if (fastBottleneck <= 0.001f)
                            {
                                validFastPath = false;
                                break;
                            }
                        }
                        if (result.GeneratorCells.Contains(trace)) break;
                        if (!baseParentMap.TryGetValue(trace, out Vector3Int prev))
                        {
                            validFastPath = false;
                            break;
                        }
                        trace = prev;
                    }

                    if (validFastPath && fastBottleneck > 0.001f)
                    {
                        fastPath.Reverse();
                        PushFlowAlongPath(fastPath, fastBottleneck, consumeCapacity: true);
                        remainingDemand -= fastBottleneck;
                        delivered += fastBottleneck;
                        feedUsed[shallowestFeed] = fastBottleneck;
                    }
                }

                // Augment flow across as many parallel unsaturated cable/conduit paths as needed
                int augmentGuard = 0;
                while (remainingDemand > 0.01f && augmentGuard++ < 64)
                {
                    if (!TryFindSupplyPath(feedSet, respectCapacity: true, out Vector3Int hitFeed, out List<Vector3Int> path))
                        break;

                    float bottleneck = remainingDemand;
                    for (int p = 0; p < path.Count; p++)
                    {
                        if (!result.GeneratorCells.Contains(path[p]))
                            bottleneck = Mathf.Min(bottleneck, remainingCap[path[p]]);
                    }

                    if (bottleneck <= 0.001f) break;

                    PushFlowAlongPath(path, bottleneck, consumeCapacity: true);
                    remainingDemand -= bottleneck;
                    delivered += bottleneck;
                    feedUsed.TryGetValue(hitFeed, out float prevFeed);
                    feedUsed[hitFeed] = prevFeed + bottleneck;
                }

                // If parallel trunk is genuinely saturated, push overflow along shortest path so overload markers show cleanly
                if (remainingDemand > 0.01f)
                {
                    if (TryFindSupplyPath(feedSet, respectCapacity: false, out Vector3Int overflowFeed, out List<Vector3Int> overflowPath))
                    {
                        PushFlowAlongPath(overflowPath, remainingDemand, consumeCapacity: false);
                        feedUsed.TryGetValue(overflowFeed, out float prevFeed);
                        feedUsed[overflowFeed] = prevFeed + remainingDemand;
                    }
                }

                foreach (var kvp in feedUsed)
                {
                    var info = feedCellToConsumerCell[kvp.Key];
                    if (!info.isInside)
                    {
                        int feedDepth = result.CellDepth.TryGetValue(kvp.Key, out int fd) ? fd : 0;
                        consumerEdges.Add((kvp.Key, info.consumerCell, feedDepth + 1, kvp.Value));
                    }
                }

                consumerDelivered[n.BlockIndex] = (delivered, n.PowerDemand);
            }

            // 4. Identify overloaded cable/conduit cells
            result.GlobalSupplyRatio = result.ConnectedPowerDemand > 0.01f
                ? Mathf.Clamp01(result.TotalPowerGeneration / result.ConnectedPowerDemand)
                : 1f;

            foreach (var kvp in result.CellFlowMW)
            {
                Vector3Int cell = kvp.Key;
                if (result.GeneratorCells.Contains(cell)) continue; // Reactors themselves don't cable-overload

                float flow = kvp.Value;
                float cap = result.CellCapacityMW[cell];
                if (flow > cap + 0.01f)
                {
                    result.OverloadedCells.Add(cell);
                }
            }

            // 5. Compute per-block power efficiency (delivered fraction across parallel paths * global supply ratio)
            foreach (var kvp in consumerDelivered)
            {
                int blockIdx = kvp.Key;
                float pathEff = kvp.Value.demand > 0.01f ? Mathf.Clamp01(kvp.Value.delivered / kvp.Value.demand) : 1f;
                result.BlockPowerEfficiency[blockIdx] = Mathf.Clamp01(pathEff * result.GlobalSupplyRatio);
            }

            // 6. Build FlowEdges for Editor visualization & animated power pulses (includes all active parallel lines!)
            var emittedEdges = new HashSet<(Vector3Int, Vector3Int)>();
            foreach (var kvp in edgeFlow)
            {
                Vector3Int from = kvp.Key.from;
                Vector3Int to = kvp.Key.to;
                emittedEdges.Add((from, to));
                result.CellCableTier.TryGetValue(to, out CableTier tier);

                result.FlowEdges.Add(new PowerFlowEdge
                {
                    FromCell = from,
                    ToCell = to,
                    Depth = result.CellDepth.TryGetValue(to, out int d) ? d : 1,
                    FlowMW = kvp.Value,
                    CapacityMW = result.CellCapacityMW.TryGetValue(to, out float c) ? c : 0f,
                    EmbeddedTier = tier,
                    IsHeavyConduit = result.HeavyConduitCells.Contains(to),
                    IsConsumerFeed = false
                });
            }

            // Also include idle reachable cable branches (0 MW) so the full power grid remains visible in Power X-Ray
            foreach (var kvp in baseParentMap)
            {
                Vector3Int to = kvp.Key;
                Vector3Int from = kvp.Value;
                if (emittedEdges.Contains((from, to)) || emittedEdges.Contains((to, from))) continue;
                result.CellCableTier.TryGetValue(to, out CableTier tier);

                result.FlowEdges.Add(new PowerFlowEdge
                {
                    FromCell = from,
                    ToCell = to,
                    Depth = result.CellDepth[to],
                    FlowMW = result.CellFlowMW.TryGetValue(to, out float f) ? f : 0f,
                    CapacityMW = result.CellCapacityMW.TryGetValue(to, out float c) ? c : 0f,
                    EmbeddedTier = tier,
                    IsHeavyConduit = result.HeavyConduitCells.Contains(to),
                    IsConsumerFeed = false
                });
            }

            for (int i = 0; i < consumerEdges.Count; i++)
            {
                var ce = consumerEdges[i];
                result.CellCableTier.TryGetValue(ce.from, out CableTier tier);
                result.FlowEdges.Add(new PowerFlowEdge
                {
                    FromCell = ce.from,
                    ToCell = ce.to,
                    Depth = ce.depth,
                    FlowMW = ce.demand,
                    CapacityMW = result.CellCapacityMW.TryGetValue(ce.from, out float c) ? c : 999f,
                    EmbeddedTier = tier,
                    IsHeavyConduit = result.HeavyConduitCells.Contains(ce.from),
                    IsConsumerFeed = true
                });
            }

            return result;
        }
    }
}
