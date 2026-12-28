using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using VoxelStarship.AI;
using VoxelStarship.Core;

namespace VoxelStarship.UI
{
    public class SkirmishHUD : MonoBehaviour
    {
        private const float ReferenceHeight = 900f;
        private const float UiScaleMultiplier = 1.15f;

        [SerializeField] private SkirmishManager skirmishManager;
        [SerializeField] private string shipEditorSceneName = "ShipEditorScene";

        private static readonly List<Rect> s_ActivePanelRects = new List<Rect>();

        private void Awake()
        {
            if (skirmishManager == null)
                skirmishManager = FindAnyObjectByType<SkirmishManager>();
        }

        private static float GetUiScale() => (Screen.height / ReferenceHeight) * UiScaleMultiplier;

        public static bool IsPointerOverUI(Vector2 mouseScreenPos)
        {
            if (ShipAutopsyModal.IsOpen) return true;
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
            if (skirmishManager == null) return;

            if (Event.current.type == EventType.Repaint)
                s_ActivePanelRects.Clear();

            float scale = GetUiScale();
            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

            float vw = Screen.width / scale;
            float vh = Screen.height / scale;

            DrawTopStatusBar(vw);

            if (!ShipAutopsyModal.IsOpen && (skirmishManager.State == SkirmishState.Victory || skirmishManager.State == SkirmishState.Defeat))
                DrawPostBattleSummary(vw, vh);

            GUI.matrix = prevMatrix;
        }

        private void DrawTopStatusBar(float vw)
        {
            float w = 560f;
            Rect bar = new Rect((vw - w) * 0.5f, 10f, w, 38f);
            RegisterRect(bar);

            var t = skirmishManager.Telemetry;
            int mins = Mathf.FloorToInt(t.durationSeconds / 60f);
            int secs = Mathf.FloorToInt(t.durationSeconds % 60f);

            GUI.Box(bar, "");
            GUILayout.BeginArea(new Rect(bar.x + 10f, bar.y + 6f, bar.width - 20f, bar.height - 10f));
            GUILayout.BeginHorizontal();

            GUILayout.Label($"<b>{t.waveName}</b>", GUILayout.Width(195f));
            GUILayout.Label($"Allies: <b>{skirmishManager.PlayerShipsAlive}</b>  vs  Enemies: <b>{skirmishManager.EnemyShipsAlive}</b>", GUILayout.Width(175f));
            GUILayout.Label($"{mins:00}:{secs:00}", GUILayout.Width(48f));

            if (GUILayout.Button("Shipyard", GUILayout.Width(95f)))
            {
                PlayerProfileManager.Instance.SaveProfileImmediate();
                SceneManager.LoadScene(shipEditorSceneName);
            }

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawPostBattleSummary(float vw, float vh)
        {
            bool victory = skirmishManager.State == SkirmishState.Victory;
            var t = skirmishManager.Telemetry;

            float w = 480f;
            float h = 360f;
            Rect modal = new Rect((vw - w) * 0.5f, (vh - h) * 0.5f, w, h);
            RegisterRect(modal);

            GUI.Box(modal, victory ? "=== VICTORY ===" : "=== DEFEAT ===");

            GUILayout.BeginArea(new Rect(modal.x + 18f, modal.y + 34f, modal.width - 36f, modal.height - 48f));

            GUILayout.Label($"<b>Operation:</b> {t.waveName}");
            GUILayout.Label($"<b>Battle Duration:</b> {Mathf.FloorToInt(t.durationSeconds / 60f):00}:{Mathf.FloorToInt(t.durationSeconds % 60f):00}");
            GUILayout.Space(8f);

            GUILayout.BeginVertical("box");
            GUILayout.Label($"Allied Ships Lost: <b>{t.playerShipsLost} / {t.playerShipsDeployed}</b>");
            GUILayout.Label($"Enemy Ships Destroyed: <b>{t.enemyShipsDestroyed} / {t.enemyShipsSpawned}</b>");
            GUILayout.Label($"Damage Dealt: <b>{Mathf.RoundToInt(t.playerDamageDealt):N0}</b>  (Taken: {Mathf.RoundToInt(t.enemyDamageDealt):N0})");
            GUILayout.Label($"Ammo Consumed: <b>{Mathf.RoundToInt(t.playerAmmoConsumed):N0}</b>");
            GUILayout.EndVertical();

            GUILayout.Space(8f);

            GUILayout.BeginVertical("box");
            GUILayout.Label(victory ? "<b>Victory Resource Bounty:</b>" : "<b>Salvage Recovered:</b>");
            GUILayout.Label($"+{t.rewardGranted.Steel} Steel   +{t.rewardGranted.Copper} Copper   +{t.rewardGranted.Titanium} Titanium   +{t.rewardGranted.Uranium} Uranium");
            GUILayout.EndVertical();

            GUILayout.FlexibleSpace();

            Color prevAutoBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.92f, 0.48f, 0.18f);
            if (GUILayout.Button("Inspect 3D Ship Autopsy & Damage Timeline", GUILayout.Height(30f)))
            {
                ShipAutopsyModal.EnsureInstance().Open();
            }
            GUI.backgroundColor = prevAutoBg;

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            if (victory && t.waveNumber < 4)
            {
                GUI.backgroundColor = new Color(0.22f, 0.72f, 0.35f);
                if (GUILayout.Button($"Next Wave (Wave {t.waveNumber + 1})", GUILayout.Height(34f)))
                {
                    _ = skirmishManager.StartSkirmishAsync(t.waveNumber + 1);
                }
                GUI.backgroundColor = Color.white;
            }

            if (GUILayout.Button("Rematch", GUILayout.Height(34f)))
            {
                _ = skirmishManager.StartSkirmishAsync(t.waveNumber);
            }

            if (GUILayout.Button("Return to Ship Editor", GUILayout.Height(34f)))
            {
                PlayerProfileManager.Instance.SaveProfileImmediate();
                SceneManager.LoadScene(shipEditorSceneName);
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        private static void RegisterRect(Rect r)
        {
            if (Event.current.type == EventType.Repaint)
                s_ActivePanelRects.Add(r);
        }
    }
}