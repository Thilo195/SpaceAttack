using NUnit.Framework;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class CoreSerializationAndTypesTests
    {
        [Test]
        public void Int3_NormalizedRotation90_SnapsAndWrapsAngles()
        {
            Assert.AreEqual(new Int3(270, 0, 90), new Int3(-90, 360, 450).NormalizedRotation90());
            Assert.AreEqual(new Int3(180, 90, 0), new Int3(-180, 88, 359).NormalizedRotation90());
            Assert.AreEqual(Int3.Zero, new Int3(0, 720, -360).NormalizedRotation90());
        }

        [Test]
        public void Int3_EqualityAndVector3IntConversions()
        {
            var a = new Int3(3, -5, 12);
            Vector3Int v = a;
            Int3 b = v;
            Assert.AreEqual(a, b);
            Assert.IsTrue(a == b);
            Assert.IsFalse(a != b);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
        }

        [Test]
        public void ResourceCost_AdditionAndClampedSubtraction()
        {
            var a = new ResourceCost { Steel = 100, Copper = 50, Titanium = 20, Uranium = 5 };
            var b = new ResourceCost { Steel = 40, Copper = 80, Titanium = 10, Uranium = 15 };

            ResourceCost sum = a + b;
            Assert.AreEqual(140, sum.Steel);
            Assert.AreEqual(130, sum.Copper);
            Assert.AreEqual(30, sum.Titanium);
            Assert.AreEqual(20, sum.Uranium);

            ResourceCost diff = a - b;
            Assert.AreEqual(60, diff.Steel);
            Assert.AreEqual(0, diff.Copper, "Subtraction must clamp at 0.");
            Assert.AreEqual(10, diff.Titanium);
            Assert.AreEqual(0, diff.Uranium, "Subtraction must clamp at 0.");
        }

        [Test]
        public void CableTierInfo_CapacitiesIncreaseWithTier()
        {
            float t0 = CableTierInfo.GetCapacityMW(CableTier.None);
            float t1 = CableTierInfo.GetCapacityMW(CableTier.Tier1_Copper);
            float t2 = CableTierInfo.GetCapacityMW(CableTier.Tier2_Superconductor);
            float t3 = CableTierInfo.GetCapacityMW(CableTier.Tier3_PlasmaConduit);

            Assert.AreEqual(0f, t0);
            Assert.Greater(t1, t0);
            Assert.Greater(t2, t1);
            Assert.Greater(t3, t2);
        }

        [Test]
        public void PlacedBlockData_ColorHexRoundTripAndFallback()
        {
            var c = new Color(0.25f, 0.5f, 0.75f, 1f);
            var data = new PlacedBlockData("hull_cube_1x1x1", new Vector3Int(1, -2, 3), new Vector3Int(0, 90, 0), c, isMirrored: true);

            Color parsed = data.GetColor();
            Assert.AreEqual(c.r, parsed.r, 0.02f);
            Assert.AreEqual(c.g, parsed.g, 0.02f);
            Assert.AreEqual(c.b, parsed.b, 0.02f);
            Assert.IsTrue(data.IsMirrored);

            data.ColorHex = "INVALID_HEX";
            Color fallback = data.GetColor();
            Assert.Greater(fallback.a, 0.5f, "Invalid color hex must safely fall back to default hull color.");
        }

        [Test]
        public void BlueprintSerializer_JsonAndBase64AndClipboardRoundTrip()
        {
            var bp = new ShipBlueprint
            {
                ShipName = "USS_Test_Dreadnought",
                AuthorName = "QA",
                ShipClass = "Dreadnought",
                GridScale = 1.5f,
                ForwardYaw = 90
            };
            bp.Blocks.Add(new PlacedBlockData("cockpit_core_1x1x1", new Vector3Int(0, 0, 0), Vector3Int.zero, Color.cyan));
            bp.Blocks.Add(new PlacedBlockData("hull_cube_2x2x2", new Vector3Int(0, -3, -2), new Vector3Int(0, 180, 0), Color.red, isMirrored: true));
            bp.PowerCables.Add(new PowerCableCellData(new Vector3Int(0, -2, -1), CableTier.Tier3_PlasmaConduit));

            string json = BlueprintSerializer.ToJson(bp, prettyPrint: true);
            Assert.IsTrue(BlueprintSerializer.TryFromJson(json, out ShipBlueprint fromJson, out string err1), err1);
            AssertBlueprintsMatch(bp, fromJson);

            string b64 = BlueprintSerializer.ToBase64(bp);
            Assert.IsTrue(BlueprintSerializer.TryFromBase64(b64, out ShipBlueprint fromB64, out string err2), err2);
            AssertBlueprintsMatch(bp, fromB64);

            Assert.IsTrue(BlueprintSerializer.TryFromClipboardString(json, out ShipBlueprint clipJson, out string err3), err3);
            AssertBlueprintsMatch(bp, clipJson);

            Assert.IsTrue(BlueprintSerializer.TryFromClipboardString(b64, out ShipBlueprint clipB64, out string err4), err4);
            AssertBlueprintsMatch(bp, clipB64);
        }

        [Test]
        public void BlueprintSerializer_RejectsEmptyAndMalformedInputs()
        {
            Assert.IsFalse(BlueprintSerializer.TryFromJson("", out _, out string err1));
            Assert.IsNotEmpty(err1);

            Assert.IsFalse(BlueprintSerializer.TryFromJson("{ not valid json", out _, out string err2));
            Assert.IsNotEmpty(err2);

            Assert.IsFalse(BlueprintSerializer.TryFromBase64("!!!not-base64!!!", out _, out string err3));
            Assert.IsNotEmpty(err3);

            Assert.IsFalse(BlueprintSerializer.TryFromClipboardString("   ", out _, out string err4));
            Assert.IsNotEmpty(err4);
        }

        [Test]
        public void ShipBlueprint_Clone_DeepCopiesBlocksAndCables()
        {
            var original = new ShipBlueprint { ShipName = "Original", ForwardYaw = 270 };
            original.Blocks.Add(new PlacedBlockData("hull_cube_1x1x1", Vector3Int.zero, Vector3Int.zero, Color.white));
            original.PowerCables.Add(new PowerCableCellData(Vector3Int.zero, CableTier.Tier2_Superconductor));

            ShipBlueprint sameIdClone = original.Clone(generateNewId: false);
            ShipBlueprint newIdClone = original.Clone(generateNewId: true);

            Assert.AreEqual(original.BlueprintId, sameIdClone.BlueprintId);
            Assert.AreNotEqual(original.BlueprintId, newIdClone.BlueprintId);

            // Mutate clone and ensure original is untouched
            newIdClone.Blocks[0].Position = new Int3(99, 99, 99);
            newIdClone.PowerCables[0].Tier = CableTier.Tier1_Copper;

            Assert.AreEqual(Int3.Zero, original.Blocks[0].Position);
            Assert.AreEqual(CableTier.Tier2_Superconductor, original.PowerCables[0].Tier);
        }

        private static void AssertBlueprintsMatch(ShipBlueprint expected, ShipBlueprint actual)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.BlueprintId, actual.BlueprintId);
            Assert.AreEqual(expected.ShipName, actual.ShipName);
            Assert.AreEqual(expected.ShipClass, actual.ShipClass);
            Assert.AreEqual(expected.GridScale, actual.GridScale, 0.0001f);
            Assert.AreEqual(expected.ForwardYaw, actual.ForwardYaw);
            Assert.AreEqual(expected.Blocks.Count, actual.Blocks.Count);
            Assert.AreEqual(expected.PowerCables.Count, actual.PowerCables.Count);

            for (int i = 0; i < expected.Blocks.Count; i++)
            {
                Assert.AreEqual(expected.Blocks[i].BlockId, actual.Blocks[i].BlockId);
                Assert.AreEqual(expected.Blocks[i].Position, actual.Blocks[i].Position);
                Assert.AreEqual(expected.Blocks[i].Rotation, actual.Blocks[i].Rotation);
                Assert.AreEqual(expected.Blocks[i].IsMirrored, actual.Blocks[i].IsMirrored);
            }

            for (int i = 0; i < expected.PowerCables.Count; i++)
            {
                Assert.AreEqual(expected.PowerCables[i].Position, actual.PowerCables[i].Position);
                Assert.AreEqual(expected.PowerCables[i].Tier, actual.PowerCables[i].Tier);
            }
        }
    }
}
