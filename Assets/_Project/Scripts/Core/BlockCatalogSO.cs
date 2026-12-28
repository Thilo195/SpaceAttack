using System.Collections.Generic;
using UnityEngine;

namespace VoxelStarship.Core
{
    [CreateAssetMenu(fileName = "BlockCatalog", menuName = "Voxel Starship/Block Catalog")]
    public class BlockCatalogSO : ScriptableObject
    {
        [SerializeField] private List<BlockDefinitionSO> blocks = new List<BlockDefinitionSO>();

        private Dictionary<string, BlockDefinitionSO> _lookup;

        public IReadOnlyList<BlockDefinitionSO> AllBlocks => blocks;

        public void InitializeLookup(bool forceRebuild = false)
        {
            if (_lookup != null && !forceRebuild) return;

            _lookup = new Dictionary<string, BlockDefinitionSO>(blocks.Count);
            foreach (BlockDefinitionSO def in blocks)
            {
                if (def == null || string.IsNullOrWhiteSpace(def.BlockId)) continue;

                if (_lookup.ContainsKey(def.BlockId))
                {
                    Debug.LogWarning($"[BlockCatalogSO] Duplicate BlockId detected: '{def.BlockId}' on asset '{def.name}'.");
                    continue;
                }

                _lookup[def.BlockId] = def;
            }
        }

        public bool TryGetBlock(string blockId, out BlockDefinitionSO definition)
        {
            InitializeLookup();
            if (string.IsNullOrWhiteSpace(blockId))
            {
                definition = null;
                return false;
            }
            return _lookup.TryGetValue(blockId, out definition);
        }

        public BlockDefinitionSO GetBlockOrNull(string blockId)
        {
            return TryGetBlock(blockId, out BlockDefinitionSO def) ? def : null;
        }

        public List<BlockDefinitionSO> GetBlocksByCategory(BlockCategory category)
        {
            var result = new List<BlockDefinitionSO>();
            foreach (BlockDefinitionSO def in blocks)
            {
                if (def != null && def.Category == category)
                {
                    result.Add(def);
                }
            }
            return result;
        }

        private void OnEnable()
        {
            _lookup = null;
        }
    }
}