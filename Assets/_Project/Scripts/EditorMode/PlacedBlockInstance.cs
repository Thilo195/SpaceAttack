using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    public class PlacedBlockInstance
    {
        public PlacedBlockData Data { get; }
        public BlockDefinitionSO Definition { get; }
        public Vector3Int[] OccupiedCells { get; }
        public GameObject VisualObject { get; }

        private readonly Renderer[] _renderers;
        private readonly Collider[] _colliders;
        private Material[][] _originalMaterials;
        private Color _cachedBaseColor;
        private Color? _highlightOverride;
        private bool _xrayOverrideActive;
        private Color _xrayTint;

        private static MaterialPropertyBlock _sharedPropBlock;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        public PlacedBlockInstance(
            PlacedBlockData data,
            BlockDefinitionSO definition,
            Vector3Int[] occupiedCells,
            GameObject visualObject)
        {
            Data = data;
            Definition = definition;
            OccupiedCells = occupiedCells;
            VisualObject = visualObject;
            _renderers = visualObject.GetComponentsInChildren<Renderer>(true);
            _colliders = visualObject.GetComponentsInChildren<Collider>(true);
            _cachedBaseColor = data.GetColor();
            ApplyColor(_cachedBaseColor);
        }

        /// <summary>
        /// Zero-scan fast constructor for single-renderer/single-collider blocks (Hull, Slope, Conduit, etc.),
        /// eliminating GetComponentsInChildren allocations and MaterialPropertyBlock allocations when loading 10,000+ blocks.
        /// </summary>
        public PlacedBlockInstance(
            PlacedBlockData data,
            BlockDefinitionSO definition,
            Vector3Int[] occupiedCells,
            GameObject visualObject,
            Renderer singleRenderer,
            Collider singleCollider,
            Color preParsedColor)
        {
            Data = data;
            Definition = definition;
            OccupiedCells = occupiedCells;
            VisualObject = visualObject;
            _renderers = singleRenderer != null ? new[] { singleRenderer } : System.Array.Empty<Renderer>();
            _colliders = singleCollider != null ? new[] { singleCollider } : System.Array.Empty<Collider>();
            _cachedBaseColor = preParsedColor;
            ApplyColor(_cachedBaseColor);
        }

        public void SetColor(Color color)
        {
            Data.SetColor(color);
            _cachedBaseColor = color;
            RefreshDisplayedColor();
        }

        public void SetHighlightOverride(Color? overrideColor)
        {
            if (_highlightOverride == overrideColor) return;
            _highlightOverride = overrideColor;
            RefreshDisplayedColor();
        }

        public void SetCollidersEnabled(bool enabled)
        {
            if (_colliders == null) return;
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null) _colliders[i].enabled = enabled;
            }
        }

        private void EnsureOriginalMaterialsCached()
        {
            if (_originalMaterials != null) return;
            _originalMaterials = new Material[_renderers.Length][];
            for (int i = 0; i < _renderers.Length; i++)
            {
                _originalMaterials[i] = _renderers[i] != null ? _renderers[i].sharedMaterials : null;
            }
        }

        public void SetXRayMaterialOverride(Material xrayMat, Color tint)
        {
            if (xrayMat == null)
            {
                ClearXRayOverride();
                return;
            }

            EnsureOriginalMaterialsCached();
            _xrayOverrideActive = true;
            _xrayTint = tint;

            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null) continue;

                int matCount = _originalMaterials[i] != null ? _originalMaterials[i].Length : 1;
                Material[] mats = new Material[matCount];
                for (int m = 0; m < matCount; m++) mats[m] = xrayMat;
                r.sharedMaterials = mats;
            }

            ApplyColor(_xrayTint);
        }

        public void ClearXRayOverride()
        {
            if (!_xrayOverrideActive) return;
            _xrayOverrideActive = false;

            if (_originalMaterials != null)
            {
                for (int i = 0; i < _renderers.Length; i++)
                {
                    Renderer r = _renderers[i];
                    if (r == null || _originalMaterials[i] == null) continue;
                    r.sharedMaterials = _originalMaterials[i];
                }
            }

            RefreshDisplayedColor();
        }

        public void RefreshDisplayedColor()
        {
            if (_xrayOverrideActive)
            {
                ApplyColor(_xrayTint);
                return;
            }

            ApplyColor(_highlightOverride ?? _cachedBaseColor);
        }

        public void ApplyColor(Color color)
        {
            if (_renderers == null || _renderers.Length == 0) return;

            _sharedPropBlock ??= new MaterialPropertyBlock();
            _sharedPropBlock.Clear();
            _sharedPropBlock.SetColor(BaseColorId, color);
            _sharedPropBlock.SetColor(ColorId, color);

            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null) continue;
                // Preserve vibrant blue-white Star Destroyer ion nozzle glow regardless of hull paint color
                if (!_xrayOverrideActive && _renderers.Length > 1 && r.name.StartsWith("ThrusterGlow_")) continue;
                r.SetPropertyBlock(_sharedPropBlock);
            }
        }

        public Vector3Int FindClosestOccupiedCell(Vector3 worldPoint, float gridScale)
        {
            Vector3Int closest = OccupiedCells[0];
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < OccupiedCells.Length; i++)
            {
                Vector3 cellCenter = GridMath.GridToWorld(OccupiedCells[i], gridScale);
                float distSqr = (cellCenter - worldPoint).sqrMagnitude;
                if (distSqr < bestDistSqr)
                {
                    bestDistSqr = distSqr;
                    closest = OccupiedCells[i];
                }
            }

            return closest;
        }
    }

    public class PlacedBlockColliderRef : MonoBehaviour
    {
        public PlacedBlockInstance Instance { get; private set; }

        public void Bind(PlacedBlockInstance instance)
        {
            Instance = instance;
        }
    }
}