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
        private readonly Material[][] _originalMaterials;
        private readonly MaterialPropertyBlock _propBlock = new MaterialPropertyBlock();
        private Color? _highlightOverride;
        private bool _xrayOverrideActive;
        private Color _xrayTint;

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
            _originalMaterials = new Material[_renderers.Length][];
            for (int i = 0; i < _renderers.Length; i++)
            {
                _originalMaterials[i] = _renderers[i] != null ? _renderers[i].sharedMaterials : null;
            }

            RefreshDisplayedColor();
        }

        public void SetColor(Color color)
        {
            Data.SetColor(color);
            RefreshDisplayedColor();
        }

        public void SetHighlightOverride(Color? overrideColor)
        {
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

        public void SetXRayMaterialOverride(Material xrayMat, Color tint)
        {
            if (xrayMat == null)
            {
                ClearXRayOverride();
                return;
            }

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

            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null || _originalMaterials[i] == null) continue;
                r.sharedMaterials = _originalMaterials[i];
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

            ApplyColor(_highlightOverride ?? Data.GetColor());
        }

        public void ApplyColor(Color color)
        {
            foreach (Renderer r in _renderers)
            {
                if (r == null) continue;
                // Preserve vibrant blue-white Star Destroyer ion nozzle glow regardless of hull paint color
                if (!_xrayOverrideActive && r.name.StartsWith("ThrusterGlow_")) continue;
                r.GetPropertyBlock(_propBlock);
                _propBlock.SetColor(BaseColorId, color);
                _propBlock.SetColor(ColorId, color);
                r.SetPropertyBlock(_propBlock);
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