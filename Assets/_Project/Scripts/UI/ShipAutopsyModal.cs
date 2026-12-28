using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.UI
{
    /// <summary>
    /// Post-battle / forensic 3D Ship Autopsy modal with an interactive rotating translucent
    /// 3D ship viewport, timeline scrubber (0.25x - 2x playback), incoming shot rays, volatile
    /// blast spheres, clickable key-event log, and one-click "Reinforce in Editor (Heatmap)" handoff.
    /// </summary>
    public class ShipAutopsyModal : MonoBehaviour
    {
        private const float ReferenceHeight = 900f;
        private const float UiScaleMultiplier = 1.15f;
        private const int StudioTexW = 540;
        private const int StudioTexH = 380;
        private const int ShotRayPoolSize = 28;
        private const int BlastSpherePoolSize = 6;
        private static readonly Vector3 StudioOrigin = new Vector3(0f, -6500f, 0f);

        private static ShipAutopsyModal s_Instance;
        public static bool IsOpen => s_Instance != null && s_Instance._isOpen;

        private bool _isOpen;
        private bool _heatmapMode;
        private bool _isPlaying;
        private float _playbackSpeed = 0.5f;
        private float _scrubTime;
        private float _lastAppliedScrubTime = -999f;
        private bool _lastAppliedHeatmapMode;

        private ShipAutopsyReport _activeReport;
        private Vector2 _shipListScroll;
        private Vector2 _eventLogScroll;

        // Off-scene 3D Autopsy Studio
        private RenderTexture _rt;
        private Camera _cam;
        private Transform _pivot;
        private Transform _modelRoot;
        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;
        private Mesh _liveMesh;
        private Vector3[] _scratchVerts;
        private Color32[] _scratchColors;
        private Material _holoMat;
        private Material _lineMat;
        private Material _blastMat;

        private readonly List<LineRenderer> _shotRays = new();
        private readonly List<GameObject> _blastSpheres = new();
        private Transform _autopsyTurretsContainer;
        private readonly List<(int blockIndex, GameObject go, Renderer[] renderers)> _autopsyTurrets = new();

        private float _yawDeg = 35f;
        private float _pitchDeg = 22f;
        private float _zoomMult = 1f;
        private float _baseCamDist = 20f;
        private bool _isDraggingViewport;
        private Vector2 _lastDragMousePos;

        // IMGUI styles
        private GUIStyle _panelStyle;
        private GUIStyle _subBoxStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _richLabel;
        private GUIStyle _smallLabel;
        private Texture2D _darkTex;
        private Texture2D _subTex;

        public static ShipAutopsyModal EnsureInstance()
        {
            if (s_Instance != null) return s_Instance;
            s_Instance = FindAnyObjectByType<ShipAutopsyModal>();
            if (s_Instance == null)
            {
                var go = new GameObject("[ShipAutopsyModal]");
                s_Instance = go.AddComponent<ShipAutopsyModal>();
            }
            return s_Instance;
        }

        private void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            s_Instance = this;
            BuildStudio();
        }

        private void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            if (_cam != null) _cam.targetTexture = null;
            if (_rt != null) { _rt.Release(); Destroy(_rt); }
            if (_liveMesh != null) Destroy(_liveMesh);
            if (_holoMat != null) Destroy(_holoMat);
            if (_lineMat != null) Destroy(_lineMat);
            if (_blastMat != null) Destroy(_blastMat);
            if (_darkTex != null) Destroy(_darkTex);
            if (_subTex != null) Destroy(_subTex);
        }

        public void Open(ShipAutopsyReport preferredReport = null)
        {
            _isOpen = true;
            _isPlaying = false;
            _heatmapMode = false;

            IReadOnlyList<ShipAutopsyReport> reports = ShipAutopsyRegistry.Reports;
            if (preferredReport != null)
            {
                SelectReport(preferredReport);
            }
            else if (_activeReport != null && ContainsReport(reports, _activeReport))
            {
                SelectReport(_activeReport);
            }
            else if (reports.Count > 0)
            {
                // Default to the first destroyed allied ship if any, else first allied ship, else first report
                ShipAutopsyReport pick = null;
                for (int i = 0; i < reports.Count; i++)
                {
                    if (reports[i].TeamId == 0 && reports[i].WasDestroyed) { pick = reports[i]; break; }
                }
                if (pick == null)
                {
                    for (int i = 0; i < reports.Count; i++)
                    {
                        if (reports[i].TeamId == 0) { pick = reports[i]; break; }
                    }
                }
                SelectReport(pick ?? reports[0]);
            }

            if (_cam != null) _cam.enabled = _activeReport != null;
        }

        public void Close()
        {
            _isOpen = false;
            _isPlaying = false;
            _isDraggingViewport = false;
            if (_cam != null) _cam.enabled = false;
        }

        private static bool ContainsReport(IReadOnlyList<ShipAutopsyReport> list, ShipAutopsyReport target)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] == target) return true;
            return false;
        }

        private void SelectReport(ShipAutopsyReport report)
        {
            _activeReport = report;
            _isPlaying = false;
            _zoomMult = 1f;
            _lastAppliedScrubTime = -999f;

            if (report == null || report.PristineVertices == null || report.PristineVertices.Length == 0)
            {
                if (_cam != null) _cam.enabled = false;
                return;
            }

            // Start scrubbed right at the end (showing final battle state) so player immediately sees the damage
            _scrubTime = report.Duration;

            if (_liveMesh != null) Destroy(_liveMesh);
            _liveMesh = new Mesh { name = $"AutopsyMesh_{report.ShipName}" };
            if (report.PristineVertices.Length > 65000) _liveMesh.indexFormat = IndexFormat.UInt32;

            _scratchVerts = new Vector3[report.PristineVertices.Length];
            _scratchColors = new Color32[report.PristineVertices.Length];
            System.Array.Copy(report.PristineVertices, _scratchVerts, _scratchVerts.Length);

            _liveMesh.vertices = _scratchVerts;
            _liveMesh.triangles = report.MergedTriangles;
            if (report.PristineNormals != null && report.PristineNormals.Length == _scratchVerts.Length)
                _liveMesh.normals = report.PristineNormals;
            _liveMesh.colors32 = _scratchColors;
            _liveMesh.RecalculateBounds();

            _meshFilter.sharedMesh = _liveMesh;
            _modelRoot.localPosition = -report.LocalBounds.center;

            RebuildAutopsyTurrets(report);

            float radius = Mathf.Max(2.5f, report.LocalBounds.extents.magnitude);
            _baseCamDist = radius * 3.1f;
            UpdateCameraDistance();

            if (_cam != null) _cam.enabled = true;
            ApplyScrubState(force: true);
        }

        private void Update()
        {
            if (!_isOpen) return;

            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                Close();
                return;
            }

            if (_activeReport == null) return;

            if (_isPlaying)
            {
                _scrubTime += Time.unscaledDeltaTime * _playbackSpeed;
                if (_scrubTime >= _activeReport.Duration)
                {
                    _scrubTime = _activeReport.Duration;
                    _isPlaying = false;
                }
            }

            if (!_isDraggingViewport && !_isPlaying)
            {
                _yawDeg = Mathf.Repeat(_yawDeg + 14f * Time.unscaledDeltaTime, 360f);
            }

            if (_pivot != null)
            {
                _pivot.localRotation = Quaternion.Euler(_pitchDeg, _yawDeg, 0f);
            }

            ApplyScrubState(force: false);
        }

        private void ApplyScrubState(bool force)
        {
            if (_activeReport == null || _liveMesh == null) return;
            if (!force && Mathf.Approximately(_scrubTime, _lastAppliedScrubTime) && _heatmapMode == _lastAppliedHeatmapMode)
                return;

            _lastAppliedScrubTime = _scrubTime;
            _lastAppliedHeatmapMode = _heatmapMode;

            ShipAutopsyReport rep = _activeReport;
            Vector3[] pristine = rep.PristineVertices;
            System.Array.Copy(pristine, _scratchVerts, pristine.Length);

            // Compute per-block damage accumulated up to _scrubTime
            int blockCount = rep.Blocks.Count;
            var blockDmgAtT = new Dictionary<int, float>(blockCount);

            if (!_heatmapMode)
            {
                for (int i = 0; i < rep.Events.Count; i++)
                {
                    AutopsyEvent ev = rep.Events[i];
                    if (ev.Time > _scrubTime) break;
                    if (ev.BlockIndex >= 0 && ev.Damage > 0f)
                    {
                        blockDmgAtT.TryGetValue(ev.BlockIndex, out float cur);
                        blockDmgAtT[ev.BlockIndex] = cur + ev.Damage;
                    }
                }
            }

            for (int i = 0; i < blockCount; i++)
            {
                AutopsyBlockMeta bm = rep.Blocks[i];
                if (bm.BakedVertexStart < 0 || bm.BakedVertexCount <= 0) continue;
                int end = Mathf.Min(_scratchVerts.Length, bm.BakedVertexStart + bm.BakedVertexCount);

                Color32 col;
                bool collapsed = false;

                if (_heatmapMode)
                {
                    // Heatmap mode: keep ALL blocks visible, colored by total cumulative battle damage!
                    float dmgFrac = bm.MaxHp > 0f ? Mathf.Clamp01(bm.TotalDamageTaken / bm.MaxHp) : 0f;
                    bool everDestroyed = bm.DestroyedAtTime >= 0f;
                    if (everDestroyed)
                    {
                        col = new Color(1.0f, 0.08f, 0.14f, 0.92f); // Vivid crimson for destroyed weak spots
                    }
                    else if (dmgFrac > 0.02f)
                    {
                        Color c = Color.Lerp(new Color(0.98f, 0.80f, 0.15f, 0.72f), new Color(1.0f, 0.24f, 0.08f, 0.90f), dmgFrac);
                        col = c;
                    }
                    else
                    {
                        col = bm.IsVitalSystem
                            ? new Color(0.22f, 0.85f, 0.95f, 0.42f)
                            : new Color(0.12f, 0.42f, 0.82f, 0.20f);
                    }
                }
                else
                {
                    // Timeline mode: collapse blocks destroyed at <= _scrubTime so you watch craters form!
                    bool destroyedByT = bm.DestroyedAtTime >= 0f && bm.DestroyedAtTime <= _scrubTime;
                    if (destroyedByT)
                    {
                        collapsed = true;
                        col = new Color32(0, 0, 0, 0);
                    }
                    else
                    {
                        blockDmgAtT.TryGetValue(bm.BlockIndex, out float dmgTaken);
                        float hpFrac = bm.MaxHp > 0f ? Mathf.Clamp01(1f - (dmgTaken / bm.MaxHp)) : 1f;
                        if (hpFrac >= 0.99f)
                        {
                            col = bm.IsVitalSystem
                                ? new Color(0.28f, 0.92f, 1.0f, 0.60f)
                                : new Color(0.14f, 0.56f, 0.98f, 0.32f);
                        }
                        else if (hpFrac > 0.5f)
                        {
                            float u = Mathf.InverseLerp(0.99f, 0.5f, hpFrac);
                            col = Color.Lerp(new Color(0.20f, 0.72f, 1.0f, 0.48f), new Color(1.0f, 0.72f, 0.12f, 0.78f), u);
                        }
                        else
                        {
                            float u = Mathf.InverseLerp(0.5f, 0f, hpFrac);
                            col = Color.Lerp(new Color(1.0f, 0.55f, 0.10f, 0.82f), new Color(1.0f, 0.12f, 0.10f, 0.96f), u);
                        }
                    }
                }

                for (int v = bm.BakedVertexStart; v < end; v++)
                {
                    if (collapsed) _scratchVerts[v] = Vector3.zero;
                    _scratchColors[v] = col;
                }
            }

            _liveMesh.vertices = _scratchVerts;
            _liveMesh.colors32 = _scratchColors;

            // Update 3D incoming shot rays, turret visibility, & volatile detonation spheres around _scrubTime
            UpdateAutopsyTurrets(rep);
            UpdateStudioEventVisuals(rep);
        }

        private void RebuildAutopsyTurrets(ShipAutopsyReport report)
        {
            for (int i = 0; i < _autopsyTurrets.Count; i++)
            {
                if (_autopsyTurrets[i].go != null) Destroy(_autopsyTurrets[i].go);
            }
            _autopsyTurrets.Clear();

            if (_autopsyTurretsContainer == null || report == null) return;

            Color intactCol = new Color(0.28f, 0.88f, 1.0f, 0.56f);
            for (int i = 0; i < report.Turrets.Count; i++)
            {
                AutopsyTurretMeta tm = report.Turrets[i];
                if (tm.Definition == null) continue;

                var tGo = new GameObject($"AutopsyTurret_{i}");
                tGo.transform.SetParent(_autopsyTurretsContainer, false);
                tGo.transform.localPosition = tm.LocalPosition;
                tGo.transform.localRotation = tm.LocalRotation;
                tGo.transform.localScale = tm.LocalScale;

                TurretMount.BuildWeaponVisual(
                    tGo.transform,
                    tm.Definition,
                    intactCol,
                    _holoMat,
                    out _, out _, out _,
                    applyPropertyBlocks: true
                );

                Renderer[] renderers = tGo.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    renderers[r].shadowCastingMode = ShadowCastingMode.Off;
                    renderers[r].receiveShadows = false;
                }

                _autopsyTurrets.Add((tm.BlockIndex, tGo, renderers));
            }
        }

        private void UpdateAutopsyTurrets(ShipAutopsyReport rep)
        {
            var mpb = new MaterialPropertyBlock();
            for (int i = 0; i < _autopsyTurrets.Count; i++)
            {
                var t = _autopsyTurrets[i];
                if (t.go == null) continue;

                rep.BlockByIndex.TryGetValue(t.blockIndex, out AutopsyBlockMeta bm);
                bool everDestroyed = bm != null && bm.DestroyedAtTime >= 0f;
                bool destroyedByT = everDestroyed && bm.DestroyedAtTime <= _scrubTime;

                if (_heatmapMode)
                {
                    t.go.SetActive(true);
                    Color c = everDestroyed
                        ? new Color(1.0f, 0.14f, 0.14f, 0.88f)
                        : new Color(0.24f, 0.82f, 1.0f, 0.42f);
                    mpb.SetColor("_BaseColor", c);
                    mpb.SetColor("_Color", c);
                    for (int r = 0; r < t.renderers.Length; r++)
                        t.renderers[r].SetPropertyBlock(mpb);
                }
                else
                {
                    t.go.SetActive(!destroyedByT);
                    if (!destroyedByT)
                    {
                        Color c = new Color(0.28f, 0.88f, 1.0f, 0.56f);
                        mpb.SetColor("_BaseColor", c);
                        mpb.SetColor("_Color", c);
                        for (int r = 0; r < t.renderers.Length; r++)
                            t.renderers[r].SetPropertyBlock(mpb);
                    }
                }
            }
        }

        private void UpdateStudioEventVisuals(ShipAutopsyReport rep)
        {
            int rayIdx = 0;
            int blastIdx = 0;

            float rayWindow = _heatmapMode ? rep.Duration : 1.75f;
            float blastWindow = _heatmapMode ? rep.Duration : 2.1f;
            float rayLen = Mathf.Clamp(rep.LocalBounds.extents.magnitude * 0.85f, 4f, 18f);

            for (int i = rep.Events.Count - 1; i >= 0; i--)
            {
                AutopsyEvent ev = rep.Events[i];
                if (!_heatmapMode && ev.Time > _scrubTime) continue;

                float age = _heatmapMode ? 0.35f : (_scrubTime - ev.Time);

                if (ev.Type == AutopsyEventType.VolatileDetonation)
                {
                    if (age <= blastWindow && blastIdx < _blastSpheres.Count)
                    {
                        float norm = _heatmapMode ? 0.65f : Mathf.Clamp01(age / blastWindow);
                        GameObject sphere = _blastSpheres[blastIdx++];
                        sphere.SetActive(true);
                        sphere.transform.localPosition = ev.LocalHitPos;
                        float r = Mathf.Max(1.2f, ev.BlastRadius) * Mathf.Lerp(0.45f, 1.15f, norm);
                        sphere.transform.localScale = Vector3.one * (r * 2f);
                    }
                }
                else if (ev.Type == AutopsyEventType.HullHit
                         || ev.Type == AutopsyEventType.Ricochet
                         || ev.Type == AutopsyEventType.InternalCrit
                         || ev.Type == AutopsyEventType.ShieldImpact)
                {
                    if (age <= rayWindow && rayIdx < _shotRays.Count && ev.LocalIncomingDir.sqrMagnitude > 0.001f)
                    {
                        float alpha = _heatmapMode ? 0.45f : Mathf.Clamp01(1f - age / rayWindow);
                        Color col = ev.Type switch
                        {
                            AutopsyEventType.ShieldImpact => new Color(0.22f, 0.88f, 1.0f, alpha * 0.7f),
                            AutopsyEventType.Ricochet => new Color(1.0f, 0.92f, 0.25f, alpha * 0.95f),
                            AutopsyEventType.InternalCrit => new Color(1.0f, 0.14f, 0.45f, alpha),
                            _ => new Color(1.0f, 0.46f, 0.14f, alpha * 0.92f)
                        };

                        LineRenderer lr = _shotRays[rayIdx++];
                        lr.enabled = true;
                        lr.startColor = new Color(col.r, col.g, col.b, col.a * 0.2f);
                        lr.endColor = col;
                        Vector3 dir = ev.LocalIncomingDir.normalized;
                        Vector3 startPos = ev.LocalHitPos - dir * rayLen;
                        lr.SetPosition(0, startPos);
                        lr.SetPosition(1, ev.LocalHitPos);
                    }
                }

                if (rayIdx >= _shotRays.Count && blastIdx >= _blastSpheres.Count)
                    break;
            }

            for (int i = rayIdx; i < _shotRays.Count; i++) _shotRays[i].enabled = false;
            for (int i = blastIdx; i < _blastSpheres.Count; i++) _blastSpheres[i].SetActive(false);
        }

        private void OnGUI()
        {
            if (!_isOpen) return;
            EnsureStyles();

            float scale = (Screen.height / ReferenceHeight) * UiScaleMultiplier;
            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

            float vw = Screen.width / scale;
            float vh = Screen.height / scale;

            // Dimmed backdrop
            Color prevCol = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.68f);
            GUI.DrawTexture(new Rect(0, 0, vw, vh), _darkTex);
            GUI.color = prevCol;

            float modalW = Mathf.Min(vw - 40f, 1080f);
            float modalH = Mathf.Min(vh - 40f, 640f);
            Rect modalRect = new Rect((vw - modalW) * 0.5f, (vh - modalH) * 0.5f, modalW, modalH);

            GUI.Box(modalRect, "", _panelStyle);
            GUILayout.BeginArea(new Rect(modalRect.x + 14f, modalRect.y + 10f, modalRect.width - 28f, modalRect.height - 20f));

            // Header bar
            GUILayout.BeginHorizontal();
            GUILayout.Label("<color=#7dd3fc><b>3D SHIP AUTOPSY & DAMAGE TIMELINE</b></color>  <size=11><color=#94a3b8>Drag 3D view to orbit • Scroll to zoom • Click any event to jump</color></size>", _headerStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close (Esc)", GUILayout.Width(96f), GUILayout.Height(26f)))
            {
                Close();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();

            // LEFT COLUMN: Ship Selector
            DrawShipSelectorColumn(210f, modalH - 68f);

            GUILayout.Space(8f);

            // CENTER COLUMN: 3D Autopsy Viewport + Timeline Scrubber
            float centerW = modalW - 28f - 210f - 290f - 16f;
            DrawCenterViewportColumn(centerW, modalH - 68f, modalRect);

            GUILayout.Space(8f);

            // RIGHT COLUMN: Forensic Summary & Clickable Key Events
            DrawForensicSummaryColumn(290f, modalH - 68f);

            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            GUI.matrix = prevMatrix;
        }

        private void DrawShipSelectorColumn(float width, float height)
        {
            GUILayout.BeginVertical(_subBoxStyle, GUILayout.Width(width), GUILayout.Height(height));
            GUILayout.Label("<color=#7dd3fc><b>BATTLE ROSTER</b></color>", _richLabel);
            GUILayout.Space(4f);

            _shipListScroll = GUILayout.BeginScrollView(_shipListScroll);
            IReadOnlyList<ShipAutopsyReport> reports = ShipAutopsyRegistry.Reports;

            if (reports.Count == 0)
            {
                GUILayout.Label("<color=#94a3b8>No ships recorded in this battle yet.</color>", _smallLabel);
            }
            else
            {
                GUILayout.Label("<color=#4ade80><b>ALLIED FLEET</b></color>", _smallLabel);
                DrawRosterGroup(reports, teamId: 0);
                GUILayout.Space(6f);
                GUILayout.Label("<color=#f87171><b>ENEMY FLEET</b></color>", _smallLabel);
                DrawRosterGroup(reports, teamId: 1);
            }

            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawRosterGroup(IReadOnlyList<ShipAutopsyReport> reports, int teamId)
        {
            for (int i = 0; i < reports.Count; i++)
            {
                ShipAutopsyReport r = reports[i];
                if (r.TeamId != teamId) continue;

                bool selected = r == _activeReport;
                Color prevBg = GUI.backgroundColor;
                if (selected) GUI.backgroundColor = new Color(0.24f, 0.72f, 1.0f);
                else if (r.WasDestroyed) GUI.backgroundColor = new Color(0.75f, 0.28f, 0.28f);

                string tag = r.WasDestroyed ? "LOST" : "OK";
                if (GUILayout.Button($"{r.ShipName} [{tag}]", GUILayout.Height(28f)))
                {
                    SelectReport(r);
                }
                GUI.backgroundColor = prevBg;
            }
        }

        private void DrawCenterViewportColumn(float width, float height, Rect modalRect)
        {
            GUILayout.BeginVertical(_subBoxStyle, GUILayout.Width(width), GUILayout.Height(height));

            if (_activeReport == null)
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label("<color=#94a3b8>Select a ship from the roster to inspect its 3D battle autopsy.</color>", _richLabel);
                GUILayout.FlexibleSpace();
                GUILayout.EndVertical();
                return;
            }

            // Mode Bar
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>{_activeReport.ShipName}</b> ({_activeReport.ShipClass})", _richLabel);
            GUILayout.FlexibleSpace();

            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = !_heatmapMode ? new Color(0.24f, 0.78f, 1f) : Color.gray;
            if (GUILayout.Button("Timeline", GUILayout.Width(76f), GUILayout.Height(22f)))
            {
                _heatmapMode = false;
                ApplyScrubState(force: true);
            }
            GUI.backgroundColor = _heatmapMode ? new Color(1f, 0.35f, 0.25f) : Color.gray;
            if (GUILayout.Button("Heatmap", GUILayout.Width(76f), GUILayout.Height(22f)))
            {
                _heatmapMode = true;
                _isPlaying = false;
                ApplyScrubState(force: true);
            }
            GUI.backgroundColor = prevBg;
            GUILayout.EndHorizontal();

            // 3D RenderTexture Viewport
            float viewH = height - 122f;
            Rect viewRect = GUILayoutUtility.GetRect(width - 14f, viewH, GUILayout.ExpandWidth(true));
            if (_rt != null)
            {
                GUI.DrawTexture(viewRect, _rt, ScaleMode.ScaleToFit, false);
            }

            // Handle orbit drag & scroll zoom inside 3D viewport
            Event e = Event.current;
            if (e != null)
            {
                if (e.type == EventType.MouseDown && e.button == 0 && viewRect.Contains(e.mousePosition))
                {
                    _isDraggingViewport = true;
                    _lastDragMousePos = e.mousePosition;
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag && _isDraggingViewport)
                {
                    Vector2 delta = e.mousePosition - _lastDragMousePos;
                    _lastDragMousePos = e.mousePosition;
                    _yawDeg -= delta.x * 0.65f;
                    _pitchDeg = Mathf.Clamp(_pitchDeg + delta.y * 0.45f, -70f, 75f);
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && e.button == 0 && _isDraggingViewport)
                {
                    _isDraggingViewport = false;
                    e.Use();
                }
                else if (e.type == EventType.ScrollWheel && viewRect.Contains(e.mousePosition))
                {
                    _zoomMult = Mathf.Clamp(_zoomMult + e.delta.y * 0.06f, 0.45f, 2.2f);
                    UpdateCameraDistance();
                    e.Use();
                }
            }

            // Legend
            GUILayout.Label("<size=10><color=#38bdf8>■ Shield</color>  <color=#facc15>■ Ricochet</color>  <color=#fb923c>■ Hull Hit</color>  <color=#f43f5e>■ Internal Crit</color>  <color=#ef4444>● Volatile Blast</color></size>", _smallLabel);

            // Timeline Scrubber & Playback Controls
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_isPlaying ? "Pause" : "Play", GUILayout.Width(58f), GUILayout.Height(24f)))
            {
                _heatmapMode = false;
                if (!_isPlaying && _scrubTime >= _activeReport.Duration - 0.05f)
                    _scrubTime = 0f;
                _isPlaying = !_isPlaying;
            }

            float newT = GUILayout.HorizontalSlider(_scrubTime, 0f, _activeReport.Duration);
            if (!Mathf.Approximately(newT, _scrubTime))
            {
                _scrubTime = newT;
                _heatmapMode = false;
                _isPlaying = false;
            }

            GUILayout.Label($"{FormatTime(_scrubTime)} / {FormatTime(_activeReport.Duration)}", GUILayout.Width(84f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Speed:", GUILayout.Width(46f));
            DrawSpeedButton(0.25f);
            DrawSpeedButton(0.5f);
            DrawSpeedButton(1.0f);
            DrawSpeedButton(2.0f);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Reset View", GUILayout.Width(82f), GUILayout.Height(22f)))
            {
                _yawDeg = 35f;
                _pitchDeg = 22f;
                _zoomMult = 1f;
                UpdateCameraDistance();
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private void DrawSpeedButton(float speed)
        {
            Color prev = GUI.backgroundColor;
            if (Mathf.Approximately(_playbackSpeed, speed))
                GUI.backgroundColor = new Color(0.25f, 0.78f, 1f);
            if (GUILayout.Button($"{speed:0.##}x", GUILayout.Width(46f), GUILayout.Height(22f)))
                _playbackSpeed = speed;
            GUI.backgroundColor = prev;
        }

        private void DrawForensicSummaryColumn(float width, float height)
        {
            GUILayout.BeginVertical(_subBoxStyle, GUILayout.Width(width), GUILayout.Height(height));

            if (_activeReport == null)
            {
                GUILayout.EndVertical();
                return;
            }

            ShipAutopsyReport r = _activeReport;
            string statusCol = r.WasDestroyed ? "#f87171" : "#4ade80";
            GUILayout.Label($"<color=#7dd3fc><b>FORENSIC BREAKDOWN</b></color>", _richLabel);
            GUILayout.Label($"Outcome: <color={statusCol}><b>{r.CauseOfDeath}</b></color>", _smallLabel);
            GUILayout.Label($"Shield Dmg: <b>{r.TotalShieldDamage:0}</b>  |  Hull Dmg: <b>{r.TotalHullDamage:0}</b>", _smallLabel);
            GUILayout.Label($"Hits: <b>{r.PenetratingHitCount}</b>  |  Ricochets: <color=#facc15><b>{r.RicochetCount}</b></color>  |  Crits: <color=#f43f5e><b>{r.InternalCritCount}</b></color>", _smallLabel);
            GUILayout.Label($"Volatile Blasts: <color=#fb923c><b>{r.VolatileDetonationCount}</b></color>  |  Blocks Lost: <b>{r.BlocksDestroyedCount}/{r.Blocks.Count}</b>", _smallLabel);

            if (r.DamageByWeapon.Count > 0)
            {
                GUILayout.Space(4f);
                GUILayout.Label("<color=#94a3b8><b>Damage By Enemy Weapon:</b></color>", _smallLabel);
                foreach (var kvp in r.DamageByWeapon)
                {
                    GUILayout.Label($"  • {kvp.Key}: <b>{kvp.Value:0}</b>", _smallLabel);
                }
            }

            GUILayout.Space(6f);
            GUILayout.Label("<color=#7dd3fc><b>KEY EVENTS (Click to Scrub)</b></color>", _smallLabel);

            _eventLogScroll = GUILayout.BeginScrollView(_eventLogScroll, GUILayout.ExpandHeight(true));
            int shown = 0;
            for (int i = 0; i < r.Events.Count; i++)
            {
                AutopsyEvent ev = r.Events[i];
                // Show critical milestones + major hits so the log stays readable
                bool isMilestone = ev.Type == AutopsyEventType.ShieldShattered
                                   || ev.Type == AutopsyEventType.InternalCrit
                                   || ev.Type == AutopsyEventType.VolatileDetonation
                                   || ev.Type == AutopsyEventType.BlockDestroyed
                                   || ev.Type == AutopsyEventType.SectionSevered
                                   || ev.Type == AutopsyEventType.ShipDestroyed;
                if (!isMilestone) continue;

                shown++;
                string colHex = ev.Type switch
                {
                    AutopsyEventType.ShieldShattered => "#38bdf8",
                    AutopsyEventType.InternalCrit => "#f43f5e",
                    AutopsyEventType.VolatileDetonation => "#fb923c",
                    AutopsyEventType.SectionSevered => "#facc15",
                    AutopsyEventType.ShipDestroyed => "#ef4444",
                    _ => "#e2e8f0"
                };

                if (GUILayout.Button($"<color=#94a3b8>[{FormatTime(ev.Time)}]</color> <color={colHex}>{ev.Summary}</color>", _smallLabel))
                {
                    _scrubTime = ev.Time;
                    _heatmapMode = false;
                    _isPlaying = false;
                    ApplyScrubState(force: true);
                }
            }

            if (shown == 0)
            {
                GUILayout.Label("<color=#94a3b8>No critical system failures recorded.</color>", _smallLabel);
            }
            GUILayout.EndScrollView();

            GUILayout.Space(6f);

            // One-click "Reinforce in Editor (Heatmap)" button!
            if (r.TeamId == 0 && !string.IsNullOrEmpty(r.BlueprintId))
            {
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.92f, 0.45f, 0.16f);
                if (GUILayout.Button("Reinforce in Editor (Heatmap)", GUILayout.Height(30f)))
                {
                    ShipAutopsyRegistry.PendingEditorHeatmapReport = r;
                    PlayerProfileManager.Instance.SaveProfileImmediate();
                    Close();
                    SceneManager.LoadScene("ShipEditorScene");
                }
                GUI.backgroundColor = prevBg;
            }

            GUILayout.EndVertical();
        }

        private void UpdateCameraDistance()
        {
            if (_cam == null) return;
            float dist = _baseCamDist * _zoomMult;
            _cam.transform.localPosition = new Vector3(0f, 0f, -dist);
            _cam.farClipPlane = Mathf.Max(250f, dist * 3.5f);
        }

        private void BuildStudio()
        {
            _rt = new RenderTexture(StudioTexW, StudioTexH, 16, RenderTextureFormat.ARGB32)
            {
                name = "ShipAutopsyRT",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear
            };
            _rt.Create();

            var studioGo = new GameObject("[ShipAutopsyStudio]");
            studioGo.transform.SetParent(transform, false);
            studioGo.transform.position = StudioOrigin;

            var camGo = new GameObject("AutopsyCamera");
            camGo.transform.SetParent(studioGo.transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.targetTexture = _rt;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.02f, 0.05f, 0.10f, 1f);
            _cam.fieldOfView = 35f;
            _cam.nearClipPlane = 0.3f;
            _cam.farClipPlane = 600f;
            _cam.depth = -60f;
            _cam.enabled = false;

            var pivotGo = new GameObject("AutopsyPivot");
            pivotGo.transform.SetParent(studioGo.transform, false);
            _pivot = pivotGo.transform;

            var modelGo = new GameObject("AutopsyModelRoot");
            modelGo.transform.SetParent(_pivot, false);
            _modelRoot = modelGo.transform;

            _meshFilter = modelGo.AddComponent<MeshFilter>();
            _meshRenderer = modelGo.AddComponent<MeshRenderer>();
            _holoMat = CreateTransparentMat("AutopsyHoloMat", Color.white, doubleSided: true);
            _meshRenderer.sharedMaterial = _holoMat;
            _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _meshRenderer.receiveShadows = false;

            var turretsGo = new GameObject("AutopsyTurrets");
            turretsGo.transform.SetParent(_modelRoot, false);
            _autopsyTurretsContainer = turretsGo.transform;

            _lineMat = new Material(Shader.Find("Sprites/Default"));
            for (int i = 0; i < ShotRayPoolSize; i++)
            {
                var rayGo = new GameObject($"ShotRay_{i}");
                rayGo.transform.SetParent(_modelRoot, false);
                var lr = rayGo.AddComponent<LineRenderer>();
                lr.sharedMaterial = _lineMat;
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.startWidth = 0.08f;
                lr.endWidth = 0.18f;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.enabled = false;
                _shotRays.Add(lr);
            }

            _blastMat = CreateTransparentMat("AutopsyBlastMat", new Color(1.0f, 0.34f, 0.08f, 0.32f), doubleSided: true);
            for (int i = 0; i < BlastSpherePoolSize; i++)
            {
                var sp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sp.name = $"BlastSphere_{i}";
                Destroy(sp.GetComponent<Collider>());
                sp.transform.SetParent(_modelRoot, false);
                var mr = sp.GetComponent<MeshRenderer>();
                mr.sharedMaterial = _blastMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                sp.SetActive(false);
                _blastSpheres.Add(sp);
            }
        }

        private static Material CreateTransparentMat(string matName, Color tint, bool doubleSided)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = matName };
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_ColorMode", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", (float)(doubleSided ? CullMode.Off : CullMode.Back));
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor("_BaseColor", tint);
            mat.SetColor("_Color", tint);
            return mat;
        }

        private static string FormatTime(float seconds)
        {
            int m = Mathf.FloorToInt(seconds / 60f);
            int s = Mathf.FloorToInt(seconds % 60f);
            return $"{m:00}:{s:00}";
        }

        private void EnsureStyles()
        {
            if (_panelStyle != null) return;
            _darkTex = MakeTex(new Color(0.05f, 0.08f, 0.13f, 0.96f));
            _subTex = MakeTex(new Color(0.08f, 0.12f, 0.19f, 0.92f));

            _panelStyle = new GUIStyle(GUI.skin.box) { normal = { background = _darkTex } };
            _subBoxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _subTex },
                padding = new RectOffset(8, 8, 6, 6)
            };
            _headerStyle = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 14 };
            _richLabel = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 12 };
            _smallLabel = new GUIStyle(GUI.skin.label)
            {
                richText = true,
                fontSize = 11,
                wordWrap = true,
                alignment = TextAnchor.MiddleLeft
            };
        }

        private static Texture2D MakeTex(Color col)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, col);
            t.Apply();
            return t;
        }
    }
}
