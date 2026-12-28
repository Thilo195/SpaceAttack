using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.Combat
{
    public class CombatArenaBootstrap : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ShipCompiler shipCompiler;
        [SerializeField] private RTSFleetController fleetController;
        [SerializeField] private RTSCameraController cameraController;

        [Header("Starter Fleet Spawn")]
        [SerializeField] private int starterPlayerShipCount = 3;
        [SerializeField] private float starterSpacing = 14f;

        private LocalBlueprintRepository _repo;
        private readonly List<ShipBlueprint> _availableBlueprints = new();
        private int _spawnCounter;

        public IReadOnlyList<ShipBlueprint> AvailableBlueprints => _availableBlueprints;

        private async void Start()
        {
            if (shipCompiler == null) shipCompiler = FindAnyObjectByType<ShipCompiler>();
            if (fleetController == null) fleetController = FindAnyObjectByType<RTSFleetController>();
            if (cameraController == null) cameraController = FindAnyObjectByType<RTSCameraController>();

            _repo = new LocalBlueprintRepository();
            List<ShipBlueprint> saved = await _repo.GetPlayerBlueprintsAsync();
            _availableBlueprints.AddRange(saved);

            if (_availableBlueprints.Count == 0)
            {
                _availableBlueprints.Add(CreateFallbackStarterShip());
            }

            ShipBlueprint primaryBp = _availableBlueprints[0];
            for (int i = 0; i < starterPlayerShipCount; i++)
            {
                float x = (i - (starterPlayerShipCount - 1) * 0.5f) * starterSpacing;
                Vector3 pos = new Vector3(x, 0f, -25f);
                CombatUnit unit = SpawnShip(primaryBp, pos, Quaternion.identity, teamId: 0);
                if (unit != null) fleetController?.AddToSelection(unit);
            }

            cameraController?.FocusOnSelection();
        }

        public CombatUnit SpawnShip(ShipBlueprint blueprint, Vector3 position, Quaternion rotation, int teamId)
        {
            if (shipCompiler == null || blueprint == null) return null;

            CompiledShip compiled = shipCompiler.CompileShip(blueprint, position, rotation, teamId);
            if (compiled == null) return null;

            var unit = compiled.gameObject.AddComponent<CombatUnit>();
            _spawnCounter++;
            compiled.gameObject.name = $"{(teamId == 0 ? "Player" : "Enemy")}_{blueprint.ShipName}_{_spawnCounter}";
            return unit;
        }

        public void SpawnExtraPlayerShip(ShipBlueprint bp)
        {
            Vector3 offset = new Vector3(Random.Range(-18f, 18f), Random.Range(-3f, 3f), Random.Range(-35f, -15f));
            CombatUnit unit = SpawnShip(bp, offset, Quaternion.identity, teamId: 0);
            if (unit != null) fleetController?.AddToSelection(unit);
        }

        public void SpawnEnemyTestShip(ShipBlueprint bp)
        {
            Vector3 pos = new Vector3(Random.Range(-28f, 28f), Random.Range(-5f, 5f), Random.Range(35f, 65f));
            SpawnShip(bp, pos, Quaternion.Euler(0f, 180f, 0f), teamId: 1);
        }

        private static ShipBlueprint CreateFallbackStarterShip()
        {
            var bp = new ShipBlueprint { ShipName = "Vanguard_Demo", ShipClass = "Fighter", GridScale = 1f };
            Color hull = new Color(0.32f, 0.37f, 0.46f);
            Color accent = new Color(0.20f, 0.55f, 0.85f);

            bp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 1), Vector3Int.zero, accent));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, 0), Vector3Int.zero, hull));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, -1), Vector3Int.zero, hull));
            return bp;
        }
    }
}