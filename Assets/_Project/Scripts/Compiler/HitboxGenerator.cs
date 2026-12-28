using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Compiler
{
    public struct VolatileBlockNode
    {
        public BlockDefinitionSO Definition;
        public PlacedBlockData Data;
        public VolatileClusterType ClusterType;
        public Vector3Int[] OccupiedCells;
    }

    public static class HitboxGenerator
    {
        private static readonly Vector3Int[] CardinalDirs =
        {
            Vector3Int.right, Vector3Int.left,
            Vector3Int.up, Vector3Int.down,
            Vector3Int.forward, Vector3Int.back
        };

        public static List<CriticalComponentHitbox> GenerateCriticalHitboxes(
            Transform parent,
            ShipStats ownerStats,
            List<VolatileBlockNode> volatileNodes,
            float gridScale,
            Vector3 centerOfMassOffset,
            int criticalPhysicsLayer,
            Quaternion? forwardAlignment = null)
        {
            var results = new List<CriticalComponentHitbox>();
            if (volatileNodes == null || volatileNodes.Count == 0) return results;

            // Map every volatile cell -> index in volatileNodes
            var cellToNodeIndex = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < volatileNodes.Count; i++)
            {
                Vector3Int[] cells = volatileNodes[i].OccupiedCells;
                for (int c = 0; c < cells.Length; c++)
                {
                    cellToNodeIndex[cells[c]] = i;
                }
            }

            var visited = new bool[volatileNodes.Count];
            var queue = new Queue<int>();
            int clusterCounter = 0;

            for (int i = 0; i < volatileNodes.Count; i++)
            {
                if (visited[i]) continue;

                VolatileClusterType clusterType = volatileNodes[i].ClusterType;
                var clusterNodes = new List<VolatileBlockNode>();

                visited[i] = true;
                queue.Enqueue(i);

                // BFS across contiguous volatile blocks of the same type
                // (so an adjacent Reactor cluster and Ammo Depot cluster form distinct chain-detonatable hitboxes)
                while (queue.Count > 0)
                {
                    int idx = queue.Dequeue();
                    VolatileBlockNode current = volatileNodes[idx];
                    clusterNodes.Add(current);

                    for (int c = 0; c < current.OccupiedCells.Length; c++)
                    {
                        Vector3Int cell = current.OccupiedCells[c];
                        for (int d = 0; d < CardinalDirs.Length; d++)
                        {
                            if (cellToNodeIndex.TryGetValue(cell + CardinalDirs[d], out int neighborIdx) &&
                                !visited[neighborIdx] &&
                                volatileNodes[neighborIdx].ClusterType == clusterType)
                            {
                                visited[neighborIdx] = true;
                                queue.Enqueue(neighborIdx);
                            }
                        }
                    }
                }

                // Compute tight bounding box across all cells in this cluster
                Vector3Int minCell = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
                Vector3Int maxCell = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
                float totalHp = 0f;

                int totalCells = 0;
                for (int n = 0; n < clusterNodes.Count; n++)
                {
                    totalHp += clusterNodes[n].Definition.MaxHealth;
                    foreach (Vector3Int cell in clusterNodes[n].OccupiedCells)
                    {
                        totalCells++;
                        minCell = Vector3Int.Min(minCell, cell);
                        maxCell = Vector3Int.Max(maxCell, cell);
                    }
                }

                Vector3 minWorld = new Vector3(minCell.x - 0.5f, minCell.y - 0.5f, minCell.z - 0.5f) * gridScale;
                Vector3 maxWorld = new Vector3(maxCell.x + 0.5f, maxCell.y + 0.5f, maxCell.z + 0.5f) * gridScale;

                Quaternion align = forwardAlignment ?? Quaternion.identity;
                Vector3 localCenter = align * (((minWorld + maxWorld) * 0.5f) - centerOfMassOffset);
                Vector3 localSize = (maxWorld - minWorld) * 0.92f; // Slight inset so grazing surface hits don't clip internals

                var hitboxGo = new GameObject($"CriticalHitbox_{clusterType}_{clusterCounter++}");
                hitboxGo.transform.SetParent(parent, false);
                hitboxGo.transform.localPosition = localCenter;
                hitboxGo.transform.localRotation = align;
                hitboxGo.layer = criticalPhysicsLayer;

                var hitbox = hitboxGo.AddComponent<CriticalComponentHitbox>();

                // Scale explosion severity by total voxel volume and type for dramatic collateral damage
                bool isReactor = clusterType == VolatileClusterType.Reactor;
                int safeCells = Mathf.Max(1, totalCells);
                float volFactor = Mathf.Pow(safeCells, 0.42f);
                float hullDmg = isReactor ? (720f * volFactor) : (clusterNodes.Count * 280f);
                float chainDmg = isReactor ? (520f * volFactor) : (clusterNodes.Count * 230f);
                float reactorRadius = (5.5f + Mathf.Pow(safeCells, 1f / 3f) * 2.2f + Mathf.Sqrt(safeCells) * 0.55f) * gridScale;
                float radius = isReactor
                    ? Mathf.Max(localSize.magnitude * 1.35f, reactorRadius)
                    : Mathf.Max(localSize.magnitude * 1.15f, (4.8f + clusterNodes.Count * 1.1f) * gridScale);

                hitbox.Initialize(
                    ownerStats,
                    clusterType,
                    safeCells,
                    totalHp,
                    hullDmg,
                    chainDmg,
                    radius,
                    localSize
                );

                results.Add(hitbox);
            }

            return results;
        }
    }
}