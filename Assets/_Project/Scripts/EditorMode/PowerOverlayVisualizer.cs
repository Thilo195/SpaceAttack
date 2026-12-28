using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    /// <summary>
    /// Power / Cable X-Ray overlay for ShipEditorScene.
    /// When enabled:
    /// - Makes non-cable structural blocks semi-transparent so internal wiring is clearly visible.
    /// - Renders glowing 3D cable cores and conduit links colored by cable tier (or flashing red if overloaded).
    /// - Animates waves of energy pulses flowing outward from Fusion Reactors to every powered consumer.
    /// </summary>
    public class PowerOverlayVisualizer : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ShipGrid shipGrid;
        [SerializeField] private ShipValidator shipValidator;

        [Header("Animation")]
        [SerializeField] private float pulseSpeed = 2.1f;
        [SerializeField] private float depthPhaseStep = 0.26f;

        private bool _isActive;
        private Transform _overlayRoot;
        private Transform _staticGraphRoot;
        private Transform _pulsesRoot;

        private Material _xrayGlassMat;
        private Material _glowNodeMat;

        private Mesh _cubeMesh;
        private Mesh _sphereMesh;

        private GameObject _hoverCursorPrimary;
        private GameObject _hoverCursorMirror;

        private readonly List<PulseVisual> _activePulses = new();
        private readonly List<Renderer> _overloadRenderers = new();
        private readonly List<Renderer> _unpoweredRenderers = new();

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private struct PulseVisual
        {
            public Transform Transform;
            public Renderer Renderer;
            public Vector3 StartWorld;
            public Vector3 EndWorld;
            public int Depth;
            public Color BaseColor;
            public bool IsOverloaded;
            public float BaseScale;
        }

        public bool IsActive => _isActive;

        private void Awake()
        {
            if (shipGrid == null) shipGrid = FindAnyObjectByType<ShipGrid>();
            if (shipValidator == null) shipValidator = FindAnyObjectByType<ShipValidator>();

            _xrayGlassMat = CreateTransparentMaterial("PowerXRayBlockMat", zWrite: false);
            _glowNodeMat = CreateAdditiveGlowMaterial("PowerCableGlowMat");

            _cubeMesh = ExtractPrimitiveMesh(PrimitiveType.Cube);
            _sphereMesh = ExtractPrimitiveMesh(PrimitiveType.Sphere);

            var rootGo = new GameObject("PowerOverlayVisuals");
            rootGo.transform.SetParent(transform, false);
            _overlayRoot = rootGo.transform;

            var staticGo = new GameObject("CableNetworkGraph");
            staticGo.transform.SetParent(_overlayRoot, false);
            _staticGraphRoot = staticGo.transform;

            var pulseGo = new GameObject("EnergyFlowPulses");
            pulseGo.transform.SetParent(_overlayRoot, false);
            _pulsesRoot = pulseGo.transform;

            _hoverCursorPrimary = CreateGlowBox("CableHoverPrimary", _overlayRoot, Vector3.zero, Vector3.one * 0.92f, new Color(0.25f, 0.95f, 1f, 0.45f), useTransparentMat: true);
            _hoverCursorMirror = CreateGlowBox("CableHoverMirror", _overlayRoot, Vector3.zero, Vector3.one * 0.92f, new Color(0.25f, 0.95f, 1f, 0.45f), useTransparentMat: true);
            _hoverCursorPrimary.SetActive(false);
            _hoverCursorMirror.SetActive(false);

            _overlayRoot.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            if (shipValidator != null)
                shipValidator.OnReportUpdated += HandleReportUpdated;
            else if (shipGrid != null)
                shipGrid.OnGridChanged += HandleGridChanged;
        }

        private void OnDisable()
        {
            if (shipValidator != null) shipValidator.OnReportUpdated -= HandleReportUpdated;
            if (shipGrid != null) shipGrid.OnGridChanged -= HandleGridChanged;
            RestoreAllBlockMaterials();
        }

        private void OnDestroy()
        {
            RestoreAllBlockMaterials();
            if (_xrayGlassMat != null) Destroy(_xrayGlassMat);
            if (_glowNodeMat != null) Destroy(_glowNodeMat);
        }

        public void SetActive(bool active)
        {
            if (_isActive == active) return;
            _isActive = active;

            if (_overlayRoot != null)
                _overlayRoot.gameObject.SetActive(_isActive);

            if (_isActive)
            {
                RebuildOverlay();
            }
            else
            {
                HideHoverCursor();
                RestoreAllBlockMaterials();
            }
        }

        public void Toggle() => SetActive(!_isActive);

        public void ShowHoverCursor(Vector3Int primaryCell, bool hasMirror, Vector3Int mirrorCell, Color tint)
        {
            if (shipGrid == null) return;
            float s = shipGrid.GridScale;

            if (_hoverCursorPrimary != null)
            {
                _hoverCursorPrimary.SetActive(true);
                _hoverCursorPrimary.transform.position = GridMath.GridToWorld(primaryCell, s);
                _hoverCursorPrimary.transform.localScale = Vector3.one * (s * 0.96f);
                ApplyTint(_hoverCursorPrimary.GetComponent<Renderer>(), new Color(tint.r, tint.g, tint.b, 0.42f));
            }

            if (_hoverCursorMirror != null)
            {
                _hoverCursorMirror.SetActive(hasMirror);
                if (hasMirror)
                {
                    _hoverCursorMirror.transform.position = GridMath.GridToWorld(mirrorCell, s);
                    _hoverCursorMirror.transform.localScale = Vector3.one * (s * 0.96f);
                    ApplyTint(_hoverCursorMirror.GetComponent<Renderer>(), new Color(tint.r, tint.g, tint.b, 0.42f));
                }
            }
        }

        public void HideHoverCursor()
        {
            if (_hoverCursorPrimary != null) _hoverCursorPrimary.SetActive(false);
            if (_hoverCursorMirror != null) _hoverCursorMirror.SetActive(false);
        }

        private void HandleReportUpdated(ShipStatsReport _)
        {
            if (_isActive) RebuildOverlay();
        }

        private void HandleGridChanged()
        {
            if (_isActive) RebuildOverlay();
        }

        private void Update()
        {
            if (!_isActive) return;

            float tNow = Time.time;

            // Animate energy pulses streaming outward from Fusion Reactors -> Cables -> Consumers
            for (int i = 0; i < _activePulses.Count; i++)
            {
                PulseVisual p = _activePulses[i];
                if (p.Transform == null) continue;

                float speed = p.IsOverloaded ? pulseSpeed * 1.65f : pulseSpeed;
                float phase = Mathf.Repeat(tNow * speed - p.Depth * depthPhaseStep, 1f);
                p.Transform.position = Vector3.Lerp(p.StartWorld, p.EndWorld, phase);

                // Smooth fade-in and fade-out along each cell hop with subtle breathing scale
                float envelope = Mathf.Sin(phase * Mathf.PI);
                float scale = p.BaseScale * Mathf.Lerp(0.65f, 1.35f, envelope);
                p.Transform.localScale = Vector3.one * scale;

                Color c = p.IsOverloaded
                    ? Color.Lerp(new Color(1f, 0.2f, 0.1f, 1f), new Color(1f, 0.85f, 0.2f, 1f), Mathf.PingPong(tNow * 6f, 1f))
                    : p.BaseColor;
                c.a = Mathf.Clamp01(0.35f + envelope * 0.65f);
                ApplyTint(p.Renderer, c);
            }

            // Flash overloaded cable nodes & unpowered consumer beacons
            float flash = 0.5f + 0.5f * Mathf.Sin(tNow * 7.5f);
            if (_overloadRenderers.Count > 0)
            {
                Color ovCol = Color.Lerp(new Color(1f, 0.15f, 0.1f, 0.85f), new Color(1f, 0.68f, 0.15f, 1f), flash);
                for (int i = 0; i < _overloadRenderers.Count; i++)
                {
                    if (_overloadRenderers[i] != null) ApplyTint(_overloadRenderers[i], ovCol);
                }
            }

            if (_unpoweredRenderers.Count > 0)
            {
                Color unCol = Color.Lerp(new Color(0.95f, 0.18f, 0.18f, 0.45f), new Color(1f, 0.35f, 0.25f, 0.95f), flash);
                for (int i = 0; i < _unpoweredRenderers.Count; i++)
                {
                    if (_unpoweredRenderers[i] != null) ApplyTint(_unpoweredRenderers[i], unCol);
                }
            }
        }

        public void RebuildOverlay()
        {
            if (shipGrid == null) return;

            ClearChildren(_staticGraphRoot);
            ClearChildren(_pulsesRoot);
            _activePulses.Clear();
            _overloadRenderers.Clear();
            _unpoweredRenderers.Clear();

            ShipStatsReport report = shipValidator != null ? shipValidator.LatestReport : null;
            PowerNetworkResult net = report != null ? report.PowerNetwork : null;
            float s = shipGrid.GridScale;

            // 1. Apply see-through X-Ray material to blocks without cables (and subtle translucent shells to cable/power blocks)
            IReadOnlyList<PlacedBlockInstance> blocks = shipGrid.AllBlocks;
            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                BlockDefinitionSO d = b.Definition;
                bool hasEmbeddedCable = shipGrid.HasAnyCableInBlock(b);
                bool isGenerator = d.PowerGeneration > 0.01f;
                bool isHeavyConduit = d.BuiltInPowerTransferCapacity > 0.01f || d.Category == BlockCategory.PowerConduit;
                bool isConsumer = d.PowerConsumption > 0.01f;

                if (isGenerator)
                {
                    // Reactors/Bridges stay prominently readable with glowing turquoise shell
                    b.SetXRayMaterialOverride(_xrayGlassMat, new Color(0.18f, 0.92f, 0.82f, 0.52f));
                }
                else if (isHeavyConduit)
                {
                    // 1x1x1 Heavy Power Conduits glow warm cyan-gold
                    b.SetXRayMaterialOverride(_xrayGlassMat, new Color(0.35f, 0.90f, 1.0f, 0.45f));
                }
                else if (isConsumer)
                {
                    bool unpowered = report != null && report.UnpoweredBlocks.Contains(b);
                    Color consumerTint = unpowered
                        ? new Color(1.0f, 0.22f, 0.20f, 0.50f)
                        : new Color(0.28f, 0.85f, 0.52f, 0.40f);
                    b.SetXRayMaterialOverride(_xrayGlassMat, consumerTint);
                }
                else if (hasEmbeddedCable)
                {
                    // Armor/hull blocks that DO contain cables: lightly visible framing shell
                    b.SetXRayMaterialOverride(_xrayGlassMat, new Color(0.55f, 0.72f, 0.88f, 0.28f));
                }
                else
                {
                    // Non-cable blocks: very transparent ghost-glass so internal power lines shine through
                    b.SetXRayMaterialOverride(_xrayGlassMat, new Color(0.45f, 0.58f, 0.75f, 0.13f));
                }
            }

            // 2. Render 3D glowing cores for Reactors, Heavy Conduits, Embedded Cables, and Unpowered Consumer beacons
            var conductiveCells = new HashSet<Vector3Int>();

            if (net != null)
            {
                foreach (Vector3Int genCell in net.GeneratorCells)
                {
                    conductiveCells.Add(genCell);
                    Vector3 pos = GridMath.GridToWorld(genCell, s);
                    CreateGlowSphere("ReactorCoreNode", _staticGraphRoot, pos, s * 0.54f, new Color(0.20f, 1.0f, 0.88f, 0.95f));
                }

                foreach (Vector3Int busCell in net.HeavyConduitCells)
                {
                    conductiveCells.Add(busCell);
                    bool overloaded = net.OverloadedCells.Contains(busCell);
                    Vector3 pos = GridMath.GridToWorld(busCell, s);
                    GameObject node = CreateGlowBox("HeavyConduitNode", _staticGraphRoot, pos, Vector3.one * (s * 0.44f),
                        overloaded ? new Color(1f, 0.25f, 0.15f, 1f) : new Color(0.55f, 0.96f, 1f, 0.95f), useTransparentMat: false);
                    if (overloaded) _overloadRenderers.Add(node.GetComponent<Renderer>());
                }
            }

            foreach (var kvp in shipGrid.AllCables)
            {
                Vector3Int cell = kvp.Key;
                CableTier tier = kvp.Value;
                if (tier == CableTier.None) continue;

                conductiveCells.Add(cell);
                bool isPowered = net != null && net.CellDepth.ContainsKey(cell);
                bool isOverloaded = net != null && net.OverloadedCells.Contains(cell);

                Color col = isOverloaded
                    ? new Color(1f, 0.2f, 0.12f, 1f)
                    : (isPowered ? CableTierInfo.GetColor(tier) : CableTierInfo.GetColor(tier) * 0.45f);
                col.a = isPowered ? 0.95f : 0.6f;

                float nodeScale = tier switch
                {
                    CableTier.Tier3_PlasmaConduit => s * 0.34f,
                    CableTier.Tier2_Superconductor => s * 0.28f,
                    _ => s * 0.22f
                };

                GameObject node = CreateGlowBox($"CableNode_{cell.x}_{cell.y}_{cell.z}", _staticGraphRoot,
                    GridMath.GridToWorld(cell, s), Vector3.one * nodeScale, col, useTransparentMat: false);
                if (isOverloaded) _overloadRenderers.Add(node.GetComponent<Renderer>());
            }

            // 3. Draw 3D glowing conduit links between every pair of adjacent conductive cells
            Vector3Int[] positiveDirs = { Vector3Int.right, Vector3Int.up, Vector3Int.forward };
            foreach (Vector3Int cell in conductiveCells)
            {
                Vector3 pA = GridMath.GridToWorld(cell, s);
                for (int d = 0; d < positiveDirs.Length; d++)
                {
                    Vector3Int neighbor = cell + positiveDirs[d];
                    if (!conductiveCells.Contains(neighbor)) continue;

                    Vector3 pB = GridMath.GridToWorld(neighbor, s);
                    bool isPowered = net != null && net.CellDepth.ContainsKey(cell) && net.CellDepth.ContainsKey(neighbor);
                    bool isOverloaded = net != null && (net.OverloadedCells.Contains(cell) || net.OverloadedCells.Contains(neighbor));
                    bool isHeavy = net != null && (net.HeavyConduitCells.Contains(cell) && net.HeavyConduitCells.Contains(neighbor));

                    Color linkCol = ResolveLinkColor(cell, neighbor, net, isPowered, isOverloaded, isHeavy);
                    float thickness = isHeavy ? s * 0.24f : (isPowered ? s * 0.14f : s * 0.10f);

                    GameObject beam = CreateGlowBeam("CableLink", _staticGraphRoot, pA, pB, thickness, linkCol);
                    if (isOverloaded) _overloadRenderers.Add(beam.GetComponent<Renderer>());
                }
            }

            // 4. Draw feeder beams into powered consumers & spawn animated energy pulses along the BFS flow tree!
            if (net != null)
            {
                for (int i = 0; i < net.FlowEdges.Count; i++)
                {
                    PowerFlowEdge edge = net.FlowEdges[i];
                    Vector3 startPos = GridMath.GridToWorld(edge.FromCell, s);
                    Vector3 endPos = GridMath.GridToWorld(edge.ToCell, s);

                    if (edge.IsConsumerFeed)
                    {
                        Color feedCol = edge.IsOverloaded
                            ? new Color(1f, 0.25f, 0.15f, 0.95f)
                            : new Color(0.35f, 1.0f, 0.65f, 0.88f);
                        CreateGlowBeam("ConsumerFeedLink", _staticGraphRoot, startPos, endPos, s * 0.11f, feedCol);
                    }

                    // Spawn animated energy pulse on every edge carrying power (or all powered branches gently)
                    bool hasActiveLoad = edge.FlowMW > 0.01f;
                    Color pulseCol = edge.IsOverloaded
                        ? new Color(1f, 0.25f, 0.12f, 1f)
                        : (edge.IsHeavyConduit
                            ? new Color(0.70f, 0.98f, 1.0f, 1f)
                            : (edge.EmbeddedTier != CableTier.None
                                ? Color.Lerp(CableTierInfo.GetColor(edge.EmbeddedTier), Color.white, 0.45f)
                                : new Color(0.45f, 1.0f, 0.85f, 1f)));

                    if (!hasActiveLoad) pulseCol *= 0.45f;

                    float pulseScale = edge.IsHeavyConduit
                        ? s * 0.30f
                        : (hasActiveLoad ? s * 0.22f : s * 0.14f);

                    GameObject orb = CreateGlowSphere($"Pulse_{i}", _pulsesRoot, startPos, pulseScale, pulseCol);
                    _activePulses.Add(new PulseVisual
                    {
                        Transform = orb.transform,
                        Renderer = orb.GetComponent<Renderer>(),
                        StartWorld = startPos,
                        EndWorld = endPos,
                        Depth = edge.Depth,
                        BaseColor = pulseCol,
                        IsOverloaded = edge.IsOverloaded,
                        BaseScale = pulseScale
                    });
                }
            }

            // 5. Mark unpowered consumers with pulsing red alert cores
            if (report != null)
            {
                foreach (PlacedBlockInstance unpowered in report.UnpoweredBlocks)
                {
                    if (unpowered == null || unpowered.OccupiedCells.Length == 0) continue;
                    Vector3 pos = GridMath.GridToWorld(unpowered.OccupiedCells[0], s);
                    GameObject alert = CreateGlowSphere("UnpoweredBeacon", _staticGraphRoot, pos, s * 0.38f, new Color(1f, 0.2f, 0.2f, 0.9f));
                    _unpoweredRenderers.Add(alert.GetComponent<Renderer>());
                }
            }
        }

        private Color ResolveLinkColor(Vector3Int a, Vector3Int b, PowerNetworkResult net, bool powered, bool overloaded, bool heavy)
        {
            if (overloaded) return new Color(1f, 0.22f, 0.12f, 1f);
            if (heavy) return powered ? new Color(0.50f, 0.96f, 1.0f, 0.95f) : new Color(0.25f, 0.50f, 0.55f, 0.55f);

            CableTier tA = CableTier.None;
            CableTier tB = CableTier.None;
            shipGrid.TryGetCableAt(a, out tA);
            shipGrid.TryGetCableAt(b, out tB);
            CableTier best = (CableTier)Mathf.Max((int)tA, (int)tB);

            Color baseCol = best != CableTier.None
                ? CableTierInfo.GetColor(best)
                : new Color(0.20f, 0.95f, 0.85f, 1f);

            if (!powered) baseCol *= 0.45f;
            baseCol.a = powered ? 0.92f : 0.55f;
            return baseCol;
        }

        private void RestoreAllBlockMaterials()
        {
            if (shipGrid == null) return;
            IReadOnlyList<PlacedBlockInstance> blocks = shipGrid.AllBlocks;
            for (int i = 0; i < blocks.Count; i++)
            {
                blocks[i]?.ClearXRayOverride();
            }
        }

        private GameObject CreateGlowBox(string name, Transform parent, Vector3 pos, Vector3 scale, Color color, bool useTransparentMat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            go.layer = 2; // Ignore Raycast

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = _cubeMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = useTransparentMat ? _xrayGlassMat : _glowNodeMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            ApplyTint(mr, color);
            return go;
        }

        private GameObject CreateGlowSphere(string name, Transform parent, Vector3 pos, float diameter, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = Vector3.one * diameter;
            go.layer = 2; // Ignore Raycast

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = _sphereMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _glowNodeMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            ApplyTint(mr, color);
            return go;
        }

        private GameObject CreateGlowBeam(string name, Transform parent, Vector3 a, Vector3 b, float thickness, Color color)
        {
            Vector3 diff = b - a;
            float len = diff.magnitude;
            if (len < 0.001f) return CreateGlowBox(name, parent, a, Vector3.one * thickness, color, false);

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = (a + b) * 0.5f;
            go.transform.rotation = Quaternion.LookRotation(diff / len, Vector3.up);
            go.transform.localScale = new Vector3(thickness, thickness, len);
            go.layer = 2; // Ignore Raycast

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = _cubeMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _glowNodeMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            ApplyTint(mr, color);
            return go;
        }

        private static void ApplyTint(Renderer r, Color color)
        {
            if (r == null) return;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetColor(BaseColorId, color);
            mpb.SetColor(ColorId, color);
            r.SetPropertyBlock(mpb);
        }

        private static void ClearChildren(Transform t)
        {
            if (t == null) return;
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                Destroy(t.GetChild(i).gameObject);
            }
        }

        private static Mesh ExtractPrimitiveMesh(PrimitiveType type)
        {
            var temp = GameObject.CreatePrimitive(type);
            Mesh m = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
            return m;
        }

        private static Material CreateTransparentMaterial(string matName, bool zWrite)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = matName };
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", zWrite ? 1f : 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor(BaseColorId, Color.white);
            return mat;
        }

        private static Material CreateAdditiveGlowMaterial(string matName)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = matName };
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f); // Additive glow
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.One);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent + 10;
            mat.SetColor(BaseColorId, Color.white);
            return mat;
        }
    }
}
