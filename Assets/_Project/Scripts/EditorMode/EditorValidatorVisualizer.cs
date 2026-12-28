using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;

namespace VoxelStarship.EditorMode
{
    public class EditorValidationVisualizer : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ShipGrid shipGrid;
        [SerializeField] private ShipValidator shipValidator;

        [Header("Mirror Plane")]
        [SerializeField] private Color mirrorPlaneColor = new Color(0.15f, 0.85f, 1f, 0.12f);

        [Header("Turret LOS Arc Settings")]
        [SerializeField] private float turretLosRayLength = 10f;
        [SerializeField] private int azimuthSamples = 12;
        [SerializeField] private float[] elevationAngles = { 8f, 32f, 60f };
        [SerializeField] private Color losClearColor = new Color(0.2f, 1f, 0.45f, 0.55f);
        [SerializeField] private Color losBlockedColor = new Color(1f, 0.2f, 0.2f, 0.85f);

        [Header("Thruster Exhaust Warning")]
        [SerializeField] private Color exhaustBlockedColor = new Color(1f, 0.35f, 0.1f, 0.9f);

        [Header("Flight Direction Guide")]
        [SerializeField] private Color forwardGuideColor = new Color(0.18f, 0.96f, 0.72f, 0.92f);

        private Material _lineMat;
        private Material _planeMat;
        private Material _planeMatY;
        private Material _planeMatZ;
        private GameObject _mirrorPlaneQuad;
        private GameObject _mirrorPlaneYQuad;
        private GameObject _mirrorPlaneZQuad;
        private LineRenderer _forwardArrowShaft;
        private LineRenderer _forwardArrowHead;

        private readonly List<LineRenderer> _thrusterLines = new();
        private readonly List<LineRenderer> _turretLosLines = new();
        private readonly List<LineRenderer> _enhancerLinkLines = new();
        private readonly List<LineRenderer> _logisticsLinkLines = new();
        private readonly List<LineRenderer> _unconnectedEnhancerLines = new();
        private readonly List<LineRenderer> _connectedEnhancerRings = new();

        public bool IsShowingTurretLos { get; private set; }
        public float LastTurretClearPercent { get; private set; }

        private void Awake()
        {
            if (shipGrid == null) shipGrid = FindAnyObjectByType<ShipGrid>();
            if (shipValidator == null) shipValidator = FindAnyObjectByType<ShipValidator>();

            _lineMat = new Material(Shader.Find("Sprites/Default"));
            _planeMat = CreateMirrorPlaneMaterial(mirrorPlaneColor);
            _planeMatY = CreateMirrorPlaneMaterial(new Color(0.20f, 0.95f, 0.45f, 0.10f));
            _planeMatZ = CreateMirrorPlaneMaterial(new Color(1.0f, 0.68f, 0.18f, 0.10f));

            BuildMirrorPlane();
            BuildExtraMirrorPlanes();
            BuildTurretLosPool();
            BuildForwardDirectionGuide();
        }

        private void Start()
        {
            RefreshForwardDirectionGuide();
        }

        private void OnEnable()
        {
            if (shipValidator != null) shipValidator.OnReportUpdated += RefreshThrusterWarnings;
            if (shipGrid != null) shipGrid.OnGridChanged += RefreshForwardDirectionGuide;
        }

        private void OnDisable()
        {
            if (shipValidator != null) shipValidator.OnReportUpdated -= RefreshThrusterWarnings;
            if (shipGrid != null) shipGrid.OnGridChanged -= RefreshForwardDirectionGuide;
        }

        private void OnDestroy()
        {
            if (_lineMat != null) Destroy(_lineMat);
            if (_planeMat != null) Destroy(_planeMat);
            if (_planeMatY != null) Destroy(_planeMatY);
            if (_planeMatZ != null) Destroy(_planeMatZ);
        }

        private void BuildExtraMirrorPlanes()
        {
            _mirrorPlaneYQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _mirrorPlaneYQuad.name = "MirrorPlane_Y";
            Destroy(_mirrorPlaneYQuad.GetComponent<Collider>());
            _mirrorPlaneYQuad.transform.SetParent(transform, false);
            var mrY = _mirrorPlaneYQuad.GetComponent<MeshRenderer>();
            mrY.sharedMaterial = _planeMatY;
            mrY.shadowCastingMode = ShadowCastingMode.Off;
            mrY.receiveShadows = false;
            _mirrorPlaneYQuad.SetActive(false);

            _mirrorPlaneZQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _mirrorPlaneZQuad.name = "MirrorPlane_Z";
            Destroy(_mirrorPlaneZQuad.GetComponent<Collider>());
            _mirrorPlaneZQuad.transform.SetParent(transform, false);
            var mrZ = _mirrorPlaneZQuad.GetComponent<MeshRenderer>();
            mrZ.sharedMaterial = _planeMatZ;
            mrZ.shadowCastingMode = ShadowCastingMode.Off;
            mrZ.receiveShadows = false;
            _mirrorPlaneZQuad.SetActive(false);
        }

        public void UpdateMirrorPlanes(SymmetryConfig config)
        {
            UpdateMirrorPlane(config.XMode);
            if (shipGrid == null) return;

            BoundsInt b = shipGrid.ShipyardBounds;
            float s = shipGrid.GridScale;
            float centerX = ((b.xMin + b.xMax - 1) * 0.5f) * s;
            float centerY = ((b.yMin + b.yMax - 1) * 0.5f) * s;
            float centerZ = ((b.zMin + b.zMax - 1) * 0.5f) * s;

            if (_mirrorPlaneYQuad != null)
            {
                _mirrorPlaneYQuad.SetActive(config.MirrorY);
                if (config.MirrorY)
                {
                    float planeY = SymmetryHelper.GetMirrorPlaneWorldOffset(config.YMode, s);
                    _mirrorPlaneYQuad.transform.position = new Vector3(centerX, planeY, centerZ);
                    _mirrorPlaneYQuad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                    _mirrorPlaneYQuad.transform.localScale = new Vector3(b.size.x * s, b.size.z * s, 1f);
                }
            }

            if (_mirrorPlaneZQuad != null)
            {
                _mirrorPlaneZQuad.SetActive(config.MirrorZ);
                if (config.MirrorZ)
                {
                    _mirrorPlaneZQuad.transform.position = new Vector3(centerX, centerY, 0f);
                    _mirrorPlaneZQuad.transform.rotation = Quaternion.identity;
                    _mirrorPlaneZQuad.transform.localScale = new Vector3(b.size.x * s, b.size.y * s, 1f);
                }
            }
        }

        public void UpdateMirrorPlane(SymmetryMode mode)
        {
            if (_mirrorPlaneQuad == null || shipGrid == null) return;

            if (mode == SymmetryMode.Off)
            {
                _mirrorPlaneQuad.SetActive(false);
                return;
            }

            BoundsInt b = shipGrid.ShipyardBounds;
            float s = shipGrid.GridScale;
            float planeX = SymmetryHelper.GetMirrorPlaneWorldX(mode, s);
            float centerY = ((b.yMin + b.yMax - 1) * 0.5f) * s;
            float centerZ = ((b.zMin + b.zMax - 1) * 0.5f) * s;

            _mirrorPlaneQuad.SetActive(true);
            _mirrorPlaneQuad.transform.position = new Vector3(planeX, centerY, centerZ);
            _mirrorPlaneQuad.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            _mirrorPlaneQuad.transform.localScale = new Vector3(b.size.z * s, b.size.y * s, 1f);
        }

        public void ShowTurretLOS(Vector3Int gridOrigin, Int3 rotation, PlacedBlockInstance ignoreSelf = null, BlockDefinitionSO def = null)
        {
            if (shipGrid == null) return;

            IsShowingTurretLos = true;
            Quaternion rot = rotation.ToQuaternion();
            BlockDefinitionSO resolvedDef = def ?? ignoreSelf?.Definition;
            Vector3Int dims = resolvedDef != null ? resolvedDef.Dimensions : Vector3Int.one;
            Vector3 localCenterOffset = new Vector3((dims.x - 1) * 0.5f, (dims.y - 1) * 0.5f, (dims.z - 1) * 0.5f) * shipGrid.GridScale;

            bool isFixedMount = resolvedDef != null && !resolvedDef.HasGunBase && resolvedDef.WeaponDefinition != null && resolvedDef.WeaponDefinition.IsFixedArc;
            Vector3 origin;
            if (isFixedMount)
            {
                // Fixed laser cannons fire straight out of the small (X x Y) front face (+Z)
                origin = GridMath.GridToWorld(gridOrigin, shipGrid.GridScale)
                         + rot * (localCenterOffset + Vector3.forward * (dims.z * 0.52f * shipGrid.GridScale));
            }
            else
            {
                origin = GridMath.GridToWorld(gridOrigin, shipGrid.GridScale)
                         + rot * (localCenterOffset + Vector3.up * (dims.y * 0.48f * shipGrid.GridScale));
            }

            int rayIndex = 0;
            int clearCount = 0;
            int totalRays = elevationAngles.Length * azimuthSamples;

            float maxYaw = isFixedMount ? resolvedDef.WeaponDefinition.MaxYawDeg : 180f;
            float minPitch = isFixedMount ? resolvedDef.WeaponDefinition.MinPitchDeg : 0f;
            float maxPitch = isFixedMount ? resolvedDef.WeaponDefinition.MaxPitchDeg : 0f;

            for (int e = 0; e < elevationAngles.Length; e++)
            {
                float elevDeg = isFixedMount
                    ? Mathf.Lerp(minPitch, maxPitch, elevationAngles.Length > 1 ? e / (float)(elevationAngles.Length - 1) : 0.5f)
                    : elevationAngles[e];
                float elevRad = elevDeg * Mathf.Deg2Rad;
                float cosE = Mathf.Cos(elevRad);
                float sinE = Mathf.Sin(elevRad);

                for (int a = 0; a < azimuthSamples; a++)
                {
                    float azRad = isFixedMount
                        ? Mathf.Lerp(-maxYaw, maxYaw, azimuthSamples > 1 ? a / (float)(azimuthSamples - 1) : 0.5f) * Mathf.Deg2Rad
                        : (a / (float)azimuthSamples) * Mathf.PI * 2f;
                    Vector3 localDir = new Vector3(Mathf.Sin(azRad) * cosE, sinE, Mathf.Cos(azRad) * cosE);
                    Vector3 worldDir = (rot * localDir).normalized;

                    bool obstructed = false;
                    float hitDist = turretLosRayLength;

                    RaycastHit[] hits = Physics.RaycastAll(origin, worldDir, turretLosRayLength, ~0, QueryTriggerInteraction.Ignore);
                    for (int h = 0; h < hits.Length; h++)
                    {
                        var colRef = hits[h].collider.GetComponentInParent<PlacedBlockColliderRef>();
                        if (colRef != null && colRef.Instance != null && colRef.Instance != ignoreSelf)
                        {
                            if (hits[h].distance < hitDist)
                            {
                                hitDist = hits[h].distance;
                                obstructed = true;
                            }
                        }
                    }

                    if (!obstructed) clearCount++;

                    LineRenderer lr = _turretLosLines[rayIndex++];
                    lr.enabled = true;
                    Color c = obstructed ? losBlockedColor : losClearColor;
                    lr.startColor = c;
                    lr.endColor = new Color(c.r, c.g, c.b, obstructed ? 0.9f : 0.1f);
                    lr.SetPosition(0, origin);
                    lr.SetPosition(1, origin + worldDir * hitDist);
                }
            }

            LastTurretClearPercent = totalRays > 0 ? (clearCount / (float)totalRays) * 100f : 100f;
        }

        public void HideTurretLOS()
        {
            if (!IsShowingTurretLos) return;
            IsShowingTurretLos = false;
            for (int i = 0; i < _turretLosLines.Count; i++)
            {
                _turretLosLines[i].enabled = false;
            }
        }

        private void RefreshThrusterWarnings(ShipStatsReport report)
        {
            int thrusterCount = report != null ? report.BlockedThrusters.Count : 0;
            int bayCount = report != null ? report.BlockedCargoBays.Count : 0;
            int needed = thrusterCount + bayCount;

            while (_thrusterLines.Count < needed)
            {
                _thrusterLines.Add(CreateLine($"ExhaustWarning_{_thrusterLines.Count}", 0.08f));
            }

            for (int i = 0; i < _thrusterLines.Count; i++)
            {
                if (i < needed)
                {
                    ThrusterExhaustIssue issue = i < thrusterCount
                        ? report.BlockedThrusters[i]
                        : report.BlockedCargoBays[i - thrusterCount];
                    LineRenderer lr = _thrusterLines[i];
                    lr.enabled = true;
                    lr.startColor = exhaustBlockedColor;
                    lr.endColor = Color.red;
                    lr.SetPosition(0, issue.StartWorld);
                    lr.SetPosition(1, issue.BlockedWorld);
                }
                else
                {
                    _thrusterLines[i].enabled = false;
                }
            }

            RefreshEnhancerConnectionVisuals(report);
        }

        private void RefreshEnhancerConnectionVisuals(ShipStatsReport report)
        {
            if (shipGrid == null || report == null || report.WeaponLogistics == null)
            {
                for (int i = 0; i < _enhancerLinkLines.Count; i++) _enhancerLinkLines[i].enabled = false;
                for (int i = 0; i < _logisticsLinkLines.Count; i++) _logisticsLinkLines[i].enabled = false;
                for (int i = 0; i < _unconnectedEnhancerLines.Count; i++) _unconnectedEnhancerLines[i].enabled = false;
                for (int i = 0; i < _connectedEnhancerRings.Count; i++) _connectedEnhancerRings[i].enabled = false;
                return;
            }

            IReadOnlyList<PlacedBlockInstance> blocks = shipGrid.AllBlocks;
            float s = shipGrid.GridScale;
            WeaponLogisticsResult logistics = report.WeaponLogistics;

            // 1. Glowing connection beams between connected Upgrade Modules <-> Hubs <-> Host Weapons/Shields/Thrusters
            int linkCount = logistics.ActiveEnhancerLinks.Count;
            while (_enhancerLinkLines.Count < linkCount)
            {
                _enhancerLinkLines.Add(CreateLine($"EnhancerLink_{_enhancerLinkLines.Count}", 0.09f));
            }

            for (int i = 0; i < _enhancerLinkLines.Count; i++)
            {
                if (i < linkCount)
                {
                    MultistructureLink link = logistics.ActiveEnhancerLinks[i];
                    if (link.FromBlockIndex >= 0 && link.FromBlockIndex < blocks.Count
                        && link.ToBlockIndex >= 0 && link.ToBlockIndex < blocks.Count)
                    {
                        Vector3 a = GetBlockWorldCenter(blocks[link.FromBlockIndex], s);
                        Vector3 b = GetBlockWorldCenter(blocks[link.ToBlockIndex], s);
                        Color col = GetSystemLinkColor(link.SystemType);

                        LineRenderer lr = _enhancerLinkLines[i];
                        lr.enabled = true;
                        lr.startColor = col;
                        lr.endColor = col;
                        lr.SetPosition(0, a);
                        lr.SetPosition(1, b);
                    }
                    else
                    {
                        _enhancerLinkLines[i].enabled = false;
                    }
                }
                else
                {
                    _enhancerLinkLines[i].enabled = false;
                }
            }

            // 2. Status halos on every Enhancer / Hub block:
            //    - Connected: bright green/system-colored horizontal ring around the block
            //    - Unconnected: bold red-orange 3D diamond/frame around the block so it stands out immediately
            int connectedRingIdx = 0;
            int unconLineIdx = 0;

            for (int i = 0; i < blocks.Count; i++)
            {
                PlacedBlockInstance b = blocks[i];
                if (b == null || !WeaponLogisticsSolver.IsEnhancerOrHubBlock(b.Definition)) continue;

                Vector3 center = GetBlockWorldCenter(b, s);
                float r = 0.56f * s;
                bool isConnected = logistics.GetEnhancerHostCount(i) > 0;

                if (isConnected)
                {
                    while (_connectedEnhancerRings.Count <= connectedRingIdx)
                    {
                        var ring = CreateLine($"EnhancerConnectedRing_{_connectedEnhancerRings.Count}", 0.048f);
                        ring.positionCount = 5;
                        _connectedEnhancerRings.Add(ring);
                    }

                    Color col = Color.Lerp(GetSystemLinkColor(b.Definition.UpgradeTarget), new Color(0.25f, 1f, 0.55f, 1f), 0.35f);
                    LineRenderer lr = _connectedEnhancerRings[connectedRingIdx++];
                    lr.enabled = true;
                    lr.startColor = col;
                    lr.endColor = col;
                    float yTop = center.y + 0.54f * s;
                    lr.SetPosition(0, new Vector3(center.x - r, yTop, center.z - r));
                    lr.SetPosition(1, new Vector3(center.x + r, yTop, center.z - r));
                    lr.SetPosition(2, new Vector3(center.x + r, yTop, center.z + r));
                    lr.SetPosition(3, new Vector3(center.x - r, yTop, center.z + r));
                    lr.SetPosition(4, new Vector3(center.x - r, yTop, center.z - r));
                }
                else
                {
                    // Draw 2 intersecting red warning loops (XY + ZY) so unconnected enhancers are impossible to miss
                    while (_unconnectedEnhancerLines.Count < unconLineIdx + 2)
                    {
                        var warn = CreateLine($"EnhancerUnconnected_{_unconnectedEnhancerLines.Count}", 0.065f);
                        warn.positionCount = 5;
                        _unconnectedEnhancerLines.Add(warn);
                    }

                    Color warnCol = new Color(1f, 0.24f, 0.16f, 0.96f);

                    LineRenderer loopA = _unconnectedEnhancerLines[unconLineIdx++];
                    loopA.enabled = true;
                    loopA.startColor = warnCol;
                    loopA.endColor = warnCol;
                    loopA.SetPosition(0, center + new Vector3(-r, -r, 0f));
                    loopA.SetPosition(1, center + new Vector3( r, -r, 0f));
                    loopA.SetPosition(2, center + new Vector3( r,  r, 0f));
                    loopA.SetPosition(3, center + new Vector3(-r,  r, 0f));
                    loopA.SetPosition(4, center + new Vector3(-r, -r, 0f));

                    LineRenderer loopB = _unconnectedEnhancerLines[unconLineIdx++];
                    loopB.enabled = true;
                    loopB.startColor = warnCol;
                    loopB.endColor = warnCol;
                    loopB.SetPosition(0, center + new Vector3(0f, -r, -r));
                    loopB.SetPosition(1, center + new Vector3(0f, -r,  r));
                    loopB.SetPosition(2, center + new Vector3(0f,  r,  r));
                    loopB.SetPosition(3, center + new Vector3(0f,  r, -r));
                    loopB.SetPosition(4, center + new Vector3(0f, -r, -r));
                }
            }

            for (int i = connectedRingIdx; i < _connectedEnhancerRings.Count; i++)
                _connectedEnhancerRings[i].enabled = false;
            for (int i = unconLineIdx; i < _unconnectedEnhancerLines.Count; i++)
                _unconnectedEnhancerLines[i].enabled = false;

            // 3. Glowing Logistics Beams connecting Storage <-> Pipe/Conveyor <-> Consumer (Shells, Rockets, Reactor Fuel)
            int logLinkCount = logistics.ActiveLogisticsLinks.Count;
            while (_logisticsLinkLines.Count < logLinkCount)
            {
                _logisticsLinkLines.Add(CreateLine($"LogisticsLink_{_logisticsLinkLines.Count}", 0.11f));
            }

            for (int i = 0; i < _logisticsLinkLines.Count; i++)
            {
                if (i < logLinkCount)
                {
                    LogisticsLink link = logistics.ActiveLogisticsLinks[i];
                    if (link.FromBlockIndex >= 0 && link.FromBlockIndex < blocks.Count
                        && link.ToBlockIndex >= 0 && link.ToBlockIndex < blocks.Count)
                    {
                        Vector3 a = GetBlockWorldCenter(blocks[link.FromBlockIndex], s);
                        Vector3 b = GetBlockWorldCenter(blocks[link.ToBlockIndex], s);
                        Color col = GetLogisticsLinkColor(link.Kind);

                        LineRenderer lr = _logisticsLinkLines[i];
                        lr.enabled = true;
                        lr.startColor = col;
                        lr.endColor = col;
                        lr.SetPosition(0, a);
                        lr.SetPosition(1, b);
                    }
                    else
                    {
                        _logisticsLinkLines[i].enabled = false;
                    }
                }
                else
                {
                    _logisticsLinkLines[i].enabled = false;
                }
            }
        }

        private static Color GetLogisticsLinkColor(AmmoKind kind) => kind switch
        {
            AmmoKind.Shells => new Color(1.0f, 0.72f, 0.18f, 0.96f),   // Amber Gold
            AmmoKind.Rockets => new Color(1.0f, 0.30f, 0.22f, 0.96f),  // Crimson Orange
            AmmoKind.Fuel => new Color(0.68f, 1.0f, 0.20f, 0.96f),     // Lime Fusion Fuel
            AmmoKind.Cargo => new Color(0.18f, 0.90f, 0.96f, 0.96f),   // Bright Teal-Cyan Cargo
            _ => new Color(0.8f, 0.8f, 0.8f, 0.9f)
        };

        private static Vector3 GetBlockWorldCenter(PlacedBlockInstance b, float gridScale)
        {
            Vector3 sum = Vector3.zero;
            if (b.OccupiedCells != null && b.OccupiedCells.Length > 0)
            {
                for (int c = 0; c < b.OccupiedCells.Length; c++)
                    sum += GridMath.GridToWorld(b.OccupiedCells[c], gridScale);
                return sum / b.OccupiedCells.Length;
            }
            return GridMath.GridToWorld(b.Data.Position, gridScale);
        }

        private static Color GetSystemLinkColor(BlockUpgradeTarget target) => target switch
        {
            BlockUpgradeTarget.Weapon => new Color(0.22f, 0.88f, 1.0f, 0.95f),
            BlockUpgradeTarget.Shield => new Color(0.55f, 0.52f, 1.0f, 0.95f),
            BlockUpgradeTarget.Engine => new Color(1.0f, 0.68f, 0.18f, 0.95f),
            BlockUpgradeTarget.Reactor => new Color(0.20f, 0.98f, 0.72f, 0.95f),
            _ => new Color(0.35f, 1.0f, 0.55f, 0.95f)
        };

        private void BuildForwardDirectionGuide()
        {
            _forwardArrowShaft = CreateLine("ForwardGuideShaft", 0.18f);
            _forwardArrowShaft.positionCount = 2;

            _forwardArrowHead = CreateLine("ForwardGuideChevron", 0.20f);
            _forwardArrowHead.positionCount = 3;
        }

        public void RefreshForwardDirectionGuide()
        {
            if (shipGrid == null || _forwardArrowShaft == null || _forwardArrowHead == null) return;

            float s = shipGrid.GridScale;
            Vector3 fwd = shipGrid.ForwardDirection.normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            // Compute ship extents along the chosen forward direction so the arrow always sits cleanly in front of the bow
            Vector3 center = shipGrid.BlockCount > 0 ? shipGrid.CalculateCenterOfMass() : Vector3.zero;
            float maxFwdProj = 1.5f * s;
            float baseY = -0.45f * s;

            IReadOnlyList<PlacedBlockInstance> blocks = shipGrid.AllBlocks;
            for (int i = 0; i < blocks.Count; i++)
            {
                Vector3Int[] cells = blocks[i].OccupiedCells;
                for (int c = 0; c < cells.Length; c++)
                {
                    Vector3 wp = GridMath.GridToWorld(cells[c], s);
                    float proj = Vector3.Dot(wp - center, fwd);
                    if (proj > maxFwdProj) maxFwdProj = proj;
                    if (wp.y - 0.45f * s < baseY) baseY = wp.y - 0.45f * s;
                }
            }

            Vector3 start = new Vector3(center.x, baseY, center.z) + fwd * (maxFwdProj + 1.2f * s);
            float shaftLen = 3.2f * s;
            Vector3 tip = start + fwd * shaftLen;

            _forwardArrowShaft.enabled = true;
            _forwardArrowShaft.startColor = new Color(forwardGuideColor.r, forwardGuideColor.g, forwardGuideColor.b, 0.35f);
            _forwardArrowShaft.endColor = forwardGuideColor;
            _forwardArrowShaft.SetPosition(0, start);
            _forwardArrowShaft.SetPosition(1, tip);

            Vector3 leftWing = tip - fwd * (1.05f * s) - right * (0.95f * s);
            Vector3 rightWing = tip - fwd * (1.05f * s) + right * (0.95f * s);
            _forwardArrowHead.enabled = true;
            _forwardArrowHead.startColor = forwardGuideColor;
            _forwardArrowHead.endColor = forwardGuideColor;
            _forwardArrowHead.SetPosition(0, leftWing);
            _forwardArrowHead.SetPosition(1, tip);
            _forwardArrowHead.SetPosition(2, rightWing);
        }

        private void BuildMirrorPlane()
        {
            _mirrorPlaneQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _mirrorPlaneQuad.name = "SymmetryMirrorPlane";
            _mirrorPlaneQuad.transform.SetParent(transform, false);
            _mirrorPlaneQuad.layer = 2; // Ignore Raycast

            if (_mirrorPlaneQuad.TryGetComponent(out Collider col)) Destroy(col);

            var mr = _mirrorPlaneQuad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _planeMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _mirrorPlaneQuad.SetActive(false);
        }

        private void BuildTurretLosPool()
        {
            int count = elevationAngles.Length * azimuthSamples;
            for (int i = 0; i < count; i++)
            {
                LineRenderer lr = CreateLine($"TurretLOS_{i}", 0.035f);
                lr.enabled = false;
                _turretLosLines.Add(lr);
            }
        }

        private LineRenderer CreateLine(string objName, float width)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = _lineMat;
            lr.positionCount = 2;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        private static Material CreateMirrorPlaneMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = "MirrorPlaneRuntimeMat" };
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", 0f); // Double-sided
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            return mat;
        }
    }
}