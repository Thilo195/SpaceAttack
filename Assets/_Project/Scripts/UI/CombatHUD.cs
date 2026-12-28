using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.AI;
using VoxelStarship.Combat;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.UI
{
    public class CombatHUD : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera rtsCamera;
        [SerializeField] private RTSFleetController fleetController;
        [SerializeField] private CombatArenaBootstrap arenaBootstrap;
        [SerializeField] private ShipCompiler shipCompiler;
        [SerializeField] private SkirmishManager skirmishManager;

        [Header("UI Scaling")]
        [SerializeField] private float referenceHeight = 900f;
        [Range(0.75f, 2.5f)]
        [SerializeField] private float uiScaleMultiplier = 1.15f;

        private static readonly List<Rect> ActivePanelRects = new();
        private static float _activeGuiScale = 1f;

        private Texture2D _whiteTex;
        private Texture2D _panelBgTex;
        private GUIStyle _panelStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _richLabel;

        private bool _showSpawnDrawer;
        private ShipDamageHoloViewer _holoViewer;
        private bool _isDraggingHolo;
        private Vector2 _lastHoloMousePos;
        private LocalBlueprintRepository _repo;
        private readonly List<ShipBlueprint> _playerBlueprints = new();
        private readonly List<ShipBlueprint> _enemyBlueprints = new();
        private Vector2 _spawnDrawerScroll;
        private int _manualSpawnCounter;

        public static bool IsPointerOverUI(Vector2 mouseScreenPos)
        {
            if (ShipAutopsyModal.IsOpen) return true;

            float invScale = _activeGuiScale > 0.001f ? 1f / _activeGuiScale : 1f;
            Vector2 guiPos = new Vector2(
                mouseScreenPos.x * invScale,
                (Screen.height - mouseScreenPos.y) * invScale
            );

            for (int i = 0; i < ActivePanelRects.Count; i++)
            {
                if (ActivePanelRects[i].Contains(guiPos)) return true;
            }
            return false;
        }

        private void Awake()
        {
            if (rtsCamera == null) rtsCamera = Camera.main;
            if (fleetController == null) fleetController = FindAnyObjectByType<RTSFleetController>();
            if (arenaBootstrap == null) arenaBootstrap = FindAnyObjectByType<CombatArenaBootstrap>();
            if (shipCompiler == null) shipCompiler = FindAnyObjectByType<ShipCompiler>();
            if (skirmishManager == null) skirmishManager = FindAnyObjectByType<SkirmishManager>();

            _holoViewer = FindAnyObjectByType<ShipDamageHoloViewer>() ?? gameObject.AddComponent<ShipDamageHoloViewer>();
            _repo = new LocalBlueprintRepository();
        }

        private async void Start()
        {
            await RefreshSpawnableBlueprintsAsync();
        }

        private async System.Threading.Tasks.Task RefreshSpawnableBlueprintsAsync()
        {
            if (_repo == null) _repo = new LocalBlueprintRepository();

            List<ShipBlueprint> saved = await _repo.GetPlayerBlueprintsAsync();
            _playerBlueprints.Clear();
            if (saved != null) _playerBlueprints.AddRange(saved);

            List<ShipBlueprint> enemies = await _repo.GetEnemyFleetsAsync();
            _enemyBlueprints.Clear();
            if (enemies != null) _enemyBlueprints.AddRange(enemies);
        }

        private void OnDestroy()
        {
            if (_whiteTex != null) Destroy(_whiteTex);
            if (_panelBgTex != null) Destroy(_panelBgTex);
        }

        private void EnsureStyles()
        {
            if (_panelStyle != null) return;

            _whiteTex = MakeSolidTex(Color.white);
            _panelBgTex = MakeSolidTex(new Color(0.07f, 0.10f, 0.15f, 0.88f));

            _panelStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _panelBgTex, textColor = Color.white },
                padding = new RectOffset(10, 10, 8, 8)
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                fontSize = 14,
                richText = true
            };

            _richLabel = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                richText = true,
                wordWrap = true
            };
        }

        private void OnGUI()
        {
            if (fleetController == null || rtsCamera == null) return;
            EnsureStyles();

            // 1. Raw-pixel overlays (World-anchored Ship Bars & Marquee Selection Box)
            DrawShipStatusBars();
            DrawMarqueeBox();

            // 2. Resolution-scaled HUD panels
            _activeGuiScale = Mathf.Clamp((Screen.height / Mathf.Max(360f, referenceHeight)) * uiScaleMultiplier, 0.75f, 3.5f);
            float vWidth = Screen.width / _activeGuiScale;
            float vHeight = Screen.height / _activeGuiScale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(_activeGuiScale, _activeGuiScale, 1f));

            ActivePanelRects.Clear();
            DrawTopInfoBar(vWidth);
            DrawBottomCommandBar(vWidth, vHeight);

            if (_showSpawnDrawer)
            {
                DrawSpawnDrawer();
            }

            if (fleetController.IsAttackDragging)
            {
                DrawAttackDragReadout(vWidth, vHeight);
            }

            DrawSelectedShipDamageHologram(vWidth, vHeight);

            GUI.matrix = prevMatrix;
        }

        private void DrawShipStatusBars()
        {
            float barWidth = 64f * Mathf.Clamp(Screen.height / 900f, 0.9f, 2f);
            float barHeight = 5f * Mathf.Clamp(Screen.height / 900f, 0.9f, 2f);

            for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
            {
                CombatUnit unit = CombatUnit.AllUnits[i];
                if (unit == null || !unit.IsAlive || unit.Stats == null) continue;

                Vector3 worldTop = unit.transform.position + Vector3.up * (unit.Stats.BoundingRadius + 1.4f);
                Vector3 sp = rtsCamera.WorldToScreenPoint(worldTop);
                if (sp.z <= 0f) continue;

                float guiX = sp.x - barWidth * 0.5f;
                float guiY = (Screen.height - sp.y) - 18f;

                // Shield Bar (if ship has shields)
                if (unit.Stats.MaxShield > 0f)
                {
                    DrawMiniBar(new Rect(guiX, guiY, barWidth, barHeight), unit.Stats.ShieldNormalized, new Color(0.25f, 0.78f, 1f));
                    guiY += barHeight + 2f;
                }

                // Hull Bar
                Color hullCol = unit.IsPlayerUnit ? new Color(0.25f, 0.92f, 0.45f) : new Color(0.95f, 0.30f, 0.28f);
                DrawMiniBar(new Rect(guiX, guiY, barWidth, barHeight), unit.Stats.HullNormalized, hullCol);
                guiY += barHeight + 2f;

                // Ammo Bar (if ship carries ammo)
                if (unit.Stats.MaxAmmo > 0f)
                {
                    DrawMiniBar(new Rect(guiX, guiY, barWidth, barHeight * 0.75f), unit.Stats.AmmoNormalized, new Color(0.95f, 0.72f, 0.20f));
                }
            }
        }

        private void DrawMiniBar(Rect rect, float fill, Color fillColor)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.65f);
            GUI.DrawTexture(rect, _whiteTex);

            GUI.color = fillColor;
            Rect fillRect = new Rect(rect.x + 1f, rect.y + 1f, Mathf.Max(0f, (rect.width - 2f) * Mathf.Clamp01(fill)), Mathf.Max(1f, rect.height - 2f));
            GUI.DrawTexture(fillRect, _whiteTex);
            GUI.color = prev;
        }

        private void DrawMarqueeBox()
        {
            if (!fleetController.IsMarqueeActive) return;

            Rect r = fleetController.MarqueeScreenRect;
            // Convert Screen coordinates (bottom-left origin) to IMGUI (top-left origin)
            Rect guiRect = new Rect(r.xMin, Screen.height - r.yMax, r.width, r.height);

            Color prev = GUI.color;
            GUI.color = new Color(0.25f, 0.78f, 1f, 0.16f);
            GUI.DrawTexture(guiRect, _whiteTex);

            // Crisp 2px border
            GUI.color = new Color(0.35f, 0.90f, 1f, 0.85f);
            float t = 2f;
            GUI.DrawTexture(new Rect(guiRect.xMin, guiRect.yMin, guiRect.width, t), _whiteTex);
            GUI.DrawTexture(new Rect(guiRect.xMin, guiRect.yMax - t, guiRect.width, t), _whiteTex);
            GUI.DrawTexture(new Rect(guiRect.xMin, guiRect.yMin, t, guiRect.height), _whiteTex);
            GUI.DrawTexture(new Rect(guiRect.xMax - t, guiRect.yMin, t, guiRect.height), _whiteTex);
            GUI.color = prev;
        }

        private void DrawTopInfoBar(float vWidth)
        {
            Rect rect = new Rect(10f, 10f, vWidth - 20f, 44f);
            ActivePanelRects.Add(rect);

            GUILayout.BeginArea(rect, _panelStyle);
            GUILayout.BeginHorizontal();

            GUILayout.Label("<color=#7dd3fc><b>COMBAT ARENA</b></color>  |  LMB: Select  |  RMB: Move  |  <b>RMB Enemy:</b> Attack (Turn & Fire)  |  <b>RMB Drag Enemy:</b> Standoff Pos/Angle  |  F: Focus", _richLabel);
            GUILayout.FlexibleSpace();

            Color prevRangeBg = GUI.backgroundColor;
            if (RTSFleetController.ShowWeaponRanges) GUI.backgroundColor = new Color(0.22f, 0.86f, 1f);
            if (GUILayout.Button(RTSFleetController.ShowWeaponRanges ? "Ranges: ON (R)" : "Ranges (R)", GUILayout.Width(112), GUILayout.Height(26)))
            {
                RTSFleetController.ShowWeaponRanges = !RTSFleetController.ShowWeaponRanges;
            }
            GUI.backgroundColor = prevRangeBg;

            GUILayout.Space(6);

            Color prevAutopsyBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.92f, 0.45f, 0.22f);
            if (GUILayout.Button("3D Autopsy", GUILayout.Width(96), GUILayout.Height(26)))
            {
                ShipAutopsyReport pref = null;
                if (fleetController != null && fleetController.SelectedUnits.Count == 1 && fleetController.SelectedUnits[0]?.Compiled?.VoxelDamageGrid != null)
                    pref = fleetController.SelectedUnits[0].Compiled.VoxelDamageGrid.AutopsyReport;
                ShipAutopsyModal.EnsureInstance().Open(pref);
            }
            GUI.backgroundColor = prevAutopsyBg;

            GUILayout.Space(6);

            if (GUILayout.Button(_showSpawnDrawer ? "Close Spawner" : "+ Spawn Ship", GUILayout.Width(118), GUILayout.Height(26)))
            {
                _showSpawnDrawer = !_showSpawnDrawer;
                if (_showSpawnDrawer) _ = RefreshSpawnableBlueprintsAsync();
            }

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawSelectedShipDamageHologram(float vWidth, float vHeight)
        {
            if (_holoViewer == null || fleetController == null) return;

            IReadOnlyList<CombatUnit> sel = fleetController.SelectedUnits;
            CombatUnit focusUnit = (sel.Count == 1 && sel[0] != null && sel[0].IsAlive) ? sel[0] : null;
            _holoViewer.SetTargetUnit(focusUnit);

            if (focusUnit == null || !_holoViewer.HasValidTarget || _holoViewer.OutputTexture == null)
            {
                _isDraggingHolo = false;
                return;
            }

            ShipVoxelDamageGrid grid = focusUnit.Compiled.VoxelDamageGrid;
            float w = 232f;
            float h = 266f;
            Rect panelRect = new Rect(vWidth - w - 10f, vHeight - 128f - h, w, h);
            ActivePanelRects.Add(panelRect);

            GUILayout.BeginArea(panelRect, _panelStyle);

            int intactPct = Mathf.RoundToInt(grid.StructuralIntegrityFraction * 100f);
            string pctCol = intactPct >= 75 ? "#38bdf8" : (intactPct >= 45 ? "#fbbf24" : "#f87171");
            GUILayout.Label($"<color=#7dd3fc><b>3D HULL SCANNER</b></color>  <color={pctCol}><b>{intactPct}%</b></color>", _headerStyle);

            Rect texRect = GUILayoutUtility.GetRect(210f, 198f, GUILayout.ExpandWidth(true));
            GUI.DrawTexture(texRect, _holoViewer.OutputTexture, ScaleMode.ScaleToFit, alphaBlend: false);

            // Allow LMB drag inside the 3D hologram viewport to spin and inspect any angle
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && texRect.Contains(e.mousePosition))
            {
                _isDraggingHolo = true;
                _lastHoloMousePos = e.mousePosition;
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _isDraggingHolo)
            {
                Vector2 delta = e.mousePosition - _lastHoloMousePos;
                _lastHoloMousePos = e.mousePosition;
                _holoViewer.DragRotate(delta);
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _isDraggingHolo)
            {
                _isDraggingHolo = false;
                e.Use();
            }

            GUILayout.Label(
                $"<size=11><color=#38bdf8>Blue</color>:OK  <color=#fbbf24>Amber</color>:Dmg  <color=#f87171>Red</color>:Crit  |  Lost: <b>{grid.DestroyedBlockCount}</b></size>",
                _richLabel
            );

            GUILayout.EndArea();
        }

        private void DrawAttackDragReadout(float vWidth, float vHeight)
        {
            CombatUnit target = fleetController.AttackDragTarget;
            if (target == null || target.Stats == null) return;

            float dist = fleetController.AttackDragDistance;
            float bearing = fleetController.AttackDragRelativeBearingDeg;
            float elev = fleetController.AttackDragVerticalOffset;
            float facing = fleetController.AttackDragFacingOffsetDeg;

            string sideTag = Mathf.Abs(bearing) <= 35f ? "Front"
                           : Mathf.Abs(bearing) >= 145f ? "Rear"
                           : (bearing > 0f ? "Starboard" : "Port");

            string facingTag = (facing <= 22f || facing >= 338f) ? "Bow-On"
                             : (facing >= 68f && facing <= 112f) ? "Port Broadside"
                             : (facing >= 248f && facing <= 292f) ? "Stbd Broadside"
                             : (facing >= 158f && facing <= 202f) ? "Stern-On"
                             : $"{facing:0}° Angled";

            float w = 390f;
            float h = 84f;
            Rect box = new Rect((vWidth - w) * 0.5f, 62f, w, h);

            GUILayout.BeginArea(box, _panelStyle);
            GUILayout.Label($"<color=#fb923c><b>TACTICAL ATTACK: {target.Stats.ShipName}</b></color>", _headerStyle);
            GUILayout.Label($"Dist: <b>{dist:0}m</b>  |  Orbit: <b>{bearing:+0;-0;0}° ({sideTag})</b>  |  Elev: <b>{elev:+0;-0;0}m</b>  |  Face: <b>{facing:0}° ({facingTag})</b>", _richLabel);
            GUILayout.Label("<size=11><color=#94a3b8>Drag: Distance & Angle  |  Hold Shift: Above/Below  |  Scroll or Q/E: Rotate Ship 360°</color></size>", _richLabel);
            GUILayout.EndArea();
        }

        private void DrawSpawnDrawer()
        {
            Rect rect = new Rect(10f, 62f, 320f, 300f);
            ActivePanelRects.Add(rect);

            GUILayout.BeginArea(rect, _panelStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("<color=#7dd3fc>SPAWN SHIP MODELS</color>", _headerStyle);
            if (GUILayout.Button("Refresh", GUILayout.Width(64), GUILayout.Height(22)))
            {
                _ = RefreshSpawnableBlueprintsAsync();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(4);

            _spawnDrawerScroll = GUILayout.BeginScrollView(_spawnDrawerScroll);

            GUILayout.Label("<color=#4ade80><b>Your Saved Blueprints</b></color>", _richLabel);
            if (_playerBlueprints.Count == 0)
            {
                GUILayout.Label("<size=11><color=#94a3b8>No saved player blueprints found.\nBuild & save a ship in ShipEditorScene.</color></size>", _richLabel);
            }
            else
            {
                for (int i = 0; i < _playerBlueprints.Count; i++)
                {
                    DrawBlueprintSpawnRow(_playerBlueprints[i]);
                }
            }

            if (_enemyBlueprints.Count > 0)
            {
                GUILayout.Space(8);
                GUILayout.Label("<color=#f87171><b>AI Fleet Templates</b></color>", _richLabel);
                for (int i = 0; i < _enemyBlueprints.Count; i++)
                {
                    DrawBlueprintSpawnRow(_enemyBlueprints[i]);
                }
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawBlueprintSpawnRow(ShipBlueprint bp)
        {
            if (bp == null) return;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"+ Ally: {bp.ShipName}", GUILayout.Height(26)))
            {
                SpawnManualShip(bp, teamId: 0);
            }
            if (GUILayout.Button("Enemy", GUILayout.Width(64), GUILayout.Height(26)))
            {
                SpawnManualShip(bp, teamId: 1);
            }
            GUILayout.EndHorizontal();
        }

        private void SpawnManualShip(ShipBlueprint bp, int teamId)
        {
            if (bp == null) return;
            if (shipCompiler == null) shipCompiler = FindAnyObjectByType<ShipCompiler>();
            if (shipCompiler == null)
            {
                Debug.LogError("[CombatHUD] ShipCompiler not found in scene; cannot spawn ship.");
                return;
            }

            bool isAI = teamId != 0;
            Vector3 spawnPos = isAI
                ? new Vector3(Random.Range(-32f, 32f), Random.Range(-4f, 4f), Random.Range(55f, 95f))
                : new Vector3(Random.Range(-24f, 24f), Random.Range(-3f, 3f), Random.Range(-95f, -55f));
            Quaternion spawnRot = isAI ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;

            CompiledShip compiled = shipCompiler.CompileShip(bp, spawnPos, spawnRot, teamId);
            if (compiled == null) return;

            _manualSpawnCounter++;
            compiled.gameObject.name = $"{(isAI ? "Enemy" : "Player")}_{bp.ShipName}_{_manualSpawnCounter}";

            var unit = compiled.GetComponent<CombatUnit>() ?? compiled.gameObject.AddComponent<CombatUnit>();
            if (isAI)
            {
                var ai = compiled.GetComponent<AIShipController>() ?? compiled.gameObject.AddComponent<AIShipController>();
                ai.InitializeFromCompiledShip();
            }
            else
            {
                if (compiled.GetComponent<StanceAutopilot>() == null)
                    compiled.gameObject.AddComponent<StanceAutopilot>();
                fleetController?.AddToSelection(unit);
            }

            skirmishManager?.RegisterSpawnedUnit(unit, isAI);
        }

        private void DrawBottomCommandBar(float vWidth, float vHeight)
        {
            float height = 108f;
            Rect rect = new Rect(10f, vHeight - height - 10f, vWidth - 20f, height);
            ActivePanelRects.Add(rect);

            GUILayout.BeginArea(rect, _panelStyle);
            GUILayout.BeginHorizontal();

            // Left: Selection Info
            GUILayout.BeginVertical(GUILayout.Width(390));
            IReadOnlyList<CombatUnit> sel = fleetController.SelectedUnits;

            if (sel.Count == 0)
            {
                GUILayout.Label("<color=#94a3b8>NO SHIPS SELECTED</color>", _headerStyle);
                GUILayout.Label("Left-click or drag a box around allied ships to issue fleet orders.", _richLabel);
            }
            else if (sel.Count == 1)
            {
                CombatUnit u = sel[0];
                ShipStats s = u.Stats;
                string empTag = s.IsEmpDisrupted ? " <color=#38bdf8>[EMP DISRUPTED]</color>" : "";
                GUILayout.Label($"<color=#4ade80>{s.ShipName}</color> [{s.ShipClass}]{empTag}", _headerStyle);
                GUILayout.Label($"Hull: <b>{s.CurrentHull:0}/{s.MaxHull:0}</b>  |  Shield: <b>{s.CurrentShield:0}/{s.MaxShield:0}</b>", _richLabel);
                if (RTSFleetController.ShowWeaponRanges)
                {
                    GUILayout.Label(BuildWeaponRangeLegend(u), _richLabel);
                }
                else
                {
                    string wepStatus = BuildWeaponStatusSummary(u);
                    GUILayout.Label($"Power: <b>{s.CurrentPower:0}/{s.MaxPower:0}</b>  |  Ammo: <b>{s.CurrentAmmo:0}/{s.MaxAmmo:0}</b>  |  {wepStatus}", _richLabel);
                }
            }
            else
            {
                GUILayout.Label($"<color=#4ade80>FLEET GROUP ({sel.Count} SHIPS)</color>", _headerStyle);
                float totalHull = 0f, maxHull = 0f;
                for (int i = 0; i < sel.Count; i++)
                {
                    totalHull += sel[i].Stats.CurrentHull;
                    maxHull += sel[i].Stats.MaxHull;
                }
                GUILayout.Label($"Combined Hull Integrity: <b>{(maxHull > 0 ? (totalHull / maxHull) * 100f : 0):0}%</b>", _richLabel);
                GUILayout.Label("Press <b>Ctrl + 1-9</b> to save this squad to a control group.", _richLabel);
            }
            GUILayout.EndVertical();

            GUILayout.Space(14);

            // Middle: Combat Stances & Stop
            GUILayout.BeginVertical(GUILayout.Width(350));
            GUILayout.Label("<color=#7dd3fc>COMBAT STANCE & ORDERS</color>", _headerStyle);
            GUILayout.BeginHorizontal();
            GUI.enabled = sel.Count > 0;

            CombatStance activeStance = sel.Count > 0 ? sel[0].Stance : CombatStance.EngagePursue;
            DrawStanceButton("Hold Pos", CombatStance.HoldPosition, activeStance);
            DrawStanceButton("Engage", CombatStance.EngagePursue, activeStance);
            DrawStanceButton("Keep Range", CombatStance.MaintainOptimalRange, activeStance);

            if (GUILayout.Button("Stop (H)", GUILayout.Height(30), GUILayout.Width(74)))
            {
                fleetController.StopSelectedUnits();
            }

            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Formation (V):", GUILayout.Width(96));
            DrawFormationButton("Line", FleetFormation.Line);
            DrawFormationButton("Spearhead", FleetFormation.Spearhead);
            DrawFormationButton("Box", FleetFormation.Box);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.FlexibleSpace();

            // Right: Control Groups (1-9)
            GUILayout.BeginVertical(GUILayout.Width(285));
            GUILayout.Label("<color=#7dd3fc>CONTROL GROUPS (Ctrl+1-9)</color>", _headerStyle);
            GUILayout.BeginHorizontal();
            for (int g = 1; g <= 9; g++)
            {
                int count = fleetController.GetControlGroupCount(g);
                Color prev = GUI.backgroundColor;
                if (count > 0) GUI.backgroundColor = new Color(0.25f, 0.75f, 1f);

                string label = count > 0 ? $"{g}\n({count})" : $"{g}";
                if (GUILayout.Button(label, GUILayout.Width(28), GUILayout.Height(36)))
                {
                    fleetController.SelectControlGroup(g);
                }
                GUI.backgroundColor = prev;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
        private void DrawFormationButton(string label, FleetFormation formation)
        {
            Color prev = GUI.backgroundColor;
            if (fleetController.ActiveFormation == formation)
                GUI.backgroundColor = new Color(0.25f, 0.78f, 1f);

            if (GUILayout.Button(label, GUILayout.Height(24)))
            {
                fleetController.SetFormation(formation);
            }
            GUI.backgroundColor = prev;
        }
        private void DrawStanceButton(string label, CombatStance stance, CombatStance current)
        {
            Color prev = GUI.backgroundColor;
            if (fleetController.SelectedUnits.Count > 0 && current == stance)
                GUI.backgroundColor = new Color(0.30f, 0.88f, 0.55f);

            if (GUILayout.Button(label, GUILayout.Height(30)))
            {
                fleetController.SetSelectedStance(stance);
            }
            GUI.backgroundColor = prev;
        }

        private static string BuildWeaponStatusSummary(CombatUnit unit)
        {
            if (unit == null || unit.TurretControllers.Count == 0)
                return "<color=#94a3b8>Guns: None</color>";

            int total = unit.TurretControllers.Count;
            int active = 0;
            string sampleReason = null;
            for (int i = 0; i < total; i++)
            {
                TurretController tc = unit.TurretControllers[i];
                if (tc == null) continue;
                if (tc.StatusReason == "FIRING" || tc.StatusReason == "RELOAD")
                    active++;
                else if (sampleReason == null)
                    sampleReason = tc.StatusReason;
            }

            if (active > 0)
                return $"<color=#4ade80>Guns: {active}/{total} Firing</color>";
            return $"<color=#fbbf24>Guns: {sampleReason ?? "IDLE"}</color>";
        }

        private static string BuildWeaponRangeLegend(CombatUnit unit)
        {
            if (unit == null || unit.TurretControllers.Count == 0)
                return "<color=#94a3b8>No active weapons installed.</color>";

            float art = 0f, ion = 0f, mis = 0f, flak = 0f, las = 0f;
            for (int i = 0; i < unit.TurretControllers.Count; i++)
            {
                TurretController tc = unit.TurretControllers[i];
                if (tc == null || tc.Weapon == null) continue;
                var mount = tc.GetComponent<TurretMount>();
                if (mount != null && mount.PowerEfficiency <= 0.01f) continue;

                switch (tc.Weapon.Archetype)
                {
                    case WeaponArchetype.HeavyArtillery: art = Mathf.Max(art, tc.Weapon.Range); break;
                    case WeaponArchetype.IonEmpCannon: ion = Mathf.Max(ion, tc.Weapon.Range); break;
                    case WeaponArchetype.MissileTorpedo: mis = Mathf.Max(mis, tc.Weapon.Range); break;
                    case WeaponArchetype.FlakPointDefense: flak = Mathf.Max(flak, tc.Weapon.Range); break;
                    case WeaponArchetype.LaserCannon: las = Mathf.Max(las, tc.Weapon.Range); break;
                }
            }

            var parts = new List<string>(5);
            if (art > 0f) parts.Add($"<color=#fb923c>Art {art:0}m</color>");
            if (las > 0f) parts.Add($"<color=#60a5fa>Las {las:0}m</color>");
            if (mis > 0f) parts.Add($"<color=#f87171>Mis {mis:0}m</color>");
            if (ion > 0f) parts.Add($"<color=#22d3ee>Ion {ion:0}m</color>");
            if (flak > 0f) parts.Add($"<color=#84cc16>PD {flak:0}m</color>");

            return parts.Count > 0 ? $"<size=11>Ranges: {string.Join(" | ", parts)}</size>" : "<color=#f87171>All weapons unpowered</color>";
        }

        private static Texture2D MakeSolidTex(Color color)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
