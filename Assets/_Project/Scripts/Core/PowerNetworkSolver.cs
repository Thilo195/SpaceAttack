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
                            : 600f;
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

            // 2. Multi-source BFS outward from all Generator cells across Conductive cells
            // Prioritize higher-capacity conduits slightly by using a simple BFS tree (shortest hops from nearest reactor)
            var parentMap = new Dictionary<Vector3Int, Vector3Int>();
            var hasParent = new HashSet<Vector3Int>();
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
                    parentMap[neighbor] = current;
                    hasParent.Add(neighbor);
                    queue.Enqueue(neighbor);
                }
            }

            // 3. Connect Consumers to nearest powered conductive cell and accumulate MW flow upstream
            var consumerFeedMap = new Dictionary<int, (Vector3Int feedCell, Vector3Int consumerCell, bool isDirect)>();
            var consumerEdges = new List<(Vector3Int from, Vector3Int to, int depth, float demand)>();

            for (int i = 0; i < nodes.Count; i++)
            {
                PowerBlockNode n = nodes[i];
                if (n.PowerDemand <= 0.01f || n.OccupiedCells == null) continue;

                // Find lowest-depth conductive cell that either overlaps this consumer or is cardinally adjacent
                int bestDepth = int.MaxValue;
                float bestCap = -1f;
                Vector3Int bestFeedCell = default;
                Vector3Int bestConsumerCell = default;
                bool found = false;
                bool isInside = false;

                for (int c = 0; c < n.OccupiedCells.Length; c++)
                {
                    Vector3Int cell = n.OccupiedCells[c];

                    // Direct cable/generator inside the consumer's own cell
                    if (result.CellDepth.TryGetValue(cell, out int selfDepth))
                    {
                        float cap = conductiveCapacity[cell];
                        if (selfDepth < bestDepth || (selfDepth == bestDepth && cap > bestCap))
                        {
                            bestDepth = selfDepth;
                            bestCap = cap;
                            bestFeedCell = cell;
                            bestConsumerCell = cell;
                            found = true;
                            isInside = true;
                        }
                    }

                    // Adjacent conductive cell
                    for (int d = 0; d < CardinalDirs.Length; d++)
                    {
                        Vector3Int adj = cell + CardinalDirs[d];
                        if (!result.CellDepth.TryGetValue(adj, out int adjDepth)) continue;

                        float cap = conductiveCapacity[adj];
                        if (adjDepth < bestDepth || (adjDepth == bestDepth && cap > bestCap))
                        {
                            bestDepth = adjDepth;
                            bestCap = cap;
                            bestFeedCell = adj;
                            bestConsumerCell = cell;
                            found = true;
                            isInside = false;
                        }
                    }
                }

                if (!found)
                {
                    result.UnpoweredBlockIndices.Add(n.BlockIndex);
                    result.BlockPowerEfficiency[n.BlockIndex] = 0f;
                    continue;
                }

                result.PoweredBlockIndices.Add(n.BlockIndex);
                result.ConnectedPowerDemand += n.PowerDemand;
                consumerFeedMap[n.BlockIndex] = (bestFeedCell, bestConsumerCell, isInside);

                if (!isInside)
                {
                    consumerEdges.Add((bestFeedCell, bestConsumerCell, bestDepth + 1, n.PowerDemand));
                }

                // Accumulate demand back along the BFS supply tree to the generator root
                Vector3Int cursor = bestFeedCell;
                int safety = 0;
                while (safety++ < 4096)
                {
                    if (result.CellFlowMW.ContainsKey(cursor))
                    {
                        result.CellFlowMW[cursor] += n.PowerDemand;
                    }

                    if (!hasParent.Contains(cursor)) break;
                    cursor = parentMap[cursor];
                }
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

            // 5. Compute per-block power efficiency (global supply ratio * tightest cable bottleneck on its path)
            foreach (var kvp in consumerFeedMap)
            {
                int blockIdx = kvp.Key;
                Vector3Int cursor = kvp.Value.feedCell;
                float pathEff = 1f;
                int safety = 0;

                while (safety++ < 4096)
                {
                    if (!result.GeneratorCells.Contains(cursor)
                        && result.CellFlowMW.TryGetValue(cursor, out float flow)
                        && result.CellCapacityMW.TryGetValue(cursor, out float cap)
                        && flow > cap + 0.01f)
                    {
                        pathEff = Mathf.Min(pathEff, cap / flow);
                    }

                    if (!hasParent.Contains(cursor)) break;
                    cursor = parentMap[cursor];
                }

                result.BlockPowerEfficiency[blockIdx] = Mathf.Clamp01(pathEff * result.GlobalSupplyRatio);
            }

            // 6. Build FlowEdges for Editor visualization & animated power pulses
            foreach (var kvp in parentMap)
            {
                Vector3Int to = kvp.Key;
                Vector3Int from = kvp.Value;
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
