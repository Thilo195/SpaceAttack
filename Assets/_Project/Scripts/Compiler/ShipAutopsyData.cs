using System;
using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.Compiler
{
    public enum AutopsyEventType
    {
        ShieldImpact,
        ShieldShattered,
        Ricochet,
        HullHit,
        InternalCrit,
        VolatileDetonation,
        BlockDestroyed,
        SectionSevered,
        ShipDestroyed
    }

    public struct AutopsyEvent
    {
        public float Time;
        public AutopsyEventType Type;
        public Vector3 LocalHitPos;
        public Vector3 LocalIncomingDir;
        public WeaponArchetype Weapon;
        public float Damage;
        public float BlastRadius;
        public int BlockIndex;
        public string Summary;
    }

    public class AutopsyBlockMeta
    {
        public int BlockIndex;
        public string BlockId;
        public string DisplayName;
        public BlockCategory Category;
        public float MaxHp;
        public int BakedVertexStart;
        public int BakedVertexCount;
        public Vector3 LocalCenterPos;
        public Vector3Int[] OccupiedCells;
        public bool IsVitalSystem;
        public bool IsVolatileBlock;

        // Cumulative battle forensics for heatmap & summary
        public float TotalDamageTaken;
        public int HitCount;
        public float DestroyedAtTime = -1f;
        public bool WasSevered;
    }

    public struct AutopsyTurretMeta
    {
        public int BlockIndex;
        public BlockDefinitionSO Definition;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
        public Vector3 LocalScale;
    }

    /// <summary>
    /// Immutable-mesh + chronological damage-log snapshot of a single ship's combat history.
    /// Survives after the ship's GameObject is destroyed so players can scrub a 3D timeline
    /// autopsy after battle and inspect weak spots in the Ship Editor heatmap.
    /// </summary>
    public class ShipAutopsyReport
    {
        public string ShipName;
        public string BlueprintId;
        public string ShipClass;
        public int TeamId;
        public float SpawnBattleTime;
        public float LastEventTime;
        public bool WasDestroyed;
        public string CauseOfDeath = "Active / Survived";

        // Pristine baked hull mesh snapshot (captured before any battle damage collapses vertices)
        public Vector3[] PristineVertices;
        public Vector3[] PristineNormals;
        public int[] MergedTriangles;
        public Bounds LocalBounds;

        public readonly List<AutopsyBlockMeta> Blocks = new();
        public readonly Dictionary<int, AutopsyBlockMeta> BlockByIndex = new();
        public readonly List<AutopsyTurretMeta> Turrets = new();
        public readonly List<AutopsyEvent> Events = new();
        public readonly Dictionary<WeaponArchetype, float> DamageByWeapon = new();

        public float TotalShieldDamage;
        public float TotalHullDamage;
        public int RicochetCount;
        public int PenetratingHitCount;
        public int InternalCritCount;
        public int VolatileDetonationCount;
        public int SectionsSeveredCount;
        public int BlocksDestroyedCount;

        public float Duration => Mathf.Max(0.5f, LastEventTime);

        public void RecordEvent(AutopsyEvent ev)
        {
            ev.Time = Mathf.Max(0f, Time.time - SpawnBattleTime);
            if (ev.Time > LastEventTime) LastEventTime = ev.Time;

            // Cap minor shield/hull spam on huge battles while always preserving critical milestones
            bool isCritical = ev.Type != AutopsyEventType.ShieldImpact && ev.Type != AutopsyEventType.HullHit && ev.Type != AutopsyEventType.Ricochet;
            if (Events.Count < 1400 || isCritical)
            {
                Events.Add(ev);
            }

            if (ev.Damage > 0f && (ev.Type == AutopsyEventType.ShieldImpact || ev.Type == AutopsyEventType.HullHit || ev.Type == AutopsyEventType.Ricochet || ev.Type == AutopsyEventType.InternalCrit))
            {
                DamageByWeapon.TryGetValue(ev.Weapon, out float cur);
                DamageByWeapon[ev.Weapon] = cur + ev.Damage;
            }

            switch (ev.Type)
            {
                case AutopsyEventType.ShieldImpact:
                    TotalShieldDamage += ev.Damage;
                    break;
                case AutopsyEventType.Ricochet:
                    RicochetCount++;
                    TotalHullDamage += ev.Damage;
                    break;
                case AutopsyEventType.HullHit:
                    PenetratingHitCount++;
                    TotalHullDamage += ev.Damage;
                    break;
                case AutopsyEventType.InternalCrit:
                    InternalCritCount++;
                    break;
                case AutopsyEventType.VolatileDetonation:
                    VolatileDetonationCount++;
                    break;
                case AutopsyEventType.SectionSevered:
                    SectionsSeveredCount++;
                    break;
                case AutopsyEventType.BlockDestroyed:
                    BlocksDestroyedCount++;
                    if (BlockByIndex.TryGetValue(ev.BlockIndex, out AutopsyBlockMeta bm) && bm.DestroyedAtTime < 0f)
                    {
                        bm.DestroyedAtTime = ev.Time;
                    }
                    break;
            }
        }

        public void RecordBlockDamage(int blockIndex, float damage, bool destroyedNow, bool wasSevered)
        {
            if (!BlockByIndex.TryGetValue(blockIndex, out AutopsyBlockMeta bm)) return;
            bm.TotalDamageTaken += Mathf.Max(0f, damage);
            if (damage > 0.01f) bm.HitCount++;
            if (destroyedNow && bm.DestroyedAtTime < 0f)
            {
                float t = Mathf.Max(0f, Time.time - SpawnBattleTime);
                if (t > LastEventTime) LastEventTime = t;
                bm.DestroyedAtTime = t;
                bm.WasSevered = wasSevered;
            }
        }

        public void FinalizeDestruction(string causeOfDeath)
        {
            if (WasDestroyed) return;
            WasDestroyed = true;
            CauseOfDeath = string.IsNullOrEmpty(causeOfDeath) ? "Hull Integrity Breached" : causeOfDeath;
            RecordEvent(new AutopsyEvent
            {
                Type = AutopsyEventType.ShipDestroyed,
                Summary = $"DESTROYED — {CauseOfDeath}"
            });
        }
    }

    /// <summary>
    /// Session-wide registry of ShipAutopsyReports for the current battle plus a handoff slot
    /// for opening a ship's Damage Heatmap directly inside ShipEditorScene.
    /// </summary>
    public static class ShipAutopsyRegistry
    {
        private static readonly List<ShipAutopsyReport> s_Reports = new();
        public static IReadOnlyList<ShipAutopsyReport> Reports => s_Reports;

        /// <summary>Set when clicking "Reinforce in Editor (Heatmap)" from the Autopsy modal.</summary>
        public static ShipAutopsyReport PendingEditorHeatmapReport;

        public static void Clear()
        {
            s_Reports.Clear();
        }

        public static void Register(ShipAutopsyReport report)
        {
            if (report == null) return;
            if (!s_Reports.Contains(report))
                s_Reports.Add(report);
        }
    }
}
