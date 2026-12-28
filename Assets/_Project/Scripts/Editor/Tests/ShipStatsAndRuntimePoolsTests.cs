using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VoxelStarship.Combat;
using VoxelStarship.Compiler;
using VoxelStarship.Core;
using VoxelStarship.EditorMode;

namespace VoxelStarship.Tests
{
    [TestFixture]
    public class ShipStatsAndRuntimePoolsTests
    {
        private readonly List<GameObject> _objects = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _objects)
                if (go != null) Object.DestroyImmediate(go);
            _objects.Clear();
        }

        private ShipStats CreateStats()
        {
            var go = new GameObject("TestShipStats");
            _objects.Add(go);
            return go.AddComponent<ShipStats>();
        }

        [Test]
        public void ShipStats_ShieldDamageResistanceAndOverflowMath()
        {
            ShipStats s = CreateStats();
            s.MaxShield = 100f;
            s.CurrentShield = 100f;
            s.ShieldDamageResistance = 0.5f; // 50% damage reduction on shield

            // 100 incoming damage * (1 - 0.5) = 50 effective shield damage -> 50 shield remaining, 0 overflow
            float overflow1 = s.ApplyShieldDamage(100f, shieldMultiplier: 1f);
            Assert.AreEqual(0f, overflow1, 0.01f);
            Assert.AreEqual(50f, s.CurrentShield, 0.01f);
            Assert.IsTrue(s.HasActiveShield);

            bool shattered = false;
            s.OnShieldShattered += _ => shattered = true;

            // 200 incoming damage -> 100 effective, breaks remaining 50 shield and overflows remainder
            float overflow2 = s.ApplyShieldDamage(200f, shieldMultiplier: 1f);
            Assert.IsTrue(shattered, "Depleting shield must fire OnShieldShattered.");
            Assert.IsTrue(s.IsShieldBroken);
            Assert.IsFalse(s.HasActiveShield);
            Assert.AreEqual(0f, s.CurrentShield, 0.01f);
            Assert.Greater(overflow2, 0f);
        }

        [Test]
        public void ShipStats_HullDamageTriggersOnShipDestroyedExactlyOnce()
        {
            ShipStats s = CreateStats();
            s.MaxHull = 200f;
            s.CurrentHull = 200f;

            int destroyCount = 0;
            s.OnShipDestroyed += _ => destroyCount++;

            s.ApplyHullDamage(120f);
            Assert.IsFalse(s.IsDestroyed);
            Assert.AreEqual(80f, s.CurrentHull, 0.01f);
            Assert.AreEqual(0, destroyCount);

            s.ApplyHullDamage(150f);
            Assert.IsTrue(s.IsDestroyed);
            Assert.AreEqual(0f, s.CurrentHull, 0.01f);
            Assert.AreEqual(1, destroyCount);

            // Further damage must not re-fire destruction
            s.ApplyHullDamage(500f);
            Assert.AreEqual(1, destroyCount);
        }

        [Test]
        public void ShipStats_EmpDisruptionSlowsMovementAndTurrets()
        {
            ShipStats s = CreateStats();
            Assert.IsFalse(s.IsEmpDisrupted);
            Assert.AreEqual(1f, s.EmpMovementMultiplier, 0.001f);
            Assert.AreEqual(1f, s.EmpTurretMultiplier, 0.001f);

            s.ApplyEmpDisruption(4f);
            Assert.IsTrue(s.IsEmpDisrupted);
            Assert.Less(s.EmpMovementMultiplier, 0.6f);
            Assert.Less(s.EmpTurretMultiplier, 0.7f);
        }

        [Test]
        public void RuntimeAmmoPool_ConsumesAndDegradesWhenDepotDestroyed()
        {
            var pool = new RuntimeAmmoPool
            {
                ClusterId = 0,
                Kind = AmmoKind.Fuel,
                MaxAmmo = 3000f,
                CurrentAmmo = 3000f
            };

            Assert.IsTrue(pool.HasAmmo(500f));
            Assert.IsTrue(pool.TryConsume(1000f));
            Assert.AreEqual(2000f, pool.CurrentAmmo, 0.01f);

            // Losing one 1500-capacity tank caps MaxAmmo at 1500 and clamps CurrentAmmo <= 1500
            pool.OnDepotDestroyed(1500f);
            Assert.AreEqual(1500f, pool.MaxAmmo, 0.01f);
            Assert.LessOrEqual(pool.CurrentAmmo, 1500f);

            // Losing the last tank empties the pool completely
            pool.OnDepotDestroyed(1500f);
            Assert.AreEqual(0f, pool.MaxAmmo, 0.01f);
            Assert.AreEqual(0f, pool.CurrentAmmo, 0.01f);
            Assert.IsFalse(pool.HasAmmo(1f));
        }

        [Test]
        public void ShipEditorController_SymmetryXAndYCycleThroughOffZeroAndHalf()
        {
            var go = new GameObject("TestEditorController");
            _objects.Add(go);
            ShipEditorController ctrl = go.AddComponent<ShipEditorController>();

            Assert.AreEqual(SymmetryMode.Off, ctrl.CurrentSymmetry);
            Assert.AreEqual(SymmetryMode.Off, ctrl.CurrentSymmetryY);

            ctrl.CycleSymmetryMode();
            Assert.AreEqual(SymmetryMode.XZero, ctrl.CurrentSymmetry);
            ctrl.CycleSymmetryMode();
            Assert.AreEqual(SymmetryMode.XHalf, ctrl.CurrentSymmetry);
            ctrl.CycleSymmetryMode();
            Assert.AreEqual(SymmetryMode.Off, ctrl.CurrentSymmetry);

            ctrl.CycleSymmetryYMode();
            Assert.AreEqual(SymmetryMode.XZero, ctrl.CurrentSymmetryY);
            ctrl.CycleSymmetryYMode();
            Assert.AreEqual(SymmetryMode.XHalf, ctrl.CurrentSymmetryY);
            ctrl.CycleSymmetryYMode();
            Assert.AreEqual(SymmetryMode.Off, ctrl.CurrentSymmetryY);
        }

        [Test]
        public void ShipEditorController_HologramLockNudgeAndUnlock()
        {
            var go = new GameObject("TestHologramLockController");
            _objects.Add(go);
            ShipEditorController ctrl = go.AddComponent<ShipEditorController>();

            // Simulate an active raycast target via reflection so ToggleHologramLock can lock cleanly in EditMode
            var hasTargetField = typeof(ShipEditorController).GetField("_hasTarget", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var targetOriginField = typeof(ShipEditorController).GetField("_targetOrigin", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            hasTargetField.SetValue(ctrl, true);
            targetOriginField.SetValue(ctrl, new Vector3Int(2, -3, 4));

            Assert.IsFalse(ctrl.IsHologramLocked);
            ctrl.ToggleHologramLock();
            Assert.IsTrue(ctrl.IsHologramLocked);
            Assert.AreEqual(new Vector3Int(2, -3, 4), ctrl.LockedOrigin);

            ctrl.NudgeLockedHologram(new Vector3Int(1, 2, -1));
            Assert.AreEqual(new Vector3Int(3, -1, 3), ctrl.LockedOrigin);

            ctrl.UnlockHologram();
            Assert.IsFalse(ctrl.IsHologramLocked);
        }

        [Test]
        public void AutopsyReport_RecordsBlockDamageAndVolatileEvents()
        {
            var report = new ShipAutopsyReport
            {
                ShipName = "Test_Autopsy"
            };
            var meta = new AutopsyBlockMeta
            {
                BlockIndex = 0,
                BlockId = "reactor_fusion_1x1x1",
                MaxHp = 140f,
                IsVolatileBlock = true,
                DestroyedAtTime = -1f
            };
            report.Blocks.Add(meta);
            report.BlockByIndex[0] = meta;

            report.RecordBlockDamage(0, 140f, destroyedNow: true, wasSevered: false);
            report.RecordEvent(new AutopsyEvent
            {
                Type = AutopsyEventType.VolatileDetonation,
                Damage = 950f,
                BlastRadius = 8.25f,
                BlockIndex = 0,
                Summary = "Reactor detonation"
            });

            Assert.AreEqual(1, report.VolatileDetonationCount);
            Assert.AreEqual(140f, report.Blocks[0].TotalDamageTaken, 0.01f);
            Assert.GreaterOrEqual(report.Blocks[0].DestroyedAtTime, 0f);
        }
    }
}
