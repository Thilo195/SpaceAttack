using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Combat;
using VoxelStarship.Compiler;

namespace VoxelStarship.UI
{
    /// <summary>
    /// Renders a live, slowly rotating, see-through 3D holographic damage scan of the currently selected ship
    /// into a RenderTexture for CombatHUD (Blue = intact, Amber = damaged, Red = critical, Empty = blown-out holes).
    /// Placed far off-scene (Y = -5000) and disabled whenever no ship is selected for zero idle overhead.
    /// </summary>
    public class ShipDamageHoloViewer : MonoBehaviour
    {
        private const int TextureResolution = 320;
        private static readonly Vector3 StudioOrigin = new Vector3(0f, -5000f, 0f);

        private RenderTexture _renderTexture;
        private Camera _holoCam;
        private Transform _pivotTransform;
        private MeshFilter _holoMeshFilter;
        private MeshRenderer _holoMeshRenderer;
        private Transform _turretsContainer;
        private readonly System.Collections.Generic.List<(TurretMount liveMount, GameObject holoGo, Transform holoYaw, Transform holoPitch)> _holoTurrets = new();
        private Material _holoMat;
        private Mesh _holoMesh;

        private CombatUnit _currentUnit;
        private ShipVoxelDamageGrid _currentGrid;
        private int _lastSyncedRevision = -1;

        private float _yawDeg = 35f;
        private float _pitchDeg = 24f;
        private float _autoSpinSpeed = 28f;
        private float _manualPauseTimer;

        public RenderTexture OutputTexture => _renderTexture;
        public bool HasValidTarget => _currentUnit != null && _currentUnit.IsAlive && _currentGrid != null;

        private void Awake()
        {
            BuildStudio();
        }

        private void OnDestroy()
        {
            if (_holoCam != null) _holoCam.targetTexture = null;
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
            }
            if (_holoMat != null) Destroy(_holoMat);
            if (_holoMesh != null) Destroy(_holoMesh);
        }

        private void BuildStudio()
        {
            _renderTexture = new RenderTexture(TextureResolution, TextureResolution, 16, RenderTextureFormat.ARGB32)
            {
                name = "ShipDamageHoloRT",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear
            };
            _renderTexture.Create();

            var studioGo = new GameObject("[ShipDamageHoloStudio]");
            studioGo.transform.SetParent(transform, false);
            studioGo.transform.position = StudioOrigin;

            var camGo = new GameObject("HoloCamera");
            camGo.transform.SetParent(studioGo.transform, false);
            _holoCam = camGo.AddComponent<Camera>();
            _holoCam.targetTexture = _renderTexture;
            _holoCam.clearFlags = CameraClearFlags.SolidColor;
            _holoCam.backgroundColor = new Color(0.02f, 0.06f, 0.11f, 1f);
            _holoCam.fieldOfView = 34f;
            _holoCam.nearClipPlane = 0.4f;
            _holoCam.farClipPlane = 600f;
            _holoCam.depth = -50f;
            _holoCam.enabled = false;

            var pivotGo = new GameObject("HoloPivot");
            pivotGo.transform.SetParent(studioGo.transform, false);
            pivotGo.transform.localPosition = Vector3.zero;
            _pivotTransform = pivotGo.transform;

            var modelGo = new GameObject("HoloShipMesh");
            modelGo.transform.SetParent(_pivotTransform, false);
            _holoMeshFilter = modelGo.AddComponent<MeshFilter>();
            _holoMeshRenderer = modelGo.AddComponent<MeshRenderer>();

            _holoMat = CreateHologramMaterial();
            _holoMeshRenderer.sharedMaterial = _holoMat;
            _holoMeshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _holoMeshRenderer.receiveShadows = false;

            var turretsGo = new GameObject("HoloTurrets");
            turretsGo.transform.SetParent(modelGo.transform, false);
            _turretsContainer = turretsGo.transform;
        }

        public void SetTargetUnit(CombatUnit unit)
        {
            if (unit == null || !unit.IsAlive || unit.Compiled == null || unit.Compiled.VoxelDamageGrid == null)
            {
                _currentUnit = null;
                _currentGrid = null;
                if (_holoCam != null) _holoCam.enabled = false;
                return;
            }

            if (_currentUnit != unit)
            {
                _currentUnit = unit;
                _currentGrid = unit.Compiled.VoxelDamageGrid;
                _lastSyncedRevision = -1;
                RebuildHoloMeshFromTarget();
                FrameCameraToTarget(unit.Compiled.LocalBounds);
            }

            if (_holoCam != null) _holoCam.enabled = true;
            SyncDamageBuffersIfNeeded();
        }

        public void DragRotate(Vector2 screenDelta)
        {
            _yawDeg -= screenDelta.x * 0.65f;
            _pitchDeg = Mathf.Clamp(_pitchDeg + screenDelta.y * 0.45f, -65f, 75f);
            _manualPauseTimer = 1.6f;
        }

        private void LateUpdate()
        {
            if (!HasValidTarget)
            {
                if (_holoCam != null && _holoCam.enabled) _holoCam.enabled = false;
                return;
            }

            SyncDamageBuffersIfNeeded();

            if (_manualPauseTimer > 0f)
            {
                _manualPauseTimer -= Time.unscaledDeltaTime;
            }
            else
            {
                _yawDeg = Mathf.Repeat(_yawDeg + _autoSpinSpeed * Time.unscaledDeltaTime, 360f);
            }

            if (_pivotTransform != null)
            {
                _pivotTransform.localRotation = Quaternion.Euler(_pitchDeg, _yawDeg, 0f);
            }

            // Mirror live turret active state & barrel aim angles inside the 3D Hull Scanner!
            for (int i = 0; i < _holoTurrets.Count; i++)
            {
                var t = _holoTurrets[i];
                if (t.holoGo == null) continue;
                bool alive = t.liveMount != null && t.liveMount.gameObject.activeInHierarchy;
                if (t.holoGo.activeSelf != alive) t.holoGo.SetActive(alive);
                if (alive)
                {
                    if (t.holoYaw != null && t.liveMount.BaseYawTransform != null)
                        t.holoYaw.localRotation = t.liveMount.BaseYawTransform.localRotation;
                    if (t.holoPitch != null && t.liveMount.BarrelPitchTransform != null)
                        t.holoPitch.localRotation = t.liveMount.BarrelPitchTransform.localRotation;
                }
            }
        }

        private void RebuildHoloMeshFromTarget()
        {
            if (_currentGrid == null || _currentGrid.BakedMesh == null) return;

            Mesh src = _currentGrid.BakedMesh;
            if (_holoMesh != null) Destroy(_holoMesh);

            _holoMesh = new Mesh { name = $"HoloMesh_{_currentUnit.name}" };
            if (src.vertexCount > 65000) _holoMesh.indexFormat = IndexFormat.UInt32;

            // Merge all submesh triangles into 1 single submesh for single-draw-call hologram rendering
            _holoMesh.vertices = _currentGrid.LiveVertices ?? src.vertices;
            _holoMesh.triangles = src.triangles;
            _holoMesh.normals = src.normals;
            if (_currentGrid.HoloVertexColors != null && _currentGrid.HoloVertexColors.Length == src.vertexCount)
                _holoMesh.colors32 = _currentGrid.HoloVertexColors;
            _holoMesh.RecalculateBounds();

            _holoMeshFilter.sharedMesh = _holoMesh;
            _holoMeshFilter.transform.localPosition = -_currentUnit.Compiled.LocalBounds.center;
            _lastSyncedRevision = _currentGrid.HoloRevision;

            RebuildHoloTurrets();
        }

        private void RebuildHoloTurrets()
        {
            for (int i = 0; i < _holoTurrets.Count; i++)
            {
                if (_holoTurrets[i].holoGo != null) Destroy(_holoTurrets[i].holoGo);
            }
            _holoTurrets.Clear();

            if (_turretsContainer == null || _currentUnit == null || _currentUnit.Compiled == null) return;

            Color turretHoloCol = new Color(0.28f, 0.88f, 1.0f, 0.58f);
            var turrets = _currentUnit.Compiled.Turrets;
            for (int i = 0; i < turrets.Count; i++)
            {
                TurretMount tm = turrets[i];
                if (tm == null || tm.SourceDefinition == null) continue;

                var tGo = new GameObject($"HoloTurret_{i}");
                tGo.transform.SetParent(_turretsContainer, false);
                tGo.transform.localPosition = tm.transform.localPosition;
                tGo.transform.localRotation = tm.transform.localRotation;
                tGo.transform.localScale = tm.transform.localScale;

                TurretMount.BuildWeaponVisual(
                    tGo.transform,
                    tm.SourceDefinition,
                    turretHoloCol,
                    _holoMat,
                    out Transform yawT,
                    out Transform pitchT,
                    out _,
                    applyPropertyBlocks: true
                );

                foreach (Renderer r in tGo.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }

                tGo.SetActive(tm.gameObject.activeInHierarchy);
                _holoTurrets.Add((tm, tGo, yawT, pitchT));
            }
        }

        private void SyncDamageBuffersIfNeeded()
        {
            if (_currentGrid == null || _holoMesh == null) return;
            if (_currentGrid.HoloRevision == _lastSyncedRevision) return;

            if (_currentGrid.LiveVertices != null && _currentGrid.LiveVertices.Length == _holoMesh.vertexCount)
                _holoMesh.vertices = _currentGrid.LiveVertices;

            if (_currentGrid.HoloVertexColors != null && _currentGrid.HoloVertexColors.Length == _holoMesh.vertexCount)
                _holoMesh.colors32 = _currentGrid.HoloVertexColors;

            _lastSyncedRevision = _currentGrid.HoloRevision;
        }

        private void FrameCameraToTarget(Bounds localBounds)
        {
            if (_holoCam == null) return;
            float radius = Mathf.Max(2.2f, localBounds.extents.magnitude);
            float dist = radius * 3.15f;
            _holoCam.transform.localPosition = new Vector3(0f, 0f, -dist);
            _holoCam.transform.localRotation = Quaternion.identity;
            _holoCam.farClipPlane = Mathf.Max(200f, dist * 3.5f);
        }

        private static Material CreateHologramMaterial()
        {
            // URP Particles/Unlit natively multiplies per-vertex Color32 (including alpha!) with _BaseColor
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                            ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = "ShipDamageHologramMat" };
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", 0f);   // Alpha blend (see-through outer blue hull + vivid red damaged interiors!)
            mat.SetFloat("_ColorMode", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", (float)CullMode.Off); // Double-sided so blown-out holes reveal hollow interior walls!
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetColor("_Color", Color.white);
            return mat;
        }
    }
}
