using UnityEngine;

namespace VoxelStarship.Core
{
    public class CoreSerializationTest : MonoBehaviour
    {
        [ContextMenu("Run Step 1 Smoke Test")]
        private async void RunSmokeTest()
        {
            var blueprint = new ShipBlueprint
            {
                ShipName = "Executor_Mk1",
                AuthorName = "Player1",
                ShipClass = "Cruiser",
                GridScale = 1.0f
            };

            blueprint.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", Vector3Int.zero, Vector3Int.zero, new Color(0.29f, 0.33f, 0.41f)));
            blueprint.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(0, 0, -1), new Vector3Int(0, 90, 0), new Color(0.29f, 0.33f, 0.41f)));
            blueprint.Blocks.Add(new PlacedBlockData("slope_2x5x1", new Vector3Int(1, 0, 0), new Vector3Int(0, 180, 0), Color.gray));

            // 1. Pretty JSON output
            string json = BlueprintSerializer.ToJson(blueprint, prettyPrint: true);
            Debug.Log($"[SmokeTest] Serialized JSON:\n{json}");

            // 2. Base64 clipboard round-trip
            string base64 = BlueprintSerializer.ToBase64(blueprint);
            bool base64Ok = BlueprintSerializer.TryFromClipboardString(base64, out ShipBlueprint fromB64, out string b64Err);
            Debug.Log($"[SmokeTest] Base64 Round-Trip: {(base64Ok ? $"PASS ({fromB64.Blocks.Count} blocks)" : $"FAIL: {b64Err}")}");

            // 3. Save & Reload from disk
            var repo = new LocalBlueprintRepository();
            await repo.SaveBlueprintAsync(blueprint);
            ShipBlueprint loaded = await repo.LoadBlueprintAsync(blueprint.BlueprintId);
            Debug.Log($"[SmokeTest] Disk Save/Load: {(loaded != null && loaded.ShipName == blueprint.ShipName ? "PASS" : "FAIL")} | Path: {repo.BlueprintsDirectory}");
        }
    }
}