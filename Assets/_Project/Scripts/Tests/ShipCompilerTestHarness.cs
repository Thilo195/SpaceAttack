using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.Compiler
{
    public class ShipCompilerTestHarness : MonoBehaviour
    {
        [SerializeField] private ShipCompiler shipCompiler;
        [SerializeField] private float previewOrbitSpeed = 12f;
        [SerializeField] private bool autoOrbitPreview = true;
        [Range(0.75f, 2.5f)]
        [SerializeField] private float uiScaleMultiplier = 1.15f;

        private LocalBlueprintRepository _repo;
        private List<ShipBlueprint> _savedBlueprints = new();
        private CompiledShip _activeShip;
        private float _testThrottle = 0.5f;
        private string _statusMessage = "Loading saved blueprints...";

        private async void Start()
        {
            if (shipCompiler == null) shipCompiler = FindAnyObjectByType<ShipCompiler>();
            _repo = new LocalBlueprintRepository();

            _savedBlueprints = await _repo.GetPlayerBlueprintsAsync();
            if (_savedBlueprints.Count > 0)
            {
                SpawnBlueprint(_savedBlueprints[0]);
            }
            else
            {
                _statusMessage = "No saved blueprints found — spawned a built-in demo ship.";
                SpawnBlueprint(CreateFallbackDemoBlueprint());
            }
        }

        private void Update()
        {
            if (_activeShip != null && autoOrbitPreview)
            {
                _activeShip.transform.Rotate(Vector3.up, previewOrbitSpeed * Time.deltaTime, Space.World);
            }
        }

        private void SpawnBlueprint(ShipBlueprint bp)
        {
            if (_activeShip != null) Destroy(_activeShip.gameObject);

            _activeShip = shipCompiler.CompileShip(bp, Vector3.zero, Quaternion.identity, teamId: 0);
            if (_activeShip != null)
            {
                _activeShip.SetAllEngineThrottle(_testThrottle);
                _statusMessage = $"Compiled '{bp.ShipName}' successfully.";
            }
        }

        private void OnGUI()
        {
            float scale = Mathf.Clamp((Screen.height / 900f) * uiScaleMultiplier, 0.75f, 3f);
            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            GUILayout.BeginArea(new Rect(14, 14, 340, 480), GUI.skin.box);
            GUILayout.Label("<b>STEP 4: SHIP COMPILER VERIFICATION</b>");
            GUILayout.Label(_statusMessage);
            GUILayout.Space(6);

            if (_activeShip != null && _activeShip.Stats != null)
            {
                ShipStats s = _activeShip.Stats;
                GUILayout.Label($"<b>{s.ShipName}</b> [{s.ShipClass}] {(s.IsDestroyed ? "<color=red>DESTROYED</color>" : "")}");
                GUILayout.Label($"Baked Mesh: {_activeShip.BakedVertexCount} verts | {_activeShip.BakedTriangleCount} tris | {_activeShip.BakedSubmeshCount} draw call(s)");
                GUILayout.Label($"Dynamic Parts: {_activeShip.Turrets.Count} Turrets | {_activeShip.Engines.Count} Engines");
                GUILayout.Label($"Internal Critical Hitboxes: {_activeShip.CriticalHitboxes.Count}");
                GUILayout.Space(6);

                GUILayout.Label($"Hull: {s.CurrentHull:0} / {s.MaxHull:0}   |   Shield: {s.CurrentShield:0} / {s.MaxShield:0}");
                GUILayout.Label($"Power: {s.CurrentPower:0} / {s.MaxPower:0} (+{s.PowerRegenPerSec:0.#}/s)");
                GUILayout.Label($"Ammo: {s.CurrentAmmo:0} / {s.MaxAmmo:0}   |   Sensor: {s.SensorRange:0}m");
                GUILayout.Label($"MaxSpeed: {s.MaxSpeed:0.#}   |   Turn: {s.TurnRateDegPerSec:0.#}°/s");
                GUILayout.Space(8);

                // Throttle test slider
                GUILayout.Label($"Engine Throttle Test: {_testThrottle * 100f:0}%");
                float newThrottle = GUILayout.HorizontalSlider(_testThrottle, 0f, 1f);
                if (!Mathf.Approximately(newThrottle, _testThrottle))
                {
                    _testThrottle = newThrottle;
                    _activeShip.SetAllEngineThrottle(_testThrottle);
                }

                GUILayout.Space(6);
                autoOrbitPreview = GUILayout.Toggle(autoOrbitPreview, "Auto-Rotate Ship");

                if (GUILayout.Button("Test Shield Impact Flash"))
                {
                    s.ApplyShieldDamage(50f);
                    _activeShip.Shield?.TriggerImpactFlash();
                }

                if (GUILayout.Button("Detonate First Volatile Hitbox (Chain Reaction Test)"))
                {
                    bool triggered = false;
                    for (int i = 0; i < _activeShip.CriticalHitboxes.Count; i++)
                    {
                        if (!_activeShip.CriticalHitboxes[i].IsDestroyed)
                        {
                            _activeShip.CriticalHitboxes[i].Detonate();
                            triggered = true;
                            break;
                        }
                    }
                    if (!triggered) _statusMessage = "No intact critical hitboxes left (or ship has none).";
                }
            }

            GUILayout.Space(10);
            GUILayout.Label("<b>Saved Player Blueprints:</b>");
            for (int i = 0; i < _savedBlueprints.Count; i++)
            {
                ShipBlueprint bp = _savedBlueprints[i];
                if (GUILayout.Button($"Compile: {bp.ShipName} ({bp.Blocks.Count} blocks)"))
                {
                    SpawnBlueprint(bp);
                }
            }

            GUILayout.EndArea();
            GUI.matrix = prev;
        }

        private static ShipBlueprint CreateFallbackDemoBlueprint()
        {
            var bp = new ShipBlueprint { ShipName = "Demo_Frigate", ShipClass = "Frigate", GridScale = 1f };
            Color hull = new Color(0.32f, 0.37f, 0.46f);
            Color accent = new Color(0.75f, 0.22f, 0.20f);

            bp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 2), Vector3Int.zero, accent));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, 1), Vector3Int.zero, hull));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, 0), Vector3Int.zero, hull));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, -1), Vector3Int.zero, hull));
            bp.Blocks.Add(new PlacedBlockData("slope_2x1x1", new Vector3Int(1, 0, 0), Vector3Int.zero, accent));
            return bp;
        }
    }
}