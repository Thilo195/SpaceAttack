using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    /// <summary>
    /// Renders a textured, subtly highlighted preview of the selected block + crisp wireframe outline
    /// instead of a flat solid green box, plus a hover wireframe outline in Inspect (Esc) mode.
    /// </summary>
    public class GhostPreviewController : MonoBehaviour
    {
        [Header("Hologram Appearance")]
        [SerializeField] private Material customGhostMaterial;
        [SerializeField] private Color validTint = new Color(0.84f, 0.95f, 1.0f, 0.68f);
        [SerializeField] private Color invalidTint = new Color(1.0f, 0.30f, 0.28f, 0.65f);
        [SerializeField] private Color validOutlineColor = new Color(0.45f, 0.92f, 1.0f, 0.92f);
        [SerializeField] private Color invalidOutlineColor = new Color(1.0f, 0.22f, 0.20f, 0.95f);
        [SerializeField] private Color lockedValidTint = new Color(1.0f, 0.92f, 0.55f, 0.76f);
        [SerializeField] private Color lockedValidOutlineColor = new Color(1.0f, 0.80f, 0.18f, 0.98f);
        [SerializeField] private Color inspectOutlineColor = new Color(0.95f, 0.88f, 0.35f, 0.95f);

        private Material _primaryMat;
        private Material _mirroredMat;
        private Material _outlineLineMat;

        private GameObject _primaryGhost;
        private BlockDefinitionSO _primaryDef;
        private bool _primaryMirrored;
        private LineRenderer[] _primaryOutline;

        private const int MaxMirroredGhosts = 7;
        private readonly GameObject[] _mirroredGhosts = new GameObject[MaxMirroredGhosts];
        private readonly BlockDefinitionSO[] _mirroredDefs = new BlockDefinitionSO[MaxMirroredGhosts];
        private readonly bool[] _mirroredFlags = new bool[MaxMirroredGhosts];
        private readonly LineRenderer[][] _mirroredOutlines = new LineRenderer[MaxMirroredGhosts][];

        private LineRenderer[] _inspectOutline;
        private LineRenderer[] _selectionBoxOutline;

        public struct PasteGhostItem
        {
            public BlockDefinitionSO Definition;
            public Vector3Int Origin;
            public Int3 Rotation;
            public bool IsMirrored;
        }

        private const int MaxPastePreviewBlocks = 512;
        private Transform _pastePreviewRoot;
        private readonly List<GameObject> _pasteGhosts = new();
        private readonly List<(BlockDefinitionSO def, bool mirrored)> _pasteGhostKeys = new();
        private readonly Dictionary<Texture, Material> _pasteMatByTex = new();
        private Material _pasteFallbackMat;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

        private void Awake()
        {
            _primaryMat = customGhostMaterial != null
                ? new Material(customGhostMaterial)
                : CreateRuntimeHighlightedMaterial();

            _mirroredMat = new Material(_primaryMat);
            _outlineLineMat = new Material(Shader.Find("Sprites/Default"));

            _primaryOutline = CreateBoxOutlinePool("PrimaryOutline", 0.04f);
            for (int i = 0; i < MaxMirroredGhosts; i++)
            {
                _mirroredOutlines[i] = CreateBoxOutlinePool($"MirroredOutline_{i}", 0.04f);
                SetOutlineVisible(_mirroredOutlines[i], false);
            }
            _inspectOutline = CreateBoxOutlinePool("InspectOutline", 0.055f);
            _selectionBoxOutline = CreateBoxOutlinePool("SelectionBoxOutline", 0.07f);
            SetOutlineVisible(_primaryOutline, false);
            SetOutlineVisible(_inspectOutline, false);
            SetOutlineVisible(_selectionBoxOutline, false);

            var pasteRootGo = new GameObject("PastePreviewGhosts");
            pasteRootGo.transform.SetParent(transform, false);
            _pastePreviewRoot = pasteRootGo.transform;
            _pastePreviewRoot.gameObject.SetActive(false);
            _pasteFallbackMat = new Material(_primaryMat);
        }

        private void OnDestroy()
        {
            if (_primaryMat != null) Destroy(_primaryMat);
            if (_mirroredMat != null) Destroy(_mirroredMat);
            if (_outlineLineMat != null) Destroy(_outlineLineMat);
            if (_pasteFallbackMat != null) Destroy(_pasteFallbackMat);
            foreach (var kvp in _pasteMatByTex)
            {
                if (kvp.Value != null) Destroy(kvp.Value);
            }
            _pasteMatByTex.Clear();
        }

        public void SetBlockDefinition(BlockDefinitionSO def, bool mirrored = false)
        {
            if (_primaryDef == def && _primaryMirrored == mirrored && _primaryGhost != null) return;
            _primaryDef = def;
            _primaryMirrored = mirrored;
            RebuildGhost(ref _primaryGhost, def, _primaryMat, "GhostPrimary", mirrored);
        }

        public void UpdateTransform(Vector3Int gridOrigin, Int3 rotation, float gridScale, bool isValid, bool isLocked = false)
        {
            if (_primaryGhost == null || _primaryDef == null) return;

            _primaryGhost.SetActive(true);
            Vector3 worldPos = GridMath.GridToWorld(gridOrigin, gridScale);
            Quaternion worldRot = rotation.ToQuaternion();
            _primaryGhost.transform.position = worldPos;
            _primaryGhost.transform.rotation = worldRot;
            _primaryGhost.transform.localScale = Vector3.one * (gridScale * 1.004f);

            Color c = isValid ? (isLocked ? lockedValidTint : validTint) : invalidTint;
            _primaryMat.SetColor(BaseColorId, c);
            _primaryMat.SetColor(ColorId, c);

            Color outCol = isValid ? (isLocked ? lockedValidOutlineColor : validOutlineColor) : invalidOutlineColor;
            UpdateBoxOutline(_primaryOutline, worldPos, worldRot, _primaryDef.Dimensions, gridScale, outCol);
        }

        public void UpdateMirroredTransform(BlockDefinitionSO def, Vector3Int gridOrigin, Int3 rotation, float gridScale, bool isValid, bool isLocked = false)
        {
            if (def == null) { HideMirrored(); return; }
            UpdateMirroredSlot(0, def, gridOrigin, rotation, gridScale, isValid, mirrored: false, isLocked: isLocked);
            for (int i = 1; i < MaxMirroredGhosts; i++) HideMirroredSlot(i);
        }

        public void UpdateMirroredTransforms(System.Collections.Generic.IReadOnlyList<MirroredPlacement> mirrors, float gridScale, bool isValid, bool isLocked = false)
        {
            if (mirrors == null || mirrors.Count == 0)
            {
                HideMirrored();
                return;
            }

            int count = Mathf.Min(mirrors.Count, MaxMirroredGhosts);
            for (int i = 0; i < count; i++)
            {
                MirroredPlacement m = mirrors[i];
                if (m.HasMirror && m.Definition != null)
                    UpdateMirroredSlot(i, m.Definition, m.Origin, m.Rotation, gridScale, isValid, m.IsMirrored, isLocked);
                else
                    HideMirroredSlot(i);
            }
            for (int i = count; i < MaxMirroredGhosts; i++)
                HideMirroredSlot(i);
        }

        private void UpdateMirroredSlot(int slot, BlockDefinitionSO def, Vector3Int gridOrigin, Int3 rotation, float gridScale, bool isValid, bool mirrored = false, bool isLocked = false)
        {
            if (_mirroredDefs[slot] != def || _mirroredFlags[slot] != mirrored || _mirroredGhosts[slot] == null)
            {
                _mirroredDefs[slot] = def;
                _mirroredFlags[slot] = mirrored;
                RebuildGhost(ref _mirroredGhosts[slot], def, _mirroredMat, $"GhostMirrored_{slot}", mirrored);
            }

            if (_mirroredGhosts[slot] == null) return;

            _mirroredGhosts[slot].SetActive(true);
            Vector3 worldPos = GridMath.GridToWorld(gridOrigin, gridScale);
            Quaternion worldRot = rotation.ToQuaternion();
            _mirroredGhosts[slot].transform.position = worldPos;
            _mirroredGhosts[slot].transform.rotation = worldRot;
            _mirroredGhosts[slot].transform.localScale = Vector3.one * (gridScale * 1.004f);

            Color c = isValid ? (isLocked ? lockedValidTint : validTint) : invalidTint;
            _mirroredMat.SetColor(BaseColorId, c);
            _mirroredMat.SetColor(ColorId, c);

            Color outCol = isValid ? (isLocked ? lockedValidOutlineColor : validOutlineColor) : invalidOutlineColor;
            UpdateBoxOutline(_mirroredOutlines[slot], worldPos, worldRot, def.Dimensions, gridScale, outCol);
        }

        private void HideMirroredSlot(int slot)
        {
            if (_mirroredGhosts[slot] != null) _mirroredGhosts[slot].SetActive(false);
            SetOutlineVisible(_mirroredOutlines[slot], false);
        }

        public void ShowInspectOutline(Vector3Int gridOrigin, Vector3Int dimensions, Int3 rotation, float gridScale)
        {
            Vector3 worldPos = GridMath.GridToWorld(gridOrigin, gridScale);
            Quaternion worldRot = rotation.ToQuaternion();
            UpdateBoxOutline(_inspectOutline, worldPos, worldRot, dimensions, gridScale, inspectOutlineColor);
        }

        public void HideInspectOutline()
        {
            SetOutlineVisible(_inspectOutline, false);
        }

        public void ShowSelectionBox(Vector3Int minCell, Vector3Int sizeCells, float gridScale, bool isValid = true, bool isLocked = false)
        {
            Vector3 worldOrigin = GridMath.GridToWorld(minCell, gridScale);
            Color col = isValid
                ? (isLocked ? lockedValidOutlineColor : new Color(0.25f, 0.95f, 1.0f, 0.95f))
                : new Color(1.0f, 0.25f, 0.22f, 0.95f);
            UpdateBoxOutline(_selectionBoxOutline, worldOrigin, Quaternion.identity, sizeCells, gridScale, col);
        }

        public void HideSelectionBox()
        {
            SetOutlineVisible(_selectionBoxOutline, false);
        }

        public void UpdatePastePreview(IReadOnlyList<PasteGhostItem> items, float gridScale, bool isValid, bool isLocked = false)
        {
            if (_pastePreviewRoot == null) return;
            if (items == null || items.Count == 0)
            {
                HidePastePreview();
                return;
            }

            _pastePreviewRoot.gameObject.SetActive(true);
            int count = Mathf.Min(items.Count, MaxPastePreviewBlocks);

            Color tint = isValid ? (isLocked ? lockedValidTint : validTint) : invalidTint;
            if (_pasteFallbackMat != null)
            {
                _pasteFallbackMat.SetColor(BaseColorId, tint);
                _pasteFallbackMat.SetColor(ColorId, tint);
            }
            foreach (var kvp in _pasteMatByTex)
            {
                if (kvp.Value == null) continue;
                kvp.Value.SetColor(BaseColorId, tint);
                kvp.Value.SetColor(ColorId, tint);
            }

            for (int i = 0; i < count; i++)
            {
                PasteGhostItem item = items[i];
                if (item.Definition == null) continue;

                Material mat = GetOrCreatePasteMaterial(item.Definition, tint);

                while (_pasteGhosts.Count <= i)
                {
                    _pasteGhosts.Add(null);
                    _pasteGhostKeys.Add((null, false));
                }

                if (_pasteGhosts[i] == null || _pasteGhostKeys[i].def != item.Definition || _pasteGhostKeys[i].mirrored != item.IsMirrored)
                {
                    GameObject slotObj = _pasteGhosts[i];
                    RebuildGhost(ref slotObj, item.Definition, mat, $"PasteGhost_{i}", item.IsMirrored, _pastePreviewRoot);
                    _pasteGhosts[i] = slotObj;
                    _pasteGhostKeys[i] = (item.Definition, item.IsMirrored);
                }

                GameObject go = _pasteGhosts[i];
                if (go == null) continue;
                go.SetActive(true);
                go.transform.position = GridMath.GridToWorld(item.Origin, gridScale);
                go.transform.rotation = item.Rotation.ToQuaternion();
                go.transform.localScale = Vector3.one * (gridScale * 1.004f);
            }

            for (int i = count; i < _pasteGhosts.Count; i++)
            {
                if (_pasteGhosts[i] != null) _pasteGhosts[i].SetActive(false);
            }
        }

        public void HidePastePreview()
        {
            if (_pastePreviewRoot != null)
                _pastePreviewRoot.gameObject.SetActive(false);
        }

        private Material GetOrCreatePasteMaterial(BlockDefinitionSO def, Color tint)
        {
            Texture blockTex = def.Material != null ? def.Material.GetTexture(BaseMapId) : null;
            if (blockTex == null) return _pasteFallbackMat;

            if (!_pasteMatByTex.TryGetValue(blockTex, out Material mat) || mat == null)
            {
                mat = new Material(_primaryMat) { name = $"PasteGhostMat_{blockTex.name}" };
                mat.SetTexture(BaseMapId, blockTex);
                mat.SetColor(BaseColorId, tint);
                mat.SetColor(ColorId, tint);
                _pasteMatByTex[blockTex] = mat;
            }
            return mat;
        }

        public void Hide()
        {
            if (_primaryGhost != null) _primaryGhost.SetActive(false);
            SetOutlineVisible(_primaryOutline, false);
            HideMirrored();
        }

        public void HideMirrored()
        {
            for (int i = 0; i < MaxMirroredGhosts; i++)
                HideMirroredSlot(i);
        }

        private void RebuildGhost(ref GameObject ghostSlot, BlockDefinitionSO def, Material mat, string prefix, bool mirrored = false, Transform parentOverride = null)
        {
            if (ghostSlot != null)
            {
                if (Application.isPlaying) Destroy(ghostSlot);
                else DestroyImmediate(ghostSlot);
            }
            if (def == null) return;

            Transform targetParent = parentOverride != null ? parentOverride : transform;

            // Preserve the block's actual texture on the highlighted preview so orientation & part identity stay crystal clear
            Texture blockTex = def.Material != null ? def.Material.GetTexture(BaseMapId) : null;
            mat.SetTexture(BaseMapId, blockTex);

            if (def.EditorPrefab != null)
            {
                ghostSlot = Instantiate(def.EditorPrefab, targetParent);
            }
            else
            {
                ghostSlot = ProceduralBlockMesh.CreateFallbackVisual(def, mat, addCollider: false, mirrored: mirrored);
                ghostSlot.transform.SetParent(targetParent, false);
            }

            ghostSlot.name = $"{prefix}_{def.BlockId}";

            foreach (Collider col in ghostSlot.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            SetLayerRecursively(ghostSlot, 2); // Ignore Raycast

            foreach (Renderer r in ghostSlot.GetComponentsInChildren<Renderer>(true))
            {
                r.SetPropertyBlock(null);
                Material[] mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        private LineRenderer[] CreateBoxOutlinePool(string prefix, float width)
        {
            // 2 loops (bottom & top) + 4 vertical corner pillars = 6 LineRenderers
            var lines = new LineRenderer[6];
            for (int i = 0; i < 6; i++)
            {
                var go = new GameObject($"{prefix}_{i}");
                go.transform.SetParent(transform, false);
                go.layer = 2;
                var lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = _outlineLineMat;
                lr.startWidth = width;
                lr.endWidth = width;
                lr.loop = i < 2;
                lr.positionCount = i < 2 ? 4 : 2;
                lr.useWorldSpace = true;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lines[i] = lr;
            }
            return lines;
        }

        private static void UpdateBoxOutline(LineRenderer[] lines, Vector3 worldOrigin, Quaternion rot, Vector3Int dim, float s, Color col)
        {
            if (lines == null || lines.Length < 6) return;

            float pad = 0.02f * s;
            float x0 = (-0.5f * s) - pad, x1 = ((dim.x - 0.5f) * s) + pad;
            float y0 = (-0.5f * s) - pad, y1 = ((dim.y - 0.5f) * s) + pad;
            float z0 = (-0.5f * s) - pad, z1 = ((dim.z - 0.5f) * s) + pad;

            Vector3 c000 = worldOrigin + rot * new Vector3(x0, y0, z0);
            Vector3 c100 = worldOrigin + rot * new Vector3(x1, y0, z0);
            Vector3 c101 = worldOrigin + rot * new Vector3(x1, y0, z1);
            Vector3 c001 = worldOrigin + rot * new Vector3(x0, y0, z1);
            Vector3 c010 = worldOrigin + rot * new Vector3(x0, y1, z0);
            Vector3 c110 = worldOrigin + rot * new Vector3(x1, y1, z0);
            Vector3 c111 = worldOrigin + rot * new Vector3(x1, y1, z1);
            Vector3 c011 = worldOrigin + rot * new Vector3(x0, y1, z1);

            for (int i = 0; i < 6; i++)
            {
                if (lines[i] == null) return;
                lines[i].enabled = true;
                lines[i].startColor = col;
                lines[i].endColor = col;
            }

            lines[0].SetPosition(0, c000); lines[0].SetPosition(1, c100); lines[0].SetPosition(2, c101); lines[0].SetPosition(3, c001);
            lines[1].SetPosition(0, c010); lines[1].SetPosition(1, c110); lines[1].SetPosition(2, c111); lines[1].SetPosition(3, c011);
            lines[2].SetPosition(0, c000); lines[2].SetPosition(1, c010);
            lines[3].SetPosition(0, c100); lines[3].SetPosition(1, c110);
            lines[4].SetPosition(0, c101); lines[4].SetPosition(1, c111);
            lines[5].SetPosition(0, c001); lines[5].SetPosition(1, c011);
        }

        private static void SetOutlineVisible(LineRenderer[] lines, bool visible)
        {
            if (lines == null) return;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] != null) lines[i].enabled = visible;
            }
        }

        private static Material CreateRuntimeHighlightedMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = "GhostHighlightedPreviewMat" };

            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursively(child.gameObject, layer);
        }
    }
}
