using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using VoxelStarship.AI;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.UI
{
    public class ShipyardMetaHUD : MonoBehaviour
    {
        private const float ReferenceHeight = 900f;
        private const float UiScaleMultiplier = 1.15f;

        [Header("Scene References")]
        [SerializeField] private ShipGrid shipGrid;
        [SerializeField] private ShipValidator shipValidator;
        [SerializeField] private ShipEditorHUD shipEditorHUD;
        [SerializeField] private ShipyardBoundsVisualizer boundsVisualizer;
        [SerializeField] private BlockCatalogSO blockCatalog;
        [SerializeField] private string combatSceneName = "CombatArenaScene";

        private static readonly List<Rect> s_ActivePanelRects = new List<Rect>();

        private bool _drawerOpen;
        private int _activeTab; // 0 = Build & Queue, 1 = Active Hangar, 2 = Shipyard Upgrades
        private Vector2 _scrollPos;
        private IBlueprintRepository _repository;
        private List<ShipBlueprint> _savedBlueprints = new List<ShipBlueprint>();
        private string _statusToast;
        private float _statusToastTimer;
        private GUIStyle _metaBarStyle;
        private GUIStyle _metaButtonStyle;
        private Texture2D _metaBgTex;
        private Texture2D _metaBtnTex;
        private Texture2D _metaBtnHoverTex;

        private void Awake()
        {
            if (shipGrid == null) shipGrid = FindAnyObjectByType<ShipGrid>();
            if (shipValidator == null) shipValidator = FindAnyObjectByType<ShipValidator>();
            if (shipEditorHUD == null) shipEditorHUD = FindAnyObjectByType<ShipEditorHUD>();
            if (boundsVisualizer == null) boundsVisualizer = FindAnyObjectByType<ShipyardBoundsVisualizer>();
            if (blockCatalog == null && shipGrid != null) blockCatalog = shipGrid.Catalog;

            _repository = new LocalBlueprintRepository();
        }

        private async void Start()
        {
            var profile = PlayerProfileManager.Instance;
            profile.OnShipyardBoundsUpgraded += ApplyBoundsToGrid;

            ApplyBoundsToGrid(profile.GetCurrentShipyardBounds());

            await RefreshSavedBlueprintsAsync();
            profile.EnsureStarterHangarIfEmpty(_savedBlueprints);
        }

        private void OnDisable()
        {
            s_ActivePanelRects.Clear();
        }

        private void OnDestroy()
        {
            if (PlayerProfileManager.Instance != null)
                PlayerProfileManager.Instance.OnShipyardBoundsUpgraded -= ApplyBoundsToGrid;
            if (_metaBgTex != null) Destroy(_metaBgTex);
            if (_metaBtnTex != null) Destroy(_metaBtnTex);
            if (_metaBtnHoverTex != null) Destroy(_metaBtnHoverTex);
        }

        private void EnsureMetaStyles()
        {
            if (_metaBarStyle != null) return;
            _metaBgTex = MakeBorderedTex(new Color(0.06f, 0.09f, 0.14f, 0.92f), new Color(0.22f, 0.48f, 0.68f, 0.55f));
            _metaBtnTex = MakeBorderedTex(new Color(0.13f, 0.18f, 0.26f, 0.96f), new Color(0.28f, 0.42f, 0.58f, 0.55f));
            _metaBtnHoverTex = MakeBorderedTex(new Color(0.18f, 0.27f, 0.38f, 0.98f), new Color(0.38f, 0.76f, 0.98f, 0.85f));

            _metaBarStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = _metaBgTex, textColor = Color.white },
                border = new RectOffset(2, 2, 2, 2)
            };
            _metaButtonStyle = new GUIStyle(GUI.skin.button)
            {
                normal = { background = _metaBtnTex, textColor = new Color(0.92f, 0.96f, 1f, 1f) },
                hover = { background = _metaBtnHoverTex, textColor = Color.white },
                active = { background = _metaBtnHoverTex, textColor = Color.white },
                border = new RectOffset(2, 2, 2, 2),
                fontSize = 12,
                fontStyle = FontStyle.Bold
            };
        }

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

        private void Update()
        {
            if (_statusToastTimer > 0f)
                _statusToastTimer -= Time.unscaledDeltaTime;
        }

        private void ApplyBoundsToGrid(BoundsInt bounds)
        {
            if (shipGrid != null)
                shipGrid.SetShipyardBounds(bounds);

            if (boundsVisualizer != null)
                boundsVisualizer.SendMessage("RefreshBounds", SendMessageOptions.DontRequireReceiver);
        }

        public async System.Threading.Tasks.Task RefreshSavedBlueprintsAsync()
        {
            _savedBlueprints = await _repository.GetPlayerBlueprintsAsync();
        }

        private static float GetUiScale() =>
            Mathf.Clamp((Screen.height / ReferenceHeight) * UiScaleMultiplier, 0.75f, 3.5f);

        public static bool IsPointerOverUI(Vector2 mouseScreenPos)
        {
            float scale = GetUiScale();
            if (scale <= 0.001f) return false;
            Vector2 guiPos = new Vector2(mouseScreenPos.x / scale, (Screen.height - mouseScreenPos.y) / scale);
            for (int i = 0; i < s_ActivePanelRects.Count; i++)
            {
                if (s_ActivePanelRects[i].Contains(guiPos))
                    return true;
            }
            return false;
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.Repaint)
                s_ActivePanelRects.Clear();

            EnsureMetaStyles();

            float scale = GetUiScale();
            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            float vw = Screen.width / scale;
            float vh = Screen.height / scale;

            DrawMetaTopBar(vw);

            if (_drawerOpen)
                DrawShipyardModal(vw, vh);

            if (_statusToastTimer > 0f && !string.IsNullOrEmpty(_statusToast))
            {
                Rect toastRect = new Rect(10f, 108f, 440f, 30f);
                GUI.Box(toastRect, _statusToast);
            }

            GUI.matrix = prevMatrix;
        }

        private void DrawMetaTopBar(float vw)
        {
            var profile = PlayerProfileManager.Instance;
            var res = profile.Data.resources;

            // Positioned cleanly below ShipEditorHUD's 2-row top toolbar (y=8..82) and left of Right Stats panel
            float maxW = Mathf.Max(520f, vw - 345f);
            Rect barRect = new Rect(10f, 90f, Mathf.Min(780f, maxW), 36f);
            RegisterRect(barRect);

            GUI.Box(barRect, "", _metaBarStyle);
            GUILayout.BeginArea(new Rect(barRect.x + 10f, barRect.y + 5f, barRect.width - 20f, barRect.height - 8f));
            GUILayout.BeginHorizontal();

            GUILayout.Label($"<color=#cbd5e1><b>Fe:</b> {res.Steel}   <b>Cu:</b> {res.Copper}   <b>Ti:</b> {res.Titanium}   <b>U:</b> {res.Uranium}</color>", GUILayout.Width(285f));

            string queueTag = profile.Data.constructionQueue.Count > 0
                ? $"<color=#fbbf24>Building ({Mathf.CeilToInt(profile.Data.constructionQueue[0].remainingSeconds)}s)</color>"
                : "<color=#94a3b8>Drydock Idle</color>";
            GUILayout.Label($"Hangar: <b>{profile.Data.activeHangar.Count}</b> | {queueTag}", GUILayout.Width(205f));

            if (GUILayout.Button(_drawerOpen ? "Close Shipyard" : "Shipyard & Hangar", _metaButtonStyle, GUILayout.Width(135f), GUILayout.Height(24f)))
            {
                _drawerOpen = !_drawerOpen;
                if (_drawerOpen) _ = RefreshSavedBlueprintsAsync();
            }

            GUI.backgroundColor = new Color(0.22f, 0.78f, 0.42f);
            if (GUILayout.Button("Launch Skirmish ->", _metaButtonStyle, GUILayout.Width(130f), GUILayout.Height(24f)))
            {
                LaunchCombatArena();
            }
            GUI.backgroundColor = Color.white;

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawShipyardModal(float vw, float vh)
        {
            float w = Mathf.Min(700f, vw - 360f);
            float h = Mathf.Min(520f, vh - 256f);
            Rect modalRect = new Rect(10f, 134f, Mathf.Max(520f, w), Mathf.Max(320f, h));
            RegisterRect(modalRect);

            GUI.Box(modalRect, "SHIPYARD & FLEET COMMAND");

            GUILayout.BeginArea(new Rect(modalRect.x + 12f, modalRect.y + 28f, modalRect.width - 24f, modalRect.height - 40f));

            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(_activeTab == 0, "Construct & Queue", "Button")) _activeTab = 0;
            if (GUILayout.Toggle(_activeTab == 1, $"Active Hangar ({PlayerProfileManager.Instance.Data.activeHangar.Count})", "Button")) _activeTab = 1;
            if (GUILayout.Toggle(_activeTab == 2, "Shipyard Upgrades", "Button")) _activeTab = 2;
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            _scrollPos = GUILayout.BeginScrollView(_scrollPos);

            switch (_activeTab)
            {
                case 0: DrawConstructionTab(); break;
                case 1: DrawHangarTab(); break;
                case 2: DrawUpgradesTab(); break;
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawConstructionTab()
        {
            var profile = PlayerProfileManager.Instance;
            BlockCatalogSO catalog = blockCatalog != null ? blockCatalog : (shipGrid != null ? shipGrid.Catalog : null);

            GUILayout.Label("<b>Active Construction Queue</b>");
            if (profile.Data.constructionQueue.Count == 0)
            {
                GUILayout.Label("<i>No ships currently under construction.</i>");
            }
            else
            {
                for (int i = 0; i < profile.Data.constructionQueue.Count; i++)
                {
                    var order = profile.Data.constructionQueue[i];
                    float pct = 1f - Mathf.Clamp01(order.remainingSeconds / Mathf.Max(0.1f, order.totalDurationSeconds));
                    GUILayout.BeginHorizontal("box");
                    GUILayout.Label($"#{i + 1} <b>{order.shipName}</b> ({order.shipClass}) - {Mathf.CeilToInt(order.remainingSeconds)}s ({Mathf.RoundToInt(pct * 100f)}%)");
                    if (GUILayout.Button("Cancel (Refund)", GUILayout.Width(120f)))
                    {
                        profile.CancelConstructionOrder(order.orderId);
                        ShowToast($"Canceled {order.shipName} and refunded resources.");
                        break;
                    }
                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.Space(10f);
            GUILayout.Label("<b>Build Current Editor Design</b>");
            if (shipGrid != null)
            {
                string shipName = shipEditorHUD != null && !string.IsNullOrWhiteSpace(shipEditorHUD.CurrentShipName)
                    ? shipEditorHUD.CurrentShipName.Trim()
                    : "Custom_Vessel";
                string shipClass = shipValidator != null && !string.IsNullOrWhiteSpace(shipValidator.LatestReport.EstimatedShipClass)
                    ? shipValidator.LatestReport.EstimatedShipClass
                    : "Corvette";

                ShipBlueprint currentBp = shipGrid.ExportBlueprint(shipName, "Player1", shipClass);
                var currentCost = PlayerProfileManager.ComputeBlueprintCost(currentBp, catalog, out float rawTime);
                float adjTime = profile.CalculateAdjustedBuildTime(rawTime);
                bool validDesign = shipValidator == null || shipValidator.LatestReport.CanSave;
                bool canBuild = validDesign && profile.CanAfford(currentCost) && currentBp.Blocks.Count > 0;

                GUILayout.BeginHorizontal("box");
                GUILayout.Label($"<b>{currentBp.ShipName}</b> ({currentBp.ShipClass}) | Fe {currentCost.Steel} Cu {currentCost.Copper} Ti {currentCost.Titanium} U {currentCost.Uranium} | {Mathf.CeilToInt(adjTime)}s");
                GUI.enabled = canBuild;
                if (GUILayout.Button(validDesign ? "Build Ship" : "Fix Errors", GUILayout.Width(100f)))
                {
                    if (profile.TryQueueShipConstruction(currentBp, currentCost, rawTime))
                        ShowToast($"Queued {currentBp.ShipName} ({Mathf.CeilToInt(adjTime)}s).");
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(10f);
            GUILayout.BeginHorizontal();
            GUILayout.Label("<b>Saved Blueprints</b>");
            if (GUILayout.Button("Refresh", GUILayout.Width(80f)))
                _ = RefreshSavedBlueprintsAsync();
            GUILayout.EndHorizontal();

            foreach (var bp in _savedBlueprints)
            {
                var cost = PlayerProfileManager.ComputeBlueprintCost(bp, catalog, out float rawTime);
                float adjTime = profile.CalculateAdjustedBuildTime(rawTime);
                bool canAfford = profile.CanAfford(cost);

                GUILayout.BeginHorizontal("box");
                GUILayout.Label($"<b>{bp.ShipName}</b> ({bp.ShipClass}) | Fe {cost.Steel} Cu {cost.Copper} Ti {cost.Titanium} U {cost.Uranium} | {Mathf.CeilToInt(adjTime)}s");
                GUI.enabled = canAfford;
                if (GUILayout.Button("Build Ship", GUILayout.Width(100f)))
                {
                    if (profile.TryQueueShipConstruction(bp, cost, rawTime))
                        ShowToast($"Queued {bp.ShipName}.");
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
        }

        private void DrawHangarTab()
        {
            var profile = PlayerProfileManager.Instance;
            BlockCatalogSO catalog = blockCatalog != null ? blockCatalog : (shipGrid != null ? shipGrid.Catalog : null);

            GUILayout.Label("<b>Target Skirmish Wave</b>");
            GUILayout.BeginHorizontal("box");
            for (int w = 1; w <= 4; w++)
            {
                bool selected = profile.Data.selectedSkirmishWave == w;
                if (GUILayout.Toggle(selected, $"Wave {w}", "Button"))
                    profile.Data.selectedSkirmishWave = w;
            }
            GUILayout.EndHorizontal();
            GUILayout.Label($"Selected: <b>{SkirmishManager.GetWaveName(profile.Data.selectedSkirmishWave)}</b> (Highest Cleared: Wave {profile.Data.highestWaveCleared})");

            GUILayout.Space(10f);
            GUILayout.Label("<b>Active Hangar Vessels</b> (Check ships to deploy into combat)");

            if (profile.Data.activeHangar.Count == 0)
            {
                GUILayout.Label("<i>Your hangar is empty. Construct a ship from the Construct & Queue tab.</i>");
                return;
            }

            for (int i = 0; i < profile.Data.activeHangar.Count; i++)
            {
                var ship = profile.Data.activeHangar[i];
                GUILayout.BeginHorizontal("box");

                bool newDeploy = GUILayout.Toggle(ship.isDeployed, "", GUILayout.Width(22f));
                if (newDeploy != ship.isDeployed)
                    profile.ToggleHangarDeployment(ship.hangarId);

                GUILayout.Label($"<b>{ship.shipName}</b> ({ship.shipClass}) - {(ship.isDeployed ? "DEPLOYED" : "Docked")}");

                if (GUILayout.Button("Scrap (+50%)", GUILayout.Width(100f)))
                {
                    var bp = PlayerProfileManager.DeserializeSnapshot(ship.blueprintJsonSnapshot);
                    var cost = PlayerProfileManager.ComputeBlueprintCost(bp, catalog, out _);
                    profile.ScrapHangarShip(ship.hangarId, cost);
                    ShowToast($"Scrapped {ship.shipName} for 50% salvage.");
                    break;
                }
                GUILayout.EndHorizontal();
            }
        }

        private void DrawUpgradesTab()
        {
            var profile = PlayerProfileManager.Instance;
            Vector3Int curSize = profile.GetCurrentShipyardBounds().size;

            GUILayout.BeginVertical("box");
            GUILayout.Label($"<b>Shipyard Max Volume (Lv {profile.Data.volumeUpgradeLevel}/{PlayerProfileManager.MaxUpgradeLevel})</b>");
            GUILayout.Label($"Current Drydock Bounds: {curSize.x} x {curSize.y} x {curSize.z} cells");
            if (profile.Data.volumeUpgradeLevel < PlayerProfileManager.MaxUpgradeLevel)
            {
                var nextSize = profile.GetNextVolumeSize();
                var cost = profile.GetVolumeUpgradeCost();
                GUILayout.Label($"Next Level: {nextSize.x} x {nextSize.y} x {nextSize.z} cells | Cost: Fe {cost.Steel} Cu {cost.Copper} Ti {cost.Titanium} U {cost.Uranium}");

                GUI.enabled = profile.CanAfford(cost);
                if (GUILayout.Button("Upgrade Drydock Volume", GUILayout.Width(200f)))
                {
                    if (profile.TryUpgradeShipyardVolume())
                        ShowToast($"Drydock expanded to {nextSize.x}x{nextSize.y}x{nextSize.z}!");
                }
                GUI.enabled = true;
            }
            else
            {
                GUILayout.Label("<b>MAX LEVEL REACHED (Dreadnought Drydock)</b>");
            }
            GUILayout.EndVertical();

            GUILayout.Space(10f);

            GUILayout.BeginVertical("box");
            GUILayout.Label($"<b>Shipyard Build Speed (Lv {profile.Data.buildSpeedUpgradeLevel}/{PlayerProfileManager.MaxUpgradeLevel})</b>");
            GUILayout.Label($"Current Speed Multiplier: {profile.GetBuildSpeedMultiplier():0.00}x");
            if (profile.Data.buildSpeedUpgradeLevel < PlayerProfileManager.MaxUpgradeLevel)
            {
                var cost = profile.GetBuildSpeedUpgradeCost();
                GUILayout.Label($"Next Level: {profile.GetNextBuildSpeedMultiplier():0.00}x | Cost: Fe {cost.Steel} Cu {cost.Copper} Ti {cost.Titanium} U {cost.Uranium}");

                GUI.enabled = profile.CanAfford(cost);
                if (GUILayout.Button("Upgrade Build Speed", GUILayout.Width(200f)))
                {
                    if (profile.TryUpgradeBuildSpeed())
                        ShowToast($"Shipyard build speed upgraded to {profile.GetBuildSpeedMultiplier():0.00}x!");
                }
                GUI.enabled = true;
            }
            else
            {
                GUILayout.Label("<b>MAX LEVEL REACHED</b>");
            }
            GUILayout.EndVertical();
        }

        private void LaunchCombatArena()
        {
            PlayerProfileManager.Instance.SaveProfileImmediate();
            SceneManager.LoadScene(combatSceneName);
        }

        private void ShowToast(string message)
        {
            _statusToast = message;
            _statusToastTimer = 3.0f;
        }

        private static void RegisterRect(Rect r)
        {
            if (Event.current.type == EventType.Repaint)
                s_ActivePanelRects.Add(r);
        }
    }
}