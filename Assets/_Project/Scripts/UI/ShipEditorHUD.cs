using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.UI
{
    public class ShipEditorHUD : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ShipGrid shipGrid;
        [SerializeField] private ShipEditorController editorController;
        [SerializeField] private ShipValidator shipValidator;
        [SerializeField] private EditorValidationVisualizer validationVisualizer;

        [Header("UI Scaling")]
        [Tooltip("Reference vertical resolution for auto-scaling (lower = larger UI).")]
        [SerializeField] private float referenceHeight = 900f;
        [Range(0.75f, 2.5f)]
        [Tooltip("Extra manual multiplier you can adjust live in Play Mode.")]
        [SerializeField] private float uiScaleMultiplier = 1.15f;

        [Header("Color Palette")]
        [SerializeField]
        private Color[] paintSwatches =
        {
            new Color(0.29f, 0.33f, 0.41f, 1f), // Slate Hull
            new Color(0.55f, 0.59f, 0.65f, 1f), // Imperial Light Grey
            new Color(0.18f, 0.21f, 0.27f, 1f), // Dark Armor
            new Color(0.75f, 0.22f, 0.20f, 1f), // Crimson Accent
            new Color(0.18f, 0.48f, 0.78f, 1f), // Fleet Blue
            new Color(0.85f, 0.65f, 0.18f, 1f), // Hazard Gold
            new Color(0.22f, 0.60f, 0.38f, 1f), // Recon Green
            new Color(0.88f, 0.90f, 0.94f, 1f)  // White Ceramic
        };

        private static readonly List<Rect> ActivePanelRects = new();
        private static float _activeGuiScale = 1f;
        private static bool _isTypingText;

        private string _shipNameInput = "";
        private string _statusToast = "";
        private float _statusToastTimer;

        private bool _showLoadModal;
        private List<ShipBlueprint> _savedBlueprints = new();
        private List<ShipBlueprint> _templateBlueprints = new();
        private Vector2 _loadScrollPos;
        private Vector2 _statsScrollPos;
        private Vector2 _paletteScrollPos;

        private enum PaletteCategoryTab
        {
            All = 0,
            Structure = 1,
            Command = 2,
            Energy = 3,
            Thrusters = 4,
            Shield = 5,
            Weapons = 6,
            Logistics = 7,
            Upgrades = 8
        }

        private PaletteCategoryTab _activePaletteTab = PaletteCategoryTab.All;

        private GUIStyle _panelStyle;
        private GUIStyle _tooltipStyle;
        private GUIStyle _buttonStyle;
        private GUIStyle _textFieldStyle;
        private GUIStyle _placeholderStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _richLabelStyle;
        private GUIStyle _partCardStyle;
        private Texture2D _panelBgTex;
        private Texture2D _tooltipBgTex;
        private Texture2D _btnNormalTex;
        private Texture2D _btnHoverTex;
        private Texture2D _btnActiveTex;
        private Texture2D _fieldBgTex;

        public static bool IsAnyTextFieldFocused => _isTypingText;

        public string CurrentShipName => _shipNameInput;

        public static bool IsPointerOverUI(Vector2 mouseScreenPos)
        {
            if (ShipyardMetaHUD.IsPointerOverUI(mouseScreenPos))
                return true;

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
            if (shipGrid == null) shipGrid = FindAnyObjectByType<ShipGrid>();
            if (editorController == null) editorController = FindAnyObjectByType<ShipEditorController>();
            if (shipValidator == null) shipValidator = FindAnyObjectByType<ShipValidator>();
            if (validationVisualizer == null) validationVisualizer = FindAnyObjectByType<EditorValidationVisualizer>();
        }

        private VoxelStarship.Compiler.ShipAutopsyReport _activeHeatmapReport;
        private bool _showHeatmapOverlay;

        private async void Start()
        {
            if (VoxelStarship.Compiler.ShipAutopsyRegistry.PendingEditorHeatmapReport != null)
            {
                var report = VoxelStarship.Compiler.ShipAutopsyRegistry.PendingEditorHeatmapReport;
                VoxelStarship.Compiler.ShipAutopsyRegistry.PendingEditorHeatmapReport = null;
                await LoadBlueprintWithAutopsyHeatmapAsync(report);
            }
        }

        private async System.Threading.Tasks.Task LoadBlueprintWithAutopsyHeatmapAsync(VoxelStarship.Compiler.ShipAutopsyReport report)
        {
            if (report == null || editorController == null) return;
            var repo = new LocalBlueprintRepository();
            List<ShipBlueprint> playerBps = await repo.GetPlayerBlueprintsAsync();
            ShipBlueprint match = null;
            for (int i = 0; i < playerBps.Count; i++)
            {
                if (!string.IsNullOrEmpty(report.BlueprintId) && playerBps[i].BlueprintId == report.BlueprintId)
                {
                    match = playerBps[i];
                    break;
                }
                if (string.Equals(playerBps[i].ShipName, report.ShipName, System.StringComparison.OrdinalIgnoreCase))
                {
                    match = playerBps[i];
                }
            }

            if (match != null)
            {
                editorController.LoadBlueprint(match);
                _shipNameInput = match.ShipName;
                _activeHeatmapReport = report;
                _showHeatmapOverlay = true;
                ApplyAutopsyHeatmapHighlights();
                ShowToast($"Loaded '{match.ShipName}' with Battle Damage Heatmap (Red = Destroyed, Orange = Damaged).", 5.5f);
            }
        }

        private void ApplyAutopsyHeatmapHighlights()
        {
            if (shipGrid == null) return;
            if (!_showHeatmapOverlay || _activeHeatmapReport == null)
            {
                shipValidator?.Revalidate();
                return;
            }

            // Build cell -> worst damage fraction map from the autopsy report
            var cellDestroyed = new HashSet<Vector3Int>();
            var cellDmgFrac = new Dictionary<Vector3Int, float>();

            for (int i = 0; i < _activeHeatmapReport.Blocks.Count; i++)
            {
                var bm = _activeHeatmapReport.Blocks[i];
                if (bm.OccupiedCells == null) continue;
                float frac = bm.MaxHp > 0f ? Mathf.Clamp01(bm.TotalDamageTaken / bm.MaxHp) : 0f;
                bool destroyed = bm.DestroyedAtTime >= 0f;

                for (int c = 0; c < bm.OccupiedCells.Length; c++)
                {
                    Vector3Int cell = bm.OccupiedCells[c];
                    if (destroyed) cellDestroyed.Add(cell);
                    if (!cellDmgFrac.TryGetValue(cell, out float prev) || frac > prev)
                        cellDmgFrac[cell] = frac;
                }
            }

            IReadOnlyList<PlacedBlockInstance> all = shipGrid.AllBlocks;
            for (int i = 0; i < all.Count; i++)
            {
                PlacedBlockInstance b = all[i];
                bool wasDestroyed = false;
                float maxFrac = 0f;
                for (int c = 0; c < b.OccupiedCells.Length; c++)
                {
                    if (cellDestroyed.Contains(b.OccupiedCells[c])) wasDestroyed = true;
                    if (cellDmgFrac.TryGetValue(b.OccupiedCells[c], out float f) && f > maxFrac) maxFrac = f;
                }

                if (wasDestroyed)
                    b.SetHighlightOverride(new Color(1.0f, 0.14f, 0.14f, 1f));
                else if (maxFrac > 0.05f)
                    b.SetHighlightOverride(Color.Lerp(new Color(1.0f, 0.80f, 0.18f, 1f), new Color(1.0f, 0.35f, 0.10f, 1f), maxFrac));
                else
                    b.SetHighlightOverride(null);
            }
        }

        private void OnDisable()
        {
            ActivePanelRects.Clear();
            _isTypingText = false;
        }

        private void OnDestroy()
        {
            if (_panelBgTex != null) Destroy(_panelBgTex);
            if (_tooltipBgTex != null) Destroy(_tooltipBgTex);
            if (_btnNormalTex != null) Destroy(_btnNormalTex);
            if (_btnHoverTex != null) Destroy(_btnHoverTex);
            if (_btnActiveTex != null) Destroy(_btnActiveTex);
            if (_fieldBgTex != null) Destroy(_fieldBgTex);
        }

        private void Update()
        {
            if (_statusToastTimer > 0f) _statusToastTimer -= Time.deltaTime;
        }

        public void ShowToast(string message, float duration = 3.5f)
        {
            _statusToast = message;
            _statusToastTimer = duration;
        }

        private void EnsureStyles()
        {
            if (_panelStyle != null) return;

            _panelBgTex = MakeBorderedTex(new Color(0.06f, 0.09f, 0.14f, 0.93f), new Color(0.22f, 0.48f, 0.68f, 0.55f));
            _tooltipBgTex = MakeBorderedTex(new Color(0.05f, 0.08f, 0.13f, 0.97f), new Color(0.30f, 0.72f, 0.96f, 0.78f));
            _btnNormalTex = MakeBorderedTex(new Color(0.13f, 0.18f, 0.26f, 0.96f), new Color(0.28f, 0.42f, 0.58f, 0.55f));
            _btnHoverTex = MakeBorderedTex(new Color(0.18f, 0.27f, 0.38f, 0.98f), new Color(0.38f, 0.76f, 0.98f, 0.85f));
            _btnActiveTex = MakeBorderedTex(new Color(0.10f, 0.22f, 0.34f, 1.0f), new Color(0.45f, 0.88f, 1.0f, 0.95f));
            _fieldBgTex = MakeBorderedTex(new Color(0.04f, 0.06f, 0.10f, 0.98f), new Color(0.26f, 0.56f, 0.78f, 0.70f));

            _panelStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _panelBgTex, textColor = Color.white },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(10, 10, 7, 7)
            };

            _tooltipStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _tooltipBgTex, textColor = Color.white },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(12, 12, 10, 10)
            };

            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                normal = { background = _btnNormalTex, textColor = new Color(0.92f, 0.96f, 1f, 1f) },
                hover = { background = _btnHoverTex, textColor = Color.white },
                active = { background = _btnActiveTex, textColor = Color.white },
                focused = { background = _btnNormalTex, textColor = Color.white },
                border = new RectOffset(2, 2, 2, 2),
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(6, 6, 3, 3)
            };

            _textFieldStyle = new GUIStyle(GUI.skin.textField)
            {
                normal = { background = _fieldBgTex, textColor = Color.white },
                focused = { background = _fieldBgTex, textColor = Color.white },
                hover = { background = _fieldBgTex, textColor = Color.white },
                border = new RectOffset(2, 2, 2, 2),
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(8, 8, 4, 4)
            };

            _placeholderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Italic,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = new Color(0.55f, 0.65f, 0.78f, 0.75f) },
                padding = new RectOffset(9, 4, 4, 4)
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontStyle = FontStyle.Bold,
                fontSize = 14,
                richText = true
            };

            _richLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                richText = true,
                wordWrap = true
            };

            _partCardStyle = new GUIStyle(_buttonStyle)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                richText = true,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(44, 6, 3, 3)
            };
        }

        private void OnGUI()
        {
            if (editorController == null || shipGrid == null) return;
            EnsureStyles();

            // Compute resolution-independent scale
            _activeGuiScale = Mathf.Clamp((Screen.height / Mathf.Max(360f, referenceHeight)) * uiScaleMultiplier, 0.75f, 3.5f);
            float vWidth = Screen.width / _activeGuiScale;
            float vHeight = Screen.height / _activeGuiScale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(_activeGuiScale, _activeGuiScale, 1f));

            ActivePanelRects.Clear();

            DrawTopToolbar(vWidth);
            DrawRightStatsPanel(vWidth, vHeight);
            DrawBottomPalette(vWidth, vHeight);

            if (editorController.ToolMode == EditorToolMode.Select)
            {
                DrawSelectionActionBar(vWidth, vHeight);
            }

            if (_showLoadModal)
            {
                DrawLoadBlueprintModal(vWidth);
            }

            if (editorController.ToolMode == EditorToolMode.Inspect && editorController.HoveredBlock != null)
            {
                DrawBlockInspectTooltip(vWidth, vHeight);
            }

            if (editorController.IsHologramLocked && (editorController.ToolMode == EditorToolMode.Place || editorController.IsPastingClipboard))
            {
                Rect lockBanner = new Rect((vWidth - 660f) * 0.5f, 88f, 660f, 34f);
                GUI.Box(lockBanner,
                    "<color=#fbbf24><b>HOLOGRAM LOCKED</b></color> — Arrows: Move X/Z (Ctrl: 2x) | PgUp/PgDn or Shift+Up/Dn: Move Y | R/T/G: Rotate | LMB/Enter: Place | L/Esc: Unlock",
                    _tooltipStyle);
            }

            if (editorController.IsLoadingBlueprint)
            {
                DrawBlueprintLoadProgressOverlay(vWidth, vHeight);
            }

            if (_statusToastTimer > 0f && !string.IsNullOrEmpty(_statusToast))
            {
                Rect toastRect = new Rect((vWidth - 480f) * 0.5f, editorController.IsHologramLocked ? 126f : 92f, 480f, 36f);
                GUI.Box(toastRect, _statusToast, _tooltipStyle);
            }

            // Release ShipNameField focus when pressing Enter/Escape or clicking outside UI panels
            // so keyboard hotkeys and WASD camera controls are never trapped after naming a ship.
            if (GUI.GetNameOfFocusedControl() == "ShipNameField")
            {
                Event ev = Event.current;
                if (ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter || ev.keyCode == KeyCode.Escape))
                {
                    GUI.FocusControl(null);
                    ev.Use();
                }
                else if (ev.type == EventType.MouseDown)
                {
                    Vector2 guiMouse = ev.mousePosition;
                    bool insideAnyPanel = false;
                    for (int i = 0; i < ActivePanelRects.Count; i++)
                    {
                        if (ActivePanelRects[i].Contains(guiMouse))
                        {
                            insideAnyPanel = true;
                            break;
                        }
                    }
                    if (!insideAnyPanel)
                    {
                        GUI.FocusControl(null);
                    }
                }
            }

            _isTypingText = GUI.GetNameOfFocusedControl() == "ShipNameField";
            GUI.matrix = prevMatrix;
        }

        private void DrawTopToolbar(float vWidth)
        {
            // Clean 2-row sci-fi command dock so EVERY button fits comfortably on screen without clipping
            Rect rect = new Rect(10, 8, vWidth - 20, 74);
            ActivePanelRects.Add(rect);

            GUILayout.BeginArea(rect, _panelStyle);

            // --- ROW 1: Ship Name + Undo/Redo + File Operations (Save/Load/Delete/Copy/Paste/Reset) ---
            GUILayout.BeginHorizontal();

            GUILayout.Label("<color=#7dd3fc><b>SHIP:</b></color>", _richLabelStyle, GUILayout.Width(42));
            GUI.SetNextControlName("ShipNameField");
            _shipNameInput = GUILayout.TextField(_shipNameInput, 32, _textFieldStyle, GUILayout.Width(175), GUILayout.Height(26));
            if (string.IsNullOrEmpty(_shipNameInput) && GUI.GetNameOfFocusedControl() != "ShipNameField")
            {
                Rect fieldRect = GUILayoutUtility.GetLastRect();
                GUI.Label(fieldRect, "Enter ship name...", _placeholderStyle);
            }

            GUILayout.Space(8);

            GUI.enabled = editorController.History.CanUndo;
            if (GUILayout.Button($"Undo ({editorController.History.UndoCount})", _buttonStyle, GUILayout.Width(76), GUILayout.Height(26)))
                editorController.Undo();

            GUI.enabled = editorController.History.CanRedo;
            if (GUILayout.Button($"Redo ({editorController.History.RedoCount})", _buttonStyle, GUILayout.Width(76), GUILayout.Height(26)))
                editorController.Redo();
            GUI.enabled = true;

            GUILayout.FlexibleSpace();

            if (_activeHeatmapReport != null)
            {
                Color prevHmBg = GUI.backgroundColor;
                GUI.backgroundColor = _showHeatmapOverlay ? new Color(1f, 0.36f, 0.22f) : Color.white;
                if (GUILayout.Button(_showHeatmapOverlay ? "Heatmap: ON" : "Heatmap: OFF", _buttonStyle, GUILayout.Width(100), GUILayout.Height(26)))
                {
                    _showHeatmapOverlay = !_showHeatmapOverlay;
                    ApplyAutopsyHeatmapHighlights();
                }
                GUI.backgroundColor = prevHmBg;
                GUILayout.Space(4);
            }

            bool canSave = shipValidator == null || shipValidator.LatestReport.CanSave;
            GUI.enabled = canSave;
            Color prevSaveBg = GUI.backgroundColor;
            GUI.backgroundColor = canSave ? new Color(0.24f, 0.78f, 0.44f) : new Color(0.65f, 0.35f, 0.35f);
            if (GUILayout.Button(canSave ? "Save" : "Fix Errors", _buttonStyle, GUILayout.Width(82), GUILayout.Height(26)))
            {
                SaveBlueprintAsync();
            }
            GUI.backgroundColor = prevSaveBg;
            GUI.enabled = true;

            if (GUILayout.Button("Load", _buttonStyle, GUILayout.Width(56), GUILayout.Height(26)))
            {
                OpenLoadModalAsync();
            }

            bool hasLoadedBp = !string.IsNullOrEmpty(editorController.CurrentLoadedBlueprintId);
            GUI.enabled = hasLoadedBp;
            Color prevDelBg = GUI.backgroundColor;
            if (hasLoadedBp) GUI.backgroundColor = new Color(0.92f, 0.30f, 0.28f);
            if (GUILayout.Button("Delete", _buttonStyle, GUILayout.Width(62), GUILayout.Height(26)))
            {
                DeleteCurrentBlueprintAsync();
            }
            GUI.backgroundColor = prevDelBg;
            GUI.enabled = true;

            if (GUILayout.Button("Copy", _buttonStyle, GUILayout.Width(54), GUILayout.Height(26)))
            {
                if (canSave)
                {
                    string nameForCopy = string.IsNullOrWhiteSpace(_shipNameInput) ? "Unnamed_Ship" : _shipNameInput.Trim();
                    editorController.CopyToClipboard(nameForCopy, asBase64: true);
                    ShowToast("Blueprint Base64 copied to clipboard.");
                }
                else
                {
                    ShowToast("Fix connectivity/cockpit errors before copying.");
                }
            }

            if (GUILayout.Button("Paste", _buttonStyle, GUILayout.Width(56), GUILayout.Height(26)))
            {
                if (editorController.TryPasteFromClipboard(out string loadedName, out string err))
                {
                    _shipNameInput = loadedName;
                    ShowToast($"Loaded '{loadedName}' from clipboard.");
                }
                else
                {
                    ShowToast($"Paste failed: {err}");
                }
            }

            if (GUILayout.Button("Reset", _buttonStyle, GUILayout.Width(58), GUILayout.Height(26)))
            {
                editorController.ResetShip();
                _shipNameInput = "";
                ShowToast("Shipyard reset with starter cockpit.");
            }

            GUILayout.EndHorizontal();

            GUILayout.Space(4);

            // --- ROW 2: Building Tools + Visual X-Ray Modes + X/Y/Z Symmetry + Forward Guide ---
            GUILayout.BeginHorizontal();

            DrawModeButton("Place (1-9)", EditorToolMode.Place, 84);
            DrawModeButton("Select (B)", EditorToolMode.Select, 80);
            DrawModeButton("Inspect (Esc)", EditorToolMode.Inspect, 92);
            DrawModeButton("Paint (P)", EditorToolMode.Paint, 70);
            DrawModeButton("Cable (C)", EditorToolMode.Cable, 76);
            DrawModeButton("Delete (X)", EditorToolMode.Delete, 76);

            GUILayout.Space(6);

            Color prevBg = GUI.backgroundColor;
            bool holoLocked = editorController.IsHologramLocked;
            if (holoLocked) GUI.backgroundColor = new Color(1.0f, 0.78f, 0.22f);
            if (GUILayout.Button(holoLocked ? "LOCKED (L)" : "Lock (L)", _buttonStyle, GUILayout.Width(86), GUILayout.Height(26)))
            {
                editorController.ToggleHologramLock();
            }

            GUILayout.Space(6);

            bool powerViewOn = editorController.IsPowerViewActive;
            if (powerViewOn) GUI.backgroundColor = new Color(0.18f, 0.90f, 0.85f);
            if (GUILayout.Button(powerViewOn ? "Power View: ON (V)" : "Power View (V)", _buttonStyle, GUILayout.Width(132), GUILayout.Height(26)))
            {
                editorController.TogglePowerView();
            }

            GUI.backgroundColor = editorController.IsArmorXRayActive ? new Color(0.30f, 0.78f, 1f) : prevBg;
            if (GUILayout.Button(editorController.IsArmorXRayActive ? "Armor X-Ray: ON (H)" : "Armor X-Ray (H)", _buttonStyle, GUILayout.Width(134), GUILayout.Height(26)))
            {
                editorController.ToggleArmorXRay();
            }

            GUILayout.Space(10);

            string symLabel = editorController.CurrentSymmetry switch
            {
                SymmetryMode.XZero => "X: 0 (M)",
                SymmetryMode.XHalf => "X: .5 (M)",
                _ => "X: OFF (M)"
            };
            GUI.backgroundColor = editorController.CurrentSymmetry != SymmetryMode.Off ? new Color(0.25f, 0.85f, 1f) : prevBg;
            if (GUILayout.Button(symLabel, _buttonStyle, GUILayout.Width(80), GUILayout.Height(26)))
            {
                editorController.CycleSymmetryMode();
            }

            var symCfg = editorController.CurrentSymmetryConfig;
            string symYLabel = symCfg.YMode switch
            {
                SymmetryMode.XZero => "Y: 0",
                SymmetryMode.XHalf => "Y: .5",
                _ => "Y: OFF"
            };
            GUI.backgroundColor = symCfg.MirrorY ? new Color(0.25f, 0.92f, 0.45f) : prevBg;
            if (GUILayout.Button(symYLabel, _buttonStyle, GUILayout.Width(64), GUILayout.Height(26)))
            {
                editorController.CycleSymmetryYMode();
            }

            GUI.backgroundColor = symCfg.MirrorZ ? new Color(1.0f, 0.68f, 0.22f) : prevBg;
            if (GUILayout.Button(symCfg.MirrorZ ? "Z: ON" : "Z", _buttonStyle, GUILayout.Width(48), GUILayout.Height(26)))
            {
                editorController.ToggleMirrorZ();
            }

            GUILayout.Space(10);

            string fwdLabel = editorController.CurrentForwardYaw switch
            {
                90 => "Fwd: +X (N)",
                180 => "Fwd: -Z (N)",
                270 => "Fwd: -X (N)",
                _ => "Fwd: +Z (N)"
            };
            GUI.backgroundColor = new Color(0.20f, 0.82f, 0.64f);
            if (GUILayout.Button(fwdLabel, _buttonStyle, GUILayout.Width(96), GUILayout.Height(26)))
            {
                editorController.CycleForwardDirection();
            }
            GUI.backgroundColor = prevBg;

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawRightStatsPanel(float vWidth, float vHeight)
        {
            float panelWidth = 315f;
            float panelHeight = vHeight - 282f;
            Rect rect = new Rect(vWidth - panelWidth - 10f, 90f, panelWidth, panelHeight);
            ActivePanelRects.Add(rect);

            ShipStatsReport r = shipValidator != null ? shipValidator.LatestReport : new ShipStatsReport();

            GUILayout.BeginArea(rect, _panelStyle);
            _statsScrollPos = GUILayout.BeginScrollView(_statsScrollPos);

            GUILayout.Label($"<color=#7dd3fc>SHIP METRICS</color>  [{r.EstimatedShipClass}]", _headerStyle);
            GUILayout.Label($"Blocks: <b>{r.BlockCount}</b>   |   Mass: <b>{r.TotalMass:0.#} t</b>", _richLabelStyle);

            string cmdColor = r.CommandPointsUsed <= r.CommandPointsProvided ? "#4ade80" : "#f87171";
            string cmdEffTag = r.CommandEfficiency < 0.999f ? $" ({r.CommandEfficiency * 100f:0}%)" : "";
            GUILayout.Label($"Command: <color={cmdColor}><b>{r.CommandPointsUsed} / {r.CommandPointsProvided} CP{cmdEffTag}</b></color>", _richLabelStyle);

            string speedColor = r.Propulsion.CanMove ? "#e2e8f0" : "#f87171";
            GUILayout.Label($"Speed: <color={speedColor}><b>{r.Propulsion.MaxSpeed:0.#} u/s</b></color>   |   Turn: <b>{r.EstimatedTurnRateDeg:0.#}°/s</b>", _richLabelStyle);
            string spoolText = r.Propulsion.CanMove ? $"  |  Spool: <b>{r.Propulsion.EffectiveRampUpSeconds:0.#}s</b>" : "";
            GUILayout.Label($"Thrust: <b>{r.EffectiveThrust:0.#}</b> / {r.RawThrust:0.#} kN  (TWR {r.ThrustToWeight:0.00}){spoolText}", _richLabelStyle);
            GUILayout.Label($"<size=11><color=#94a3b8>Dir kN  Fwd:{r.Propulsion.ForwardThrust:0}  Lat:{r.Propulsion.LeftThrust + r.Propulsion.RightThrust:0}  Vert:{r.Propulsion.UpThrust + r.Propulsion.DownThrust:0}  Rev:{r.Propulsion.ReverseThrust:0}</color></size>", _richLabelStyle);

            string powerColor = r.NetPower >= 0 ? "#4ade80" : "#f87171";
            GUILayout.Label($"Power: <color={powerColor}><b>{(r.NetPower >= 0 ? "+" : "")}{r.NetPower:0.#}</b></color> ({r.PowerGeneration:0.#} / {r.PowerConsumption:0.#} MW idle)", _richLabelStyle);
            if (r.SustainedWeaponPowerDraw > 0.5f)
            {
                string peakCol = r.NetPeakPower >= 0 ? "#4ade80" : "#fbbf24";
                GUILayout.Label($"<size=11>Firing Load: <color={peakCol}><b>{r.PowerConsumption + r.SustainedWeaponPowerDraw:0.#} MW</b></color> (Weapons: {r.SustainedWeaponPowerDraw:0.#} MW/s)</size>", _richLabelStyle);
            }

            int overloadedCount = r.PowerNetwork != null ? r.PowerNetwork.OverloadedCells.Count : 0;
            string gridColor = (r.UnpoweredBlocks.Count == 0 && overloadedCount == 0) ? "#7dd3fc" : "#fbbf24";
            GUILayout.Label($"Power Grid: <color={gridColor}><b>{r.EmbeddedCableCount} cables</b></color>  |  Unpowered: <b>{r.UnpoweredBlocks.Count}</b>{(overloadedCount > 0 ? $"  |  <color=#f87171>Overload: {overloadedCount}</color>" : "")}", _richLabelStyle);

            string heatColor = r.NetHeat <= 0 ? "#4ade80" : "#fbbf24";
            GUILayout.Label($"Net Heat: <color={heatColor}><b>{(r.NetHeat > 0 ? "+" : "")}{r.NetHeat:0.#}</b></color> ({r.HeatGeneration:0.#} / {r.HeatDissipation:0.#})", _richLabelStyle);

            GUILayout.Space(6);
            GUILayout.Label($"Hull HP: <b>{r.TotalHullHP:0}</b>   |   Shields: <b>{r.TotalShieldPool:0}</b>", _richLabelStyle);
            string ammoRateTxt = r.TotalAmmoBurnPerSec > 0.05f ? $" ({r.TotalAmmoBurnPerSec:0.#}/s)" : "";
            string fuelRateTxt = r.TotalFuelBurnPerSec > 0.05f
                ? $" ({r.TotalFuelBurnPerSec:0.#}/s{(r.TotalFuelPool > 0f ? $", ~{r.TotalFuelPool / r.TotalFuelBurnPerSec:0}s" : "")})"
                : "";
            GUILayout.Label($"Ammo: <b>{r.TotalAmmoPool:0}</b>{ammoRateTxt}   |   Build: <b>{r.EstimatedBuildTimeSeconds:0.#}s</b>", _richLabelStyle);
            GUILayout.Label($"Fuel: <b>{r.TotalFuelPool:0}</b>{fuelRateTxt}", _richLabelStyle);
            string cargoColor = r.TotalCargoPool > 0.5f ? "#22d3ee" : (r.UnlinkedCargoHolds.Count > 0 ? "#fbbf24" : "#94a3b8");
            GUILayout.Label($"Cargo: <color={cargoColor}><b>{r.TotalCargoPool:0}</b></color>  ({r.ActiveCargoBayCount} Bay{(r.ActiveCargoBayCount == 1 ? "" : "s")})", _richLabelStyle);

            GUILayout.Space(6);
            GUILayout.Label("<color=#7dd3fc>RESOURCE COST</color>", _headerStyle);
            GUILayout.Label($"Steel: {r.TotalCost.Steel}  |  Copper: {r.TotalCost.Copper}", _richLabelStyle);
            GUILayout.Label($"Titanium: {r.TotalCost.Titanium}  |  Uranium: {r.TotalCost.Uranium}", _richLabelStyle);

            if (validationVisualizer != null && validationVisualizer.IsShowingTurretLos)
            {
                GUILayout.Space(6);
                string losCol = validationVisualizer.LastTurretClearPercent >= 65f ? "#4ade80" : "#fbbf24";
                GUILayout.Label($"<color=#7dd3fc>TURRET LOS:</color> <color={losCol}><b>{validationVisualizer.LastTurretClearPercent:0}% Clear</b></color>", _richLabelStyle);
            }

            GUILayout.Space(8);
            GUILayout.Label("<color=#7dd3fc>VALIDATION</color>", _headerStyle);

            if (r.Errors.Count == 0 && r.Warnings.Count == 0)
            {
                GUILayout.Label("<color=#4ade80>All structural & system checks passed.</color>", _richLabelStyle);
            }
            else
            {
                for (int i = 0; i < r.Errors.Count; i++)
                    GUILayout.Label($"<color=#f87171>[ERROR] {r.Errors[i]}</color>", _richLabelStyle);

                for (int i = 0; i < r.Warnings.Count; i++)
                    GUILayout.Label($"<color=#fbbf24>[WARN] {r.Warnings[i]}</color>", _richLabelStyle);
            }

            GUILayout.Space(10);
            GUILayout.Label("<color=#94a3b8>CONTROLS</color>", _headerStyle);
            GUILayout.Label("<size=11>LMB: Place (Hold Repeat) | L: Lock Hologram (Arrows/PgUp/Dn Nudge)\nRMB Tap: Delete | C: Cable | V: Power X-Ray | H: Armor X-Ray\nR/T/G: Rotate (+Shift rev) | M / Shift+M: X/Y Symmetry | Ctrl+Z/Y: Undo\nRMB/MMB Drag: Orbit | WASD+QE: Pan | F: Focus</size>", _richLabelStyle);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawBottomPalette(float vWidth, float vHeight)
        {
            float height = 182f;
            Rect rect = new Rect(10f, vHeight - height - 10f, vWidth - 20f, height);
            ActivePanelRects.Add(rect);

            GUILayout.BeginArea(rect, _panelStyle);

            // Category Filter Tabs + compact Rot/Mode readout on the right
            GUILayout.BeginHorizontal();
            DrawCategoryTabButton("All", PaletteCategoryTab.All, 44);
            DrawCategoryTabButton("Structure", PaletteCategoryTab.Structure, 76);
            DrawCategoryTabButton("Command", PaletteCategoryTab.Command, 76);
            DrawCategoryTabButton("Energy", PaletteCategoryTab.Energy, 66);
            DrawCategoryTabButton("Thrusters", PaletteCategoryTab.Thrusters, 76);
            DrawCategoryTabButton("Shield", PaletteCategoryTab.Shield, 60);
            DrawCategoryTabButton("Weapons", PaletteCategoryTab.Weapons, 72);
            DrawCategoryTabButton("Logistics", PaletteCategoryTab.Logistics, 74);
            DrawCategoryTabButton("Upgrades", PaletteCategoryTab.Upgrades, 76);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"<size=11><color=#94a3b8>Rot: {editorController.CurrentRotation}  |  Mode: <b>{editorController.ToolMode}</b></color></size>", _richLabelStyle);
            GUILayout.EndHorizontal();

            GUILayout.Space(4);

            // Only show contextual mode bar when in Cable or Paint mode; in Place mode 100% of space goes to parts!
            if (editorController.ToolMode == EditorToolMode.Cable)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("<color=#7dd3fc><b>Cable Tier:</b></color>", _richLabelStyle, GUILayout.Width(78));
                DrawCableTierButton(CableTier.Tier1_Copper, 108);
                DrawCableTierButton(CableTier.Tier2_Superconductor, 118);
                DrawCableTierButton(CableTier.Tier3_PlasmaConduit, 118);
                DrawCableTierButton(CableTier.None, 92);
                GUILayout.Space(10);
                GUILayout.Label("<size=11><color=#cbd5e1>Click/Drag through blocks to route | RMB Tap: Remove cable | For 2500MW mains place Power Conduit 1x1x1</color></size>", _richLabelStyle);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(3);
            }
            else if (editorController.ToolMode == EditorToolMode.Paint)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("<color=#7dd3fc><b>Paint:</b></color>", _richLabelStyle, GUILayout.Width(48));
                for (int i = 0; i < paintSwatches.Length; i++)
                {
                    Color c = paintSwatches[i];
                    bool isCurrent = ColorsClose(c, editorController.ActiveBlockColor);

                    Color prev = GUI.backgroundColor;
                    GUI.backgroundColor = c;
                    if (GUILayout.Button(isCurrent ? "●" : "", GUILayout.Width(32), GUILayout.Height(24)))
                    {
                        editorController.SetActiveColor(c);
                    }
                    GUI.backgroundColor = prev;
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(3);
            }

            // Vertically scrolling multi-column grid of part cards (no horizontal scroll, zero icon/text overlap)
            IReadOnlyList<BlockDefinitionSO> blocks = shipGrid.Catalog.AllBlocks;
            var visibleIndices = new List<int>(blocks.Count);
            for (int i = 0; i < blocks.Count; i++)
            {
                if (MatchesPaletteTab(blocks[i], _activePaletteTab))
                    visibleIndices.Add(i);
            }

            float innerW = rect.width - 24f;
            int cols = Mathf.Max(4, Mathf.FloorToInt((innerW - 18f) / 168f));
            float cardW = Mathf.Floor((innerW - 22f - (cols - 1) * 4f) / cols);

            _paletteScrollPos = GUILayout.BeginScrollView(_paletteScrollPos, false, true, GUILayout.ExpandHeight(true));
            if (visibleIndices.Count == 0)
            {
                GUILayout.Label("<color=#94a3b8>No blocks in this category.</color>", _richLabelStyle);
            }
            else
            {
                for (int rowStart = 0; rowStart < visibleIndices.Count; rowStart += cols)
                {
                    GUILayout.BeginHorizontal();
                    int rowEnd = Mathf.Min(rowStart + cols, visibleIndices.Count);
                    for (int k = rowStart; k < rowEnd; k++)
                    {
                        int i = visibleIndices[k];
                        BlockDefinitionSO b = blocks[i];

                        bool selected = editorController.SelectedBlock == b && editorController.ToolMode == EditorToolMode.Place;
                        Color prev = GUI.backgroundColor;
                        if (selected) GUI.backgroundColor = new Color(0.28f, 0.82f, 1f);

                        Texture2D previewTex = b.Material != null ? b.Material.GetTexture("_BaseMap") as Texture2D : null;
                        string shortName = FormatShortBlockName(b.DisplayName);
                        string keyHint = i < 9 ? $"[{i + 1}] " : "";
                        string label = $"{keyHint}{shortName}\n<color=#94a3b8>{b.Dimensions.x}x{b.Dimensions.y}x{b.Dimensions.z}</color>";

                        if (GUILayout.Button(label, _partCardStyle, GUILayout.Width(cardW), GUILayout.Height(42)))
                        {
                            editorController.SelectBlockByIndex(i);
                            editorController.SetToolMode(EditorToolMode.Place);
                        }

                        if (previewTex != null && Event.current.type == EventType.Repaint)
                        {
                            Rect btnRect = GUILayoutUtility.GetLastRect();
                            Rect thumbRect = new Rect(btnRect.x + 5f, btnRect.y + 4f, 34f, 34f);
                            Rect uvRect = GetPalettePreviewUV(b);
                            GUI.DrawTextureWithTexCoords(thumbRect, previewTex, uvRect);
                        }

                        GUI.backgroundColor = prev;
                    }
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndScrollView();

            GUILayout.EndArea();
        }

        private void DrawCategoryTabButton(string label, PaletteCategoryTab tab, float width)
        {
            Color prev = GUI.backgroundColor;
            if (_activePaletteTab == tab)
                GUI.backgroundColor = new Color(0.25f, 0.78f, 1f);

            if (GUILayout.Button(label, GUILayout.Width(width), GUILayout.Height(22)))
            {
                _activePaletteTab = tab;
                _paletteScrollPos = Vector2.zero;
            }
            GUI.backgroundColor = prev;
        }

        private static bool MatchesPaletteTab(BlockDefinitionSO def, PaletteCategoryTab tab)
        {
            if (def == null) return false;
            if (tab == PaletteCategoryTab.All) return true;

            string id = (def.BlockId ?? string.Empty).ToLowerInvariant();
            switch (tab)
            {
                case PaletteCategoryTab.Structure:
                    // Strictly armor/hull plates and slopes only
                    return (def.Category == BlockCategory.Hull || def.Category == BlockCategory.Slope)
                           && !def.IsAmmoConveyor && !def.IsCargoBay && !def.IsMultistructureHub && def.UpgradeTarget == BlockUpgradeTarget.None
                           && !id.Contains("ammo") && !id.Contains("rocket") && !id.Contains("cargo") && !id.Contains("shield") && !id.Contains("cockpit")
                           && !id.Contains("bridge") && !id.Contains("reactor") && !id.Contains("conduit")
                           && !id.Contains("hub") && !id.Contains("upgrade");

                case PaletteCategoryTab.Command:
                    return def.Category == BlockCategory.Cockpit || id.Contains("cockpit") || id.Contains("bridge");

                case PaletteCategoryTab.Energy:
                    return (def.Category == BlockCategory.Reactor
                            || def.Category == BlockCategory.PowerConduit
                            || id.Contains("reactor") || id.Contains("conduit"))
                           && !def.IsMultistructureHub && def.UpgradeTarget == BlockUpgradeTarget.None;

                case PaletteCategoryTab.Thrusters:
                    return (def.Category == BlockCategory.Engine || id.Contains("engine") || id.Contains("gyro") || def.GyroTorque > 0f)
                           && !def.IsMultistructureHub && def.UpgradeTarget == BlockUpgradeTarget.None;

                case PaletteCategoryTab.Shield:
                    return def.Category == BlockCategory.Shield || (id.Contains("shield") && !def.IsMultistructureHub && def.UpgradeTarget == BlockUpgradeTarget.None);

                case PaletteCategoryTab.Weapons:
                    return def.Category == BlockCategory.Weapon || id.Contains("turret") || id.Contains("cannon");

                case PaletteCategoryTab.Logistics:
                    return def.Category == BlockCategory.AmmoDepot
                           || def.IsAmmoConveyor
                           || def.IsCargoBay
                           || id.Contains("ammo") || id.Contains("rocket") || id.Contains("conveyor")
                           || id.Contains("fuel") || id.Contains("cargo");

                case PaletteCategoryTab.Upgrades:
                    return def.IsMultistructureHub
                           || def.UpgradeTarget != BlockUpgradeTarget.None
                           || id.Contains("hub") || id.Contains("upgrade");

                default:
                    return true;
            }
        }

        private void DrawBlockInspectTooltip(float vWidth, float vHeight)
        {
            PlacedBlockInstance block = editorController.HoveredBlock;
            if (block == null || block.Definition == null) return;

            BlockDefinitionSO d = block.Definition;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            Vector2 mouseScreen = mouse != null ? mouse.position.ReadValue() : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

            float invScale = _activeGuiScale > 0.001f ? 1f / _activeGuiScale : 1f;
            float mx = mouseScreen.x * invScale + 18f;
            float my = (Screen.height - mouseScreen.y) * invScale + 14f;

            ShipStatsReport repAll = shipValidator != null ? shipValidator.LatestReport : null;
            int hoveredBlockIdx = -1;
            if (repAll != null && repAll.BlockToIndex.TryGetValue(block, out int foundIdx))
                hoveredBlockIdx = foundIdx;

            ReactorUpgradeModifiers hoveredRMods = (repAll?.WeaponLogistics != null && hoveredBlockIdx >= 0)
                ? repAll.WeaponLogistics.GetReactorUpgradeModifiers(hoveredBlockIdx)
                : ReactorUpgradeModifiers.Identity;
            WeaponUpgradeModifiers hoveredWMods = (repAll?.WeaponLogistics != null && hoveredBlockIdx >= 0)
                ? repAll.WeaponLogistics.GetUpgradeModifiers(hoveredBlockIdx)
                : WeaponUpgradeModifiers.Identity;

            float displayMaxHp = d.MaxHealth + hoveredRMods.BonusMaxHealth;
            var lines = new List<string>(16);
            lines.Add($"<color=#7dd3fc><b>{FormatShortBlockName(d.DisplayName)}</b></color>  <color=#94a3b8>[{d.Category}]</color>");
            lines.Add($"Size: <b>{d.Dimensions.x}x{d.Dimensions.y}x{d.Dimensions.z}</b>  |  Mass: <b>{d.Mass:0.#} t</b>  |  HP: <b>{displayMaxHp:0}</b>");
            lines.Add($"Armor: <b>{d.ArmorValue:0.#}</b>{(d.RicochetAngleBonus > 0f ? $"  |  Ricochet Bonus: <color=#4ade80><b>+{d.RicochetAngleBonus:0}°</b></color>" : "")}");

            if (d.CommandPointGeneration > 0)
                lines.Add($"Command Provided: <color=#4ade80><b>+{d.CommandPointGeneration} CP</b></color>");
            if (d.CommandPointCost > 0)
                lines.Add($"Command Required: <color=#fbbf24><b>{d.CommandPointCost} CP</b></color>");

            if (d.PowerGeneration > 0f)
            {
                ReactorUpgradeModifiers rMods = hoveredRMods;
                float effPower = d.PowerGeneration + rMods.BonusPowerMW;
                bool isUnfedReactor = repAll != null && repAll.UnfedReactors.Contains(block);
                string fuelTag = isUnfedReactor ? " <color=#f87171>[NO FUEL FEED!]</color>" : " <color=#a3e635>[FUELED]</color>";
                lines.Add($"Power Gen: <color=#4ade80><b>+{(isUnfedReactor ? 0f : effPower):0.#} MW</b></color>{(d.Category == BlockCategory.Reactor ? fuelTag : "")}{(rMods.BonusPowerMW > 0.1f && !isUnfedReactor ? $" <color=#2dd4bf>(+{rMods.BonusPowerMW:0.#} MW upgraded)</color>" : "")}");
                if (d.Category == BlockCategory.Reactor)
                {
                    float fuelBurn = isUnfedReactor ? 0f : (0.025f * effPower);
                    AmmoClusterInfo linkedFuel = null;
                    if (repAll?.WeaponLogistics != null && hoveredBlockIdx >= 0)
                        repAll.WeaponLogistics.ReactorToFuelCluster.TryGetValue(hoveredBlockIdx, out linkedFuel);
                    string runtimeTxt = (linkedFuel != null && fuelBurn > 0.01f)
                        ? $" (~{linkedFuel.TotalCapacity / fuelBurn:0}s from {linkedFuel.TotalCapacity:0} fuel)"
                        : "";
                    lines.Add($"Fuel Burn: <color=#a3e635><b>{fuelBurn:0.#}/s</b></color>{runtimeTxt}");
                    if (ProceduralBlockMesh.IsLargeSphereReactor(d))
                        lines.Add("<color=#94a3b8>Connect power conduits, fuel pipes & hubs into lower base platform.</color>");
                }
                if (rMods.HasAnyUpgrade)
                {
                    lines.Add($"<color=#2dd4bf><b>Reactor Enhancers:</b> {rMods.ConnectedUpgradeCount} linked" +
                              $"{(rMods.BonusPowerMW > 0.1f ? $" (+{rMods.BonusPowerMW:0.#} MW)" : "")}" +
                              $"{(rMods.HeatReduction > 0.1f ? $" (-{rMods.HeatReduction:0.#} Heat)" : "")}" +
                              $"{(rMods.BonusMaxHealth > 0.1f ? $" (+{rMods.BonusMaxHealth:0} HP, {rMods.BlastRadiusMultiplier * 100f:0}% Blast)" : "")}</color>");
                }
            }
            if (d.PowerConsumption > 0f || (d.WeaponDefinition != null && d.WeaponDefinition.PowerCostPerShot > 0.01f))
            {
                bool unpowered = repAll != null && repAll.UnpoweredBlocks.Contains(block);
                string status = unpowered ? " <color=#f87171>[UNPOWERED]</color>" : " <color=#4ade80>[POWERED]</color>";
                if (d.WeaponDefinition != null && d.WeaponDefinition.PowerCostPerShot > 0.01f)
                {
                    WeaponDefinitionSO wP = d.WeaponDefinition;
                    float effCdP = Mathf.Max(0.05f, wP.FireCooldownSeconds / Mathf.Max(0.25f, hoveredWMods.FireRateMultiplier));
                    int burstP = Mathf.Max(1, wP.BurstCount);
                    float effShotPwrP = wP.PowerCostPerShot * hoveredWMods.ShotPowerCostMultiplier;
                    float firingMw = (effShotPwrP * burstP) / effCdP;
                    float totalFiringMw = d.PowerConsumption + firingMw;
                    lines.Add($"Power Draw: <b>{d.PowerConsumption:0.#} MW</b> idle  |  <color=#fbbf24><b>{totalFiringMw:0.#} MW</b> firing</color>{status}");
                }
                else
                {
                    lines.Add($"Power Draw: <b>{d.PowerConsumption:0.#} MW</b>{status}");
                }
            }
            if (d.BuiltInPowerTransferCapacity > 0f)
                lines.Add($"Heavy Bus Transfer: <color=#22d3ee><b>{d.BuiltInPowerTransferCapacity:0} MW</b></color>");

            if (editorController.HasHoveredCell && shipGrid.TryGetCableAt(editorController.HoveredCell, out CableTier cableTier) && cableTier != CableTier.None)
            {
                float flow = 0f;
                float cap = CableTierInfo.GetCapacityMW(cableTier);
                if (shipValidator?.LatestReport?.PowerNetwork != null)
                    shipValidator.LatestReport.PowerNetwork.CellFlowMW.TryGetValue(editorController.HoveredCell, out flow);
                string loadCol = flow > cap + 0.01f ? "#f87171" : "#22d3ee";
                lines.Add($"Internal Cable: <color={loadCol}><b>{CableTierInfo.GetShortName(cableTier)}</b> ({flow:0.#}/{cap:0} MW)</color>");
            }

            if (d.ThrustForce > 0f)
            {
                float baseRamp = d.ThrusterRampUpSeconds > 0.01f ? d.ThrusterRampUpSeconds : 0.65f;
                ThrusterUpgradeModifiers tMods = ThrusterUpgradeModifiers.Identity;
                ShipStatsReport repT = shipValidator != null ? shipValidator.LatestReport : null;
                if (repT != null && repT.WeaponLogistics != null && repT.BlockToIndex.TryGetValue(block, out int tIdx))
                    tMods = repT.WeaponLogistics.GetThrusterUpgradeModifiers(tIdx);

                float effThrust = d.ThrustForce * Mathf.Max(0.5f, tMods.ThrustMultiplier);
                float effRamp = Mathf.Max(0.15f, baseRamp * Mathf.Clamp(tMods.RampUpMultiplier, 0.25f, 1f));
                lines.Add($"Thrust: <color=#38bdf8><b>{effThrust:0} kN</b></color>  |  Ramp-Up: <color=#fbbf24><b>{effRamp:0.##}s</b></color>");
                if (tMods.HasAnyUpgrade)
                {
                    lines.Add($"<color=#f59e0b><b>Thruster Enhancers:</b> {tMods.ConnectedUpgradeCount} linked (x{tMods.ThrustMultiplier:0.##} Thrust, {tMods.RampUpMultiplier * 100f:0}% Spool{(tMods.BonusVectorTorque > 0.5f ? $", +{tMods.BonusVectorTorque:0} Turn" : "")})</color>");
                }
            }
            if (d.GyroTorque > 0f)
                lines.Add($"Gyro Torque: <color=#fbbf24><b>+{d.GyroTorque:0} kN·m</b></color> (faster turning, internal mount)");
            if (d.ShieldCapacity > 0f)
            {
                ShieldUpgradeModifiers sMods = ShieldUpgradeModifiers.Identity;
                ShipStatsReport repS = shipValidator != null ? shipValidator.LatestReport : null;
                if (repS != null && repS.WeaponLogistics != null && repS.BlockToIndex.TryGetValue(block, out int sIdx))
                    sMods = repS.WeaponLogistics.GetShieldUpgradeModifiers(sIdx);
                float effShield = d.ShieldCapacity * Mathf.Max(0.5f, sMods.CapacityMultiplier);
                lines.Add($"Shield Pool: <color=#38bdf8><b>+{effShield:0}</b></color>");
                if (sMods.HasAnyUpgrade)
                    lines.Add($"<color=#818cf8><b>Shield Enhancers:</b> {sMods.ConnectedUpgradeCount} linked (x{sMods.CapacityMultiplier:0.##} Cap, x{sMods.RegenRateMultiplier:0.##} Regen, {sMods.DamageResistance * 100f:0}% Resist)</color>");
            }
            if (d.AmmoCapacity > 0f)
            {
                AmmoKind storageKind = WeaponLogisticsSolver.ResolveDepotOrConveyorKind(d);
                if (storageKind == AmmoKind.Cargo)
                {
                    bool unlinked = repAll != null && repAll.UnlinkedCargoHolds.Contains(block);
                    string linkTag = unlinked
                        ? " <color=#f87171>[UNLINKED — 0 USABLE CAP]</color>"
                        : " <color=#22d3ee>[LINKED TO BAY]</color>";
                    lines.Add($"Cargo Hold: <color=#22d3ee><b>+{d.AmmoCapacity:0}</b></color>{linkTag}");
                    lines.Add("<color=#94a3b8>Non-explosive storage. Must connect via Cargo Conveyor to a powered, unobstructed Exterior Cargo Bay.</color>");
                }
                else
                {
                    string storageLabel = storageKind == AmmoKind.Fuel ? "Fuel Tank (Fusion Fuel)" : $"Magazine ({storageKind})";
                    lines.Add($"{storageLabel}: <color=#fbbf24><b>+{d.AmmoCapacity:0}</b></color>");
                }
            }
            if (d.IsAmmoConveyor)
            {
                AmmoKind pipeKind = WeaponLogisticsSolver.ResolveDepotOrConveyorKind(d);
                string pipeLabel = pipeKind == AmmoKind.Fuel
                    ? "Fuel Conduit Pipe"
                    : (pipeKind == AmmoKind.Cargo ? "Cargo Conveyor" : $"Ammo Feeder ({pipeKind})");
                lines.Add($"{pipeLabel}: <color=#cbd5e1>Fragile, Non-Explosive</color>");
            }
            if (d.IsCargoBay)
            {
                bool doorBlocked = false;
                if (repAll != null)
                {
                    for (int bi = 0; bi < repAll.BlockedCargoBays.Count; bi++)
                    {
                        if (repAll.BlockedCargoBays[bi].Thruster == block) { doorBlocked = true; break; }
                    }
                }
                string doorStatus = doorBlocked
                    ? "<color=#f87171><b>OBSTRUCTED! Clear 4 cells in front (+Z)</b></color>"
                    : "<color=#4ade80><b>CLEAR (+Z exterior bay)</b></color>";
                lines.Add($"Exterior Cargo / Construction Bay: {doorStatus}");

                AmmoClusterInfo linkedCargo = null;
                if (repAll?.WeaponLogistics != null && hoveredBlockIdx >= 0)
                    repAll.WeaponLogistics.CargoBayToCluster.TryGetValue(hoveredBlockIdx, out linkedCargo);
                if (linkedCargo != null)
                    lines.Add($"Linked Cargo Network: <color=#22d3ee><b>{linkedCargo.TotalCapacity:0} Cargo</b></color>");
                else
                    lines.Add("Linked Cargo Network: <color=#fbbf24><b>NO CARGO HOLD LINKED</b></color>");
                lines.Add("<color=#94a3b8>Rotate (+Z) forcefield door to exterior hull; connect Cargo Holds via Cargo Conveyor.</color>");
            }
            if (d.IsMultistructureHub)
            {
                string hubLabel = d.UpgradeTarget switch
                {
                    BlockUpgradeTarget.Shield => "Shield Multistructure Hub",
                    BlockUpgradeTarget.Engine => "Thruster Manifold Hub",
                    BlockUpgradeTarget.Reactor => "Reactor Manifold Hub",
                    _ => "Energy Weapon Base Hub"
                };
                string hubDesc = d.UpgradeTarget switch
                {
                    BlockUpgradeTarget.Shield => "links Shield Generators & Shield Upgrades",
                    BlockUpgradeTarget.Engine => "links Thrusters & Propulsion Enhancers",
                    BlockUpgradeTarget.Reactor => "links Reactors & Reactor Upgrades",
                    _ => "links Energy Guns & Upgrades"
                };
                lines.Add($"<color=#22d3ee><b>{hubLabel}</b></color> ({hubDesc})");
            }
            if (!d.IsMultistructureHub && d.UpgradeTarget == BlockUpgradeTarget.Weapon && d.UpgradeStat != WeaponUpgradeStat.None)
            {
                float cap = WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(d);
                string capStr = cap > 0.01f ? $" (max +{cap:0.##})" : "";
                string bonusTxt = d.UpgradeStat == WeaponUpgradeStat.ArmorPenetration
                    ? $"+{d.UpgradeBonusValue:0} AP & +20% Hull Mult"
                    : $"+{d.UpgradeBonusValue * 100f:0}% {d.UpgradeStat}{capStr}";
                lines.Add($"Weapon Upgrade: <color=#c084fc><b>{bonusTxt}</b></color> (+{d.UpgradeShotPowerMultiplier * 100f:0}% Shot Power)");
            }
            if (!d.IsMultistructureHub && d.UpgradeTarget == BlockUpgradeTarget.Shield && d.ShieldUpgradeStat != ShieldUpgradeStat.None)
            {
                float cap = WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(d);
                string bonusTxt = d.ShieldUpgradeStat switch
                {
                    ShieldUpgradeStat.Capacity => $"+{d.UpgradeBonusValue * 100f:0}% Shield Capacity{(cap > 0.01f ? $" (max +{cap:0})" : "")}",
                    ShieldUpgradeStat.RechargeRate => $"+{d.UpgradeBonusValue * 100f:0}% Recharge{(cap > 0.01f ? $" (max +{cap:0}/s)" : "")} & -14% Delay",
                    ShieldUpgradeStat.DamageResistance => $"+{d.UpgradeBonusValue * 100f:0}% Shield Damage Resistance",
                    ShieldUpgradeStat.FastReboot => $"-{d.UpgradeBonusValue * 100f:0}% Shatter Reboot Threshold & +20% Regen",
                    _ => d.ShieldUpgradeStat.ToString()
                };
                lines.Add($"Shield Upgrade: <color=#818cf8><b>{bonusTxt}</b></color>");
            }
            if (!d.IsMultistructureHub && d.UpgradeTarget == BlockUpgradeTarget.Engine && d.ThrusterUpgradeStat != ThrusterUpgradeStat.None)
            {
                float cap = WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(d);
                string bonusTxt = d.ThrusterUpgradeStat switch
                {
                    ThrusterUpgradeStat.ThrustBoost => $"+{d.UpgradeBonusValue * 100f:0}% Thrust{(cap > 0.01f ? $" (max +{cap:0} kN)" : "")}",
                    ThrusterUpgradeStat.RampUpSpeed => $"-{d.UpgradeBonusValue * 100f:0}% Spool Ramp-Up Time",
                    ThrusterUpgradeStat.Efficiency => $"+{d.UpgradeBonusValue * 100f:0}% Thrust{(cap > 0.01f ? $" (max +{cap:0} kN)" : "")} & -{d.HeatDissipation:0} Heat",
                    ThrusterUpgradeStat.VectorTorque => $"+{d.UpgradeBonusValue:0} kN·m Vector Turn Torque",
                    _ => d.ThrusterUpgradeStat.ToString()
                };
                lines.Add($"Thruster Upgrade: <color=#f59e0b><b>{bonusTxt}</b></color>");
            }
            if (!d.IsMultistructureHub && d.UpgradeTarget == BlockUpgradeTarget.Reactor && d.ReactorUpgradeStat != ReactorUpgradeStat.None)
            {
                float cap = WeaponLogisticsSolver.ResolveEffectiveMaxFlatGain(d);
                string bonusTxt = d.ReactorUpgradeStat switch
                {
                    ReactorUpgradeStat.PowerOutput => $"+{d.UpgradeBonusValue * 100f:0}% Power{(cap > 0.01f ? $" (max +{cap:0} MW)" : "")}",
                    ReactorUpgradeStat.HeatCooling => $"-{d.UpgradeBonusValue * 100f:0}% Reactor Heat{(cap > 0.01f ? $" (max -{cap:0})" : "")} & +{d.HeatDissipation:0} Cooling",
                    ReactorUpgradeStat.Containment => $"+{d.UpgradeBonusValue * 100f:0}% Reactor HP{(cap > 0.01f ? $" (max +{cap:0} HP)" : "")} & -15% Blast Radius",
                    _ => d.ReactorUpgradeStat.ToString()
                };
                lines.Add($"Reactor Upgrade: <color=#2dd4bf><b>{bonusTxt}</b></color>");
            }

            // Explicit visual connection status for ANY Multistructure Hub or Enhancer block
            if (WeaponLogisticsSolver.IsEnhancerOrHubBlock(d))
            {
                ShipStatsReport repE = shipValidator != null ? shipValidator.LatestReport : null;
                int hostCount = 0;
                if (repE != null && repE.WeaponLogistics != null && repE.BlockToIndex.TryGetValue(block, out int eIdx))
                {
                    hostCount = repE.WeaponLogistics.GetEnhancerHostCount(eIdx);
                }

                string targetName = d.UpgradeTarget switch
                {
                    BlockUpgradeTarget.Weapon => "Energy Weapon",
                    BlockUpgradeTarget.Shield => "Shield Generator",
                    BlockUpgradeTarget.Engine => "Thruster",
                    BlockUpgradeTarget.Reactor => "Reactor",
                    _ => "System"
                };

                if (hostCount > 0)
                {
                    float sharePct = 100f / hostCount;
                    string shareTxt = hostCount > 1 ? $" ({sharePct:0}% eff. each)" : "";
                    lines.Add($"Link Status: <color=#4ade80><b>CONNECTED to {hostCount} {targetName}(s){shareTxt}</b></color>");
                }
                else
                {
                    string fixHint = d.IsMultistructureHub
                        ? $"Place adjacent to a {targetName}"
                        : $"Attach to a {targetName} Hub linked to a {targetName}";
                    lines.Add($"Link Status: <color=#f87171><b>UNCONNECTED — {fixHint}!</b></color>");
                }
            }
            float effHeatGen = Mathf.Max(0f, d.HeatGeneration - hoveredRMods.HeatReduction);
            if (d.HeatGeneration > 0f)
                lines.Add($"Heat Gen: <color=#fb923c><b>+{effHeatGen:0.#}</b></color>{(hoveredRMods.HeatReduction > 0.1f ? $" <color=#2dd4bf>(-{hoveredRMods.HeatReduction:0.#} cooled)</color>" : "")}");

            if (d.WeaponDefinition != null)
            {
                WeaponDefinitionSO w = d.WeaponDefinition;
                ShipStatsReport rep = shipValidator != null ? shipValidator.LatestReport : null;
                WeaponUpgradeModifiers mods = WeaponUpgradeModifiers.Identity;
                AmmoClusterInfo linkedAmmo = null;
                if (rep != null && rep.WeaponLogistics != null && rep.BlockToIndex.TryGetValue(block, out int bIdx))
                {
                    mods = rep.WeaponLogistics.GetUpgradeModifiers(bIdx);
                    rep.WeaponLogistics.WeaponToAmmoCluster.TryGetValue(bIdx, out linkedAmmo);
                }

                AmmoKind reqAmmo = WeaponLogisticsSolver.ResolveWeaponAmmoKind(d);
                string mountTag = d.HasGunBase
                    ? "Turret + Gun Base"
                    : (w.IsFixedArc ? $"Fixed Casemate (±{w.EffectiveMaxYawDeg:0}°)" : "Turret");
                lines.Add($"<color=#fb923c><b>Weapon ({w.Archetype}) — {mountTag}</b></color>");
                if (d.HasGunBase)
                    lines.Add("<color=#94a3b8>Feed power/ammo/hub into lower Gun Base block.</color>");
                if (reqAmmo != AmmoKind.None)
                {
                    if (linkedAmmo != null)
                        lines.Add($"Ammo Port ({reqAmmo}): <color=#4ade80><b>FED ({linkedAmmo.TotalCapacity:0} cap)</b></color>");
                    else
                        lines.Add($"Ammo Port ({reqAmmo}): <color=#f87171><b>NO FEED — CANNOT FIRE!</b></color>");
                }

                float effDmg = w.BaseDamage * mods.DamageMultiplier;
                float effRange = w.Range * mods.RangeMultiplier;
                float effCd = w.FireCooldownSeconds / Mathf.Max(0.25f, mods.FireRateMultiplier);
                float effAp = w.ArmorPenetration + mods.BonusArmorPenetration;
                float effHull = w.HullMultiplier + mods.BonusHullMultiplier;
                float effShotPwr = w.PowerCostPerShot * mods.ShotPowerCostMultiplier;

                int burstCount = Mathf.Max(1, w.BurstCount);
                float ammoPerSec = (w.AmmoCostPerShot * burstCount) / Mathf.Max(0.05f, effCd);
                string ammoCostTxt = w.AmmoCostPerShot > 0.01f
                    ? $"{w.AmmoCostPerShot * burstCount:0} {reqAmmo} ({ammoPerSec:0.#}/s)"
                    : "0 Ammo";
                lines.Add($"Dmg: <b>{effDmg:0}</b>  |  Range: <b>{effRange:0}m</b>  |  Reload: <b>{effCd:0.##}s</b>");
                lines.Add($"AP: <b>{effAp:0}</b>  |  Shield x<b>{w.ShieldMultiplier:0.##}</b>  |  Hull x<b>{effHull:0.##}</b>");
                lines.Add($"Track: <b>{w.TrackingDegPerSec:0}°/s</b>  |  Shot: <b>{effShotPwr * burstCount:0} MW / {ammoCostTxt}</b>");
                if (mods.HasAnyUpgrade)
                    lines.Add($"<color=#c084fc><b>Multistructure:</b> {mods.ConnectedUpgradeCount} active upgrade(s) linked!</color>");
                if (validationVisualizer != null && validationVisualizer.IsShowingTurretLos)
                    lines.Add($"Firing Arc LOS: <b>{validationVisualizer.LastTurretClearPercent:0}% Clear</b>");
            }

            if (d.IsVolatile)
                lines.Add("<color=#f87171><b>[VOLATILE]</b> Protect inside armored citadel!</color>");
            lines.Add("<size=11><color=#64748b>Middle-Click to copy & build this block</color></size>");

            // Dynamically measure exact wrapped height so zero text is ever clipped!
            float width = 355f;
            float contentW = width - 24f;
            float measuredH = 22f;
            for (int i = 0; i < lines.Count; i++)
            {
                measuredH += _richLabelStyle.CalcHeight(new GUIContent($"<size=12>{lines[i]}</size>"), contentW) + 3f;
            }
            float height = Mathf.Min(measuredH + 6f, vHeight - 240f);
            mx = Mathf.Clamp(mx, 10f, vWidth - width - 10f);
            my = Mathf.Clamp(my, 90f, vHeight - height - 150f);

            Rect tipRect = new Rect(mx, my, width, height);
            GUI.Box(tipRect, "", _tooltipStyle);
            GUILayout.BeginArea(new Rect(tipRect.x + 12f, tipRect.y + 10f, contentW, tipRect.height - 16f));
            for (int i = 0; i < lines.Count; i++)
                GUILayout.Label($"<size=12>{lines[i]}</size>", _richLabelStyle);
            GUILayout.EndArea();
        }

        private void DrawCableTierButton(CableTier tier, float width)
        {
            bool active = editorController.ActiveCableTier == tier;
            Color prev = GUI.backgroundColor;
            Color tierCol = tier == CableTier.None ? new Color(0.85f, 0.3f, 0.3f) : CableTierInfo.GetColor(tier);
            GUI.backgroundColor = active ? tierCol : Color.Lerp(Color.gray, tierCol, 0.35f);

            string text = tier == CableTier.None ? "Erase Cable" : CableTierInfo.GetShortName(tier);
            if (active) text = $"● {text}";

            if (GUILayout.Button(text, GUILayout.Width(width), GUILayout.Height(26)))
            {
                editorController.SetActiveCableTier(tier);
            }
            GUI.backgroundColor = prev;
        }

        private void DrawLoadBlueprintModal(float vWidth)
        {
            Rect rect = new Rect((vWidth - 440f) * 0.5f, 110f, 440f, 360f);
            ActivePanelRects.Add(rect);

            GUILayout.BeginArea(rect, _panelStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("<color=#7dd3fc>LOAD / MANAGE SAVED BLUEPRINTS</color>", _headerStyle);
            if (GUILayout.Button("X", GUILayout.Width(30), GUILayout.Height(24))) _showLoadModal = false;
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            _loadScrollPos = GUILayout.BeginScrollView(_loadScrollPos);

            if (_savedBlueprints.Count == 0)
            {
                GUILayout.Label("No saved blueprints found in persistentDataPath.", _richLabelStyle);
            }
            else
            {
                for (int i = 0; i < _savedBlueprints.Count; i++)
                {
                    ShipBlueprint bp = _savedBlueprints[i];
                    GUILayout.BeginHorizontal();

                    if (GUILayout.Button($"{bp.ShipName} ({bp.ShipClass}, {bp.Blocks.Count} blocks)", GUILayout.Height(28)))
                    {
                        string targetName = bp.ShipName;
                        _shipNameInput = targetName;
                        _showLoadModal = false;
                        editorController.LoadBlueprint(bp, allowProgressive: true, onCompleted: () => ShowToast($"Loaded '{targetName}'."));
                    }

                    Color prevBg = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.92f, 0.28f, 0.28f);
                    if (GUILayout.Button("Del", GUILayout.Width(44), GUILayout.Height(28)))
                    {
                        DeleteSavedBlueprintFromModalAsync(bp);
                    }
                    GUI.backgroundColor = prevBg;

                    GUILayout.EndHorizontal();
                }
            }

            if (_templateBlueprints.Count > 0)
            {
                GUILayout.Space(8);
                GUILayout.Label("<color=#fbbf24><b>BUILT-IN TEMPLATES (STAR DESTROYER & AI)</b></color>", _richLabelStyle);
                for (int i = 0; i < _templateBlueprints.Count; i++)
                {
                    ShipBlueprint bp = _templateBlueprints[i];
                    if (GUILayout.Button($"{bp.ShipName} ({bp.ShipClass}, {bp.Blocks.Count} blocks)", GUILayout.Height(28)))
                    {
                        // Load as a fresh editable copy so saving creates a player blueprint
                        ShipBlueprint editableCopy = bp.Clone(generateNewId: true);
                        string targetName = editableCopy.ShipName;
                        _shipNameInput = targetName;
                        _showLoadModal = false;
                        editorController.LoadBlueprint(editableCopy, allowProgressive: true, onCompleted: () => ShowToast($"Loaded template '{targetName}'."));
                    }
                }
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawSelectionActionBar(float vWidth, float vHeight)
        {
            float barW = Mathf.Min(760f, vWidth - 360f);
            Rect rect = new Rect(12f, vHeight - 230f, barW, 38f);
            ActivePanelRects.Add(rect);

            GUILayout.BeginArea(rect, _panelStyle);
            GUILayout.BeginHorizontal();

            int selCount = editorController.SelectedBlockCount;
            int copyCount = editorController.CopiedBlockCount;

            string statusTxt;
            if (editorController.IsPastingClipboard)
                statusTxt = $"<color=#38bdf8><b>PASTE ({copyCount}):</b> Click to stamp  |  R/T/G Rotate  |  L: Lock & Nudge</color>";
            else if (editorController.HasBoxCorner1)
                statusTxt = "<color=#fbbf24><b>BOX SELECT:</b> Click 2nd corner...</color>";
            else if (editorController.IsBoxSelectArmed)
                statusTxt = "<color=#fbbf24><b>BOX SELECT:</b> Click 1st corner...</color>";
            else
                statusTxt = $"<color=#7dd3fc><b>SELECT ({selCount}):</b></color> Click blocks or Shift+Click 2 corners";

            GUILayout.Label($"<size=12>{statusTxt}</size>", _richLabelStyle, GUILayout.ExpandWidth(true));

            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = (editorController.IsBoxSelectArmed || editorController.HasBoxCorner1) ? new Color(1f, 0.72f, 0.18f) : prevBg;
            if (GUILayout.Button("Box Select", _buttonStyle, GUILayout.Width(82), GUILayout.Height(24)))
                editorController.ToggleBoxSelectArmed();
            GUI.backgroundColor = prevBg;

            GUI.enabled = selCount > 0;
            if (GUILayout.Button("Copy (Ctrl+C)", _buttonStyle, GUILayout.Width(96), GUILayout.Height(24)))
            {
                editorController.CopySelectedBlocks();
                ShowToast($"Copied {selCount} block(s). Press Ctrl+V or Paste to place.");
            }
            GUI.enabled = copyCount > 0;
            GUI.backgroundColor = editorController.IsPastingClipboard ? new Color(0.24f, 0.85f, 1f) : prevBg;
            if (GUILayout.Button($"Paste ({copyCount})", _buttonStyle, GUILayout.Width(84), GUILayout.Height(24)))
                editorController.StartPasteClipboard();
            GUI.backgroundColor = prevBg;

            GUI.enabled = selCount > 0;
            GUI.backgroundColor = new Color(0.88f, 0.30f, 0.28f);
            if (GUILayout.Button("Delete", _buttonStyle, GUILayout.Width(58), GUILayout.Height(24)))
                editorController.DeleteSelectedBlocks();
            GUI.backgroundColor = prevBg;

            if (GUILayout.Button("Clear", _buttonStyle, GUILayout.Width(52), GUILayout.Height(24)))
                editorController.ClearSelection();
            GUI.enabled = true;

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawModeButton(string label, EditorToolMode mode, float width)
        {
            Color prev = GUI.backgroundColor;
            if (editorController.ToolMode == mode)
                GUI.backgroundColor = mode switch
                {
                    EditorToolMode.Delete => new Color(1f, 0.35f, 0.35f),
                    EditorToolMode.Cable => new Color(0.95f, 0.72f, 0.18f),
                    EditorToolMode.Inspect => new Color(0.30f, 0.80f, 1.0f),
                    _ => new Color(0.35f, 0.9f, 0.55f)
                };

            if (GUILayout.Button(label, _buttonStyle, GUILayout.Width(width), GUILayout.Height(26)))
            {
                editorController.SetToolMode(mode);
            }
            GUI.backgroundColor = prev;
        }

        private async void SaveBlueprintAsync()
        {
            if (string.IsNullOrWhiteSpace(_shipNameInput))
            {
                ShowToast("Please enter a ship name before saving!");
                return;
            }
            string cleanName = _shipNameInput.Trim();
            var (ok, message) = await editorController.SaveCurrentBlueprintAsync(cleanName);
            ShowToast(message);
            if (ok)
            {
                var metaHud = FindAnyObjectByType<ShipyardMetaHUD>();
                if (metaHud != null) _ = metaHud.RefreshSavedBlueprintsAsync();
            }
        }

        private async void DeleteCurrentBlueprintAsync()
        {
            string id = editorController.CurrentLoadedBlueprintId;
            if (string.IsNullOrEmpty(id)) return;

            string deletedName = _shipNameInput;
            if (await editorController.DeleteBlueprintAsync(id))
            {
                editorController.ResetShip();
                ShowToast($"Deleted blueprint '{deletedName}'.");
                var metaHud = FindAnyObjectByType<ShipyardMetaHUD>();
                if (metaHud != null) _ = metaHud.RefreshSavedBlueprintsAsync();
            }
        }

        private async void DeleteSavedBlueprintFromModalAsync(ShipBlueprint bp)
        {
            if (bp == null) return;
            if (await editorController.DeleteBlueprintAsync(bp.BlueprintId))
            {
                _savedBlueprints.Remove(bp);
                ShowToast($"Deleted '{bp.ShipName}'.");
                var metaHud = FindAnyObjectByType<ShipyardMetaHUD>();
                if (metaHud != null) _ = metaHud.RefreshSavedBlueprintsAsync();
            }
        }

        private void DrawBlueprintLoadProgressOverlay(float vWidth, float vHeight)
        {
            float w = 460f;
            float h = 84f;
            Rect box = new Rect((vWidth - w) * 0.5f, (vHeight - h) * 0.5f, w, h);
            ActivePanelRects.Add(box);

            GUI.Box(box, "", _panelStyle);
            GUI.Label(new Rect(box.x + 16f, box.y + 12f, w - 32f, 24f),
                $"<color=#7dd3fc><b>{editorController.BlueprintLoadStatus}</b></color>", _richLabelStyle);

            Rect barBg = new Rect(box.x + 16f, box.y + 44f, w - 32f, 20f);
            Color prev = GUI.color;
            GUI.color = new Color(0.10f, 0.14f, 0.22f, 0.95f);
            GUI.DrawTexture(barBg, Texture2D.whiteTexture);

            float fillW = Mathf.Clamp01(editorController.BlueprintLoadProgress) * barBg.width;
            GUI.color = new Color(0.18f, 0.78f, 0.98f, 1f);
            GUI.DrawTexture(new Rect(barBg.x, barBg.y, fillW, barBg.height), Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private async void OpenLoadModalAsync()
        {
            _savedBlueprints = await editorController.Repository.GetPlayerBlueprintsAsync();
            _templateBlueprints = await editorController.Repository.GetEnemyFleetsAsync();
            _showLoadModal = true;
        }

        private static string FormatShortBlockName(string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return "Block";
            // Trim trailing dimension suffix like "_1x1x1" or "_2x1x1" since dimensions are shown on line 2
            int lastUnderscore = displayName.LastIndexOf('_');
            if (lastUnderscore > 0 && displayName.IndexOf('x', lastUnderscore) > lastUnderscore)
            {
                return displayName.Substring(0, lastUnderscore);
            }
            return displayName;
        }

        private static Rect GetPalettePreviewUV(BlockDefinitionSO def)
        {
            if (!ProceduralBlockMesh.UsesDirectionalAtlas(def))
                return new Rect(0f, 0f, 1f, 1f);

            string id = (def.BlockId ?? string.Empty).ToLowerInvariant();
            // Engine: show Back (-Z) glowing ion nozzle (top-right quadrant)
            if (id.Contains("engine") || def.Category == BlockCategory.Engine)
                return new Rect(0.51f, 0.51f, 0.48f, 0.48f);

            // Shield & Turrets: show Top (+Y) hex projector / turret ring (bottom-left quadrant)
            if (id.Contains("shield") || id.Contains("turret") || def.Category == BlockCategory.Shield || def.Category == BlockCategory.Weapon)
                return new Rect(0.01f, 0.01f, 0.48f, 0.48f);

            // Cockpit, Reactor, Ammo: show Front (+Z) iconic face (top-left quadrant)
            return new Rect(0.01f, 0.51f, 0.48f, 0.48f);
        }

        private static bool ColorsClose(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.03f && Mathf.Abs(a.g - b.g) < 0.03f && Mathf.Abs(a.b - b.b) < 0.03f;

        private static Texture2D MakeBorderedTex(Color fill, Color border)
        {
            const int size = 16;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x == 0 || y == 0 || x == size - 1 || y == size - 1;
                    cols[y * size + x] = isBorder ? border : fill;
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            return tex;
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