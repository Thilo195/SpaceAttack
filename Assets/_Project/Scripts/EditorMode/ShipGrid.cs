using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using VoxelStarship.Core;
using Debug = UnityEngine.Debug;

namespace VoxelStarship.EditorMode
{
    public class ShipGrid : MonoBehaviour
    {
        [Header("Catalog & Grid Settings")]
        [SerializeField] private BlockCatalogSO blockCatalog;
        [SerializeField] private float gridScale = 1.0f;

        [Header("Shipyard Size Limits (Min Inclusive, Max Exclusive)")]
        [SerializeField] private BoundsInt shipyardBounds = new BoundsInt(
            new Vector3Int(-100, -50, -100),
            new Vector3Int(200, 100, 200)
        );

        [Header("Default Fallback Material")]
        [SerializeField] private Material defaultBlockMaterial;

        private readonly Dictionary<Vector3Int, PlacedBlockInstance> _cells = new();
        private readonly Dictionary<Vector3Int, List<PlacedBlockInstance>> _cellOccupants = new();
        private readonly Dictionary<Vector3Int, CableTier> _cables = new();
        private readonly List<PlacedBlockInstance> _blocks = new();
        private readonly Dictionary<PlacedBlockInstance, int> _blockIndexMap = new();
        private readonly List<Vector3Int> _scratchCells = new(32);

        private Transform _blocksRoot;
        private Material _runtimeFallbackMat;
        private int _batchDepth;
        private bool _dirtyDuringBatch;
        private int _progressiveLoadVersion;

        public event Action<PlacedBlockInstance> OnBlockPlaced;
        public event Action<PlacedBlockInstance> OnBlockRemoved;
        public event Action<PlacedBlockInstance> OnBlockPainted;
        public event Action<Vector3Int, CableTier> OnCableChanged;
        public event Action OnGridCleared;
        public event Action OnGridChanged;

        public BlockCatalogSO Catalog => blockCatalog;
        public float GridScale => gridScale;
        public BoundsInt ShipyardBounds => shipyardBounds;
        public IReadOnlyList<PlacedBlockInstance> AllBlocks => _blocks;
        public IReadOnlyDictionary<Vector3Int, CableTier> AllCables => _cables;
        public int BlockCount => _blocks.Count;
        public int ForwardYaw { get; private set; } = 0;
        public Vector3 ForwardDirection => Quaternion.Euler(0f, ForwardYaw, 0f) * Vector3.forward;
        public bool IsBatchUpdating => _batchDepth > 0;

        /// <summary>
        /// Suppresses per-block OnGridChanged / validation storms during bulk loads, pastes, deletes, and undo/redo.
        /// Must be paired with EndBatchUpdate().
        /// </summary>
        public void BeginBatchUpdate()
        {
            _batchDepth++;
        }

        public void EndBatchUpdate(bool notifyIfDirty = true)
        {
            if (_batchDepth <= 0) return;
            _batchDepth--;
            if (_batchDepth == 0 && _dirtyDuringBatch)
            {
                _dirtyDuringBatch = false;
                if (notifyIfDirty)
                    OnGridChanged?.Invoke();
            }
        }

        private void NotifyGridChanged()
        {
            if (_batchDepth > 0)
            {
                _dirtyDuringBatch = true;
                return;
            }
            OnGridChanged?.Invoke();
        }

        public void SetForwardYaw(int yawDegrees, bool notify = true)
        {
            int snapped = ((Mathf.RoundToInt(yawDegrees / 90f) * 90) % 360 + 360) % 360;
            if (ForwardYaw == snapped) return;
            ForwardYaw = snapped;
            if (notify) OnGridChanged?.Invoke();
        }

        public void CycleForwardYaw()
        {
            SetForwardYaw((ForwardYaw + 90) % 360);
        }

        private void Awake()
        {
            var rootGo = new GameObject("PlacedBlocks");
            rootGo.transform.SetParent(transform, false);
            _blocksRoot = rootGo.transform;

            if (defaultBlockMaterial == null)
            {
                Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _runtimeFallbackMat = new Material(urpLit) { name = "DefaultBlockFallbackMat" };
            }

            if (blockCatalog != null)
            {
                blockCatalog.InitializeLookup();
            }
        }

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private void OnDestroy()
        {
            SafeDestroy(_runtimeFallbackMat);
        }

        public void SetShipyardBounds(BoundsInt newBounds) => shipyardBounds = newBounds;
        public bool IsWithinBounds(Vector3Int cell) => shipyardBounds.Contains(cell);
        public bool IsOccupied(Vector3Int cell) => _cells.ContainsKey(cell);
        public bool TryGetBlockAt(Vector3Int cell, out PlacedBlockInstance block) => _cells.TryGetValue(cell, out block);
        public bool TryGetCableAt(Vector3Int cell, out CableTier tier) => _cables.TryGetValue(cell, out tier);

        public bool HasAnyCableInBlock(PlacedBlockInstance block)
        {
            if (block == null) return false;
            for (int i = 0; i < block.OccupiedCells.Length; i++)
            {
                if (_cables.ContainsKey(block.OccupiedCells[i])) return true;
            }
            return false;
        }

        public bool CanHaveCableAt(Vector3Int cell)
        {
            return _cells.TryGetValue(cell, out PlacedBlockInstance block)
                   && block != null
                   && block.Definition != null
                   && block.Definition.SupportsEmbeddedCable;
        }

        public bool SetCableAt(Vector3Int cell, CableTier tier, bool notify = true)
        {
            if (tier != CableTier.None && !CanHaveCableAt(cell))
                return false;

            _cables.TryGetValue(cell, out CableTier prev);
            if (prev == tier) return false;

            if (tier == CableTier.None)
                _cables.Remove(cell);
            else
                _cables[cell] = tier;

            if (notify)
            {
                if (_batchDepth == 0) OnCableChanged?.Invoke(cell, tier);
                NotifyGridChanged();
            }
            return true;
        }

        public static bool IsNonMassiveSlope(BlockDefinitionSO def) =>
            def != null && def.Category == BlockCategory.Slope;

        public bool CanPlace(BlockDefinitionSO def, Vector3Int origin, Int3 rotation)
        {
            if (def == null) return false;

            bool newIsSlope = IsNonMassiveSlope(def);
            GridMath.GetOccupiedCells(origin, def.Dimensions, rotation, _scratchCells);
            for (int i = 0; i < _scratchCells.Count; i++)
            {
                Vector3Int cell = _scratchCells[i];
                if (!shipyardBounds.Contains(cell))
                    return false;

                if (_cellOccupants.TryGetValue(cell, out List<PlacedBlockInstance> occupants) && occupants.Count > 0)
                {
                    // Allow at most 1 non-massive Slope + 1 non-Slope block (e.g. a turret or superstructure)
                    // to share the same grid cell so players can mount turrets and bridges directly onto slopes!
                    for (int k = 0; k < occupants.Count; k++)
                    {
                        bool existingIsSlope = IsNonMassiveSlope(occupants[k].Definition);
                        if (existingIsSlope == newIsSlope)
                            return false;
                    }
                }
            }

            return true;
        }

        public bool TryPlaceBlock(
            BlockDefinitionSO def,
            Vector3Int origin,
            Int3 rotation,
            Color color,
            out PlacedBlockInstance placed,
            bool isMirrored = false)
        {
            placed = null;
            Int3 cleanRot = rotation.NormalizedRotation90();

            if (!CanPlace(def, origin, cleanRot))
                return false;

            Vector3Int[] occupied = GridMath.GetOccupiedCellsArray(origin, def.Dimensions, cleanRot);
            var data = new PlacedBlockData(def.BlockId, origin, cleanRot, color, isMirrored);

            GameObject visual = SpawnEditorVisual(
                def,
                origin,
                cleanRot,
                isMirrored,
                assignDetailedName: _batchDepth == 0,
                out Renderer singleRenderer,
                out Collider singleCollider);

            if (singleRenderer != null)
            {
                placed = new PlacedBlockInstance(data, def, occupied, visual, singleRenderer, singleCollider, color);
                visual.AddComponent<PlacedBlockColliderRef>().Bind(placed);
            }
            else
            {
                placed = new PlacedBlockInstance(data, def, occupied, visual);
                var rootRef = visual.AddComponent<PlacedBlockColliderRef>();
                rootRef.Bind(placed);
                foreach (Collider col in visual.GetComponentsInChildren<Collider>(true))
                {
                    if (!col.TryGetComponent(out PlacedBlockColliderRef _))
                    {
                        col.gameObject.AddComponent<PlacedBlockColliderRef>().Bind(placed);
                    }
                }
            }

            for (int i = 0; i < occupied.Length; i++)
            {
                Vector3Int cell = occupied[i];
                if (!_cellOccupants.TryGetValue(cell, out List<PlacedBlockInstance> list))
                {
                    list = new List<PlacedBlockInstance>(2);
                    _cellOccupants[cell] = list;
                }
                list.Add(placed);

                // Prefer non-slope block as primary _cells occupant if both a slope and a turret/system share the cell
                if (!_cells.TryGetValue(cell, out PlacedBlockInstance existing) || IsNonMassiveSlope(existing.Definition))
                {
                    _cells[cell] = placed;
                }
            }

            _blockIndexMap[placed] = _blocks.Count;
            _blocks.Add(placed);
            if (_batchDepth == 0) OnBlockPlaced?.Invoke(placed);
            NotifyGridChanged();
            return true;
        }

        public bool RemoveBlock(PlacedBlockInstance block)
        {
            if (block == null || !_blockIndexMap.TryGetValue(block, out int removeIdx))
                return false;

            // O(1) swap-and-pop removal so bulk deletes / undo of thousands of blocks stay linear!
            int lastIdx = _blocks.Count - 1;
            if (removeIdx != lastIdx)
            {
                PlacedBlockInstance swapped = _blocks[lastIdx];
                _blocks[removeIdx] = swapped;
                _blockIndexMap[swapped] = removeIdx;
            }
            _blocks.RemoveAt(lastIdx);
            _blockIndexMap.Remove(block);

            for (int i = 0; i < block.OccupiedCells.Length; i++)
            {
                Vector3Int cell = block.OccupiedCells[i];
                if (_cellOccupants.TryGetValue(cell, out List<PlacedBlockInstance> list))
                {
                    list.Remove(block);
                    if (list.Count == 0)
                    {
                        _cellOccupants.Remove(cell);
                        _cells.Remove(cell);
                        _cables.Remove(cell);
                    }
                    else
                    {
                        _cells[cell] = list[list.Count - 1];
                    }
                }
                else if (_cells.TryGetValue(cell, out PlacedBlockInstance occupant) && occupant == block)
                {
                    _cells.Remove(cell);
                    _cables.Remove(cell);
                }
            }

            if (block.VisualObject != null)
            {
                SafeDestroy(block.VisualObject);
            }

            if (_batchDepth == 0) OnBlockRemoved?.Invoke(block);
            NotifyGridChanged();
            return true;
        }

        public bool RemoveBlockAt(Vector3Int cell, BlockDefinitionSO preferredDef = null)
        {
            if (preferredDef != null && _cellOccupants.TryGetValue(cell, out List<PlacedBlockInstance> list))
            {
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (list[i].Definition == preferredDef)
                        return RemoveBlock(list[i]);
                }
            }
            return _cells.TryGetValue(cell, out PlacedBlockInstance block) && RemoveBlock(block);
        }

        public void PaintBlock(PlacedBlockInstance block, Color color)
        {
            if (block == null) return;
            block.SetColor(color);
            OnBlockPainted?.Invoke(block);
        }

        public void ClearGrid(bool notify = true)
        {
            _progressiveLoadVersion++;

            // Destroy the entire PlacedBlocks root in one single call (10x faster than destroying 10,000 children individually)
            if (_blocksRoot != null)
            {
                SafeDestroy(_blocksRoot.gameObject);
            }
            var rootGo = new GameObject("PlacedBlocks");
            rootGo.transform.SetParent(transform, false);
            _blocksRoot = rootGo.transform;

            _cells.Clear();
            _cellOccupants.Clear();
            _cables.Clear();
            _blocks.Clear();
            _blockIndexMap.Clear();
            ForwardYaw = 0;

            if (notify)
            {
                OnGridCleared?.Invoke();
                NotifyGridChanged();
            }
        }

        public Vector3 CalculateCenterOfMass()
        {
            if (_blocks.Count == 0) return Vector3.zero;

            Vector3 weightedSum = Vector3.zero;
            float totalMass = 0f;

            for (int i = 0; i < _blocks.Count; i++)
            {
                PlacedBlockInstance b = _blocks[i];
                Vector3 avgPos = Vector3.zero;
                for (int c = 0; c < b.OccupiedCells.Length; c++)
                {
                    avgPos += GridMath.GridToWorld(b.OccupiedCells[c], gridScale);
                }
                avgPos /= b.OccupiedCells.Length;

                float mass = Mathf.Max(0.01f, b.Definition.Mass);
                weightedSum += avgPos * mass;
                totalMass += mass;
            }

            return totalMass > 0f ? weightedSum / totalMass : Vector3.zero;
        }

        public ShipBlueprint ExportBlueprint(string shipName = "Custom_Vessel", string authorName = "Player1", string shipClass = "Corvette")
        {
            var bp = new ShipBlueprint
            {
                ShipName = shipName,
                AuthorName = authorName,
                ShipClass = shipClass,
                GridScale = gridScale,
                ForwardYaw = ForwardYaw,
                Blocks = new List<PlacedBlockData>(_blocks.Count)
            };

            for (int i = 0; i < _blocks.Count; i++)
            {
                bp.Blocks.Add(_blocks[i].Data.Clone());
            }

            foreach (var kvp in _cables)
            {
                if (kvp.Value != CableTier.None)
                {
                    bp.PowerCables.Add(new PowerCableCellData(kvp.Key, kvp.Value));
                }
            }

            return bp;
        }

        public void LoadBlueprint(ShipBlueprint blueprint)
        {
            _progressiveLoadVersion++;

            if (blueprint == null || blockCatalog == null)
            {
                ClearGrid(notify: true);
                return;
            }

            blockCatalog.InitializeLookup();

            bool prevAutoSync = Physics.autoSyncTransforms;
            Physics.autoSyncTransforms = false;
            BeginBatchUpdate();
            try
            {
                ClearGrid(notify: false);
                SetForwardYaw(blueprint.ForwardYaw, notify: false);

                if (blueprint.Blocks != null)
                {
                    int count = blueprint.Blocks.Count;
                    if (_blocks.Capacity < count) _blocks.Capacity = count;

                    for (int i = 0; i < count; i++)
                    {
                        PlacedBlockData blockData = blueprint.Blocks[i];
                        if (blockData == null) continue;
                        if (blockCatalog.TryGetBlock(blockData.BlockId, out BlockDefinitionSO def))
                        {
                            TryPlaceBlock(def, blockData.Position, blockData.Rotation, blockData.GetColor(), out _, blockData.IsMirrored);
                        }
                        else
                        {
                            Debug.LogWarning($"[ShipGrid] Unknown BlockId '{blockData.BlockId}' while loading blueprint '{blueprint.ShipName}'.");
                        }
                    }
                }

                if (blueprint.PowerCables != null && blueprint.PowerCables.Count > 0)
                {
                    for (int i = 0; i < blueprint.PowerCables.Count; i++)
                    {
                        PowerCableCellData cable = blueprint.PowerCables[i];
                        if (cable != null && cable.Tier != CableTier.None)
                        {
                            SetCableAt(cable.Position, cable.Tier, notify: false);
                        }
                    }
                }

                _dirtyDuringBatch = true;
            }
            finally
            {
                Physics.autoSyncTransforms = prevAutoSync;
                Physics.SyncTransforms();
                EndBatchUpdate(notifyIfDirty: true);
            }
        }

        /// <summary>
        /// Frame-budgeted progressive blueprint loader for huge ships (e.g. 10,000+ blocks).
        /// Spawns blocks in smooth ~8ms slices per frame without freezing Unity, then runs
        /// validation and Physics.SyncTransforms() exactly once at completion.
        /// </summary>
        public IEnumerator LoadBlueprintProgressive(
            ShipBlueprint blueprint,
            Action<float, int, int> onProgress = null,
            Action onCompleted = null,
            float frameBudgetMs = 8f)
        {
            int loadToken = ++_progressiveLoadVersion;

            if (blueprint == null || blockCatalog == null)
            {
                ClearGrid(notify: true);
                onCompleted?.Invoke();
                yield break;
            }

            blockCatalog.InitializeLookup();
            int totalBlocks = blueprint.Blocks != null ? blueprint.Blocks.Count : 0;

            BeginBatchUpdate();
            ClearGrid(notify: false);
            // Restore loadToken after ClearGrid incremented it
            _progressiveLoadVersion = loadToken;
            SetForwardYaw(blueprint.ForwardYaw, notify: false);

            if (_blocks.Capacity < totalBlocks) _blocks.Capacity = totalBlocks;

            var sw = new Stopwatch();
            int index = 0;
            bool completedCleanly = false;

            try
            {
                while (index < totalBlocks)
                {
                    if (_progressiveLoadVersion != loadToken)
                        yield break;

                    bool prevAutoSync = Physics.autoSyncTransforms;
                    Physics.autoSyncTransforms = false;
                    sw.Restart();

                    try
                    {
                        int processedThisFrame = 0;
                        while (index < totalBlocks)
                        {
                            PlacedBlockData blockData = blueprint.Blocks[index++];
                            if (blockData != null && blockCatalog.TryGetBlock(blockData.BlockId, out BlockDefinitionSO def))
                            {
                                TryPlaceBlock(def, blockData.Position, blockData.Rotation, blockData.GetColor(), out _, blockData.IsMirrored);
                            }

                            processedThisFrame++;
                            // Check stopwatch every 32 blocks so timer overhead stays negligible
                            if ((processedThisFrame & 31) == 0 && sw.Elapsed.TotalMilliseconds >= frameBudgetMs)
                                break;
                        }
                    }
                    finally
                    {
                        Physics.autoSyncTransforms = prevAutoSync;
                    }

                    float progress = totalBlocks > 0 ? (float)index / totalBlocks : 1f;
                    onProgress?.Invoke(progress, index, totalBlocks);
                    yield return null;
                }

                if (_progressiveLoadVersion != loadToken)
                    yield break;

                if (blueprint.PowerCables != null && blueprint.PowerCables.Count > 0)
                {
                    for (int i = 0; i < blueprint.PowerCables.Count; i++)
                    {
                        PowerCableCellData cable = blueprint.PowerCables[i];
                        if (cable != null && cable.Tier != CableTier.None)
                        {
                            SetCableAt(cable.Position, cable.Tier, notify: false);
                        }
                    }
                }

                Physics.SyncTransforms();
                _dirtyDuringBatch = true;
                completedCleanly = true;
            }
            finally
            {
                EndBatchUpdate(notifyIfDirty: completedCleanly);
                if (completedCleanly)
                {
                    onProgress?.Invoke(1f, totalBlocks, totalBlocks);
                }
                onCompleted?.Invoke();
            }
        }

        public void CancelProgressiveLoad()
        {
            _progressiveLoadVersion++;
        }

        private GameObject SpawnEditorVisual(
            BlockDefinitionSO def,
            Vector3Int origin,
            Int3 rotation,
            bool isMirrored,
            bool assignDetailedName,
            out Renderer singleRenderer,
            out Collider singleCollider)
        {
            singleRenderer = null;
            singleCollider = null;
            GameObject visual;
            if (def.EditorPrefab != null)
            {
                visual = Instantiate(def.EditorPrefab, _blocksRoot);
            }
            else
            {
                Material mat = defaultBlockMaterial != null ? defaultBlockMaterial : _runtimeFallbackMat;
                visual = ProceduralBlockMesh.CreateFallbackVisual(def, mat, addCollider: true, mirrored: isMirrored, out singleRenderer, out singleCollider);
                visual.transform.SetParent(_blocksRoot, false);
            }

            if (assignDetailedName)
                visual.name = $"{def.BlockId}_{origin.x}_{origin.y}_{origin.z}";
            visual.transform.localPosition = GridMath.GridToWorld(origin, gridScale);
            visual.transform.localRotation = rotation.ToQuaternion();
            visual.transform.localScale = Vector3.one * gridScale;
            return visual;
        }
    }
}