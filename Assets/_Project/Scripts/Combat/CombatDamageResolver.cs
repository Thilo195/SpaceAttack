using System;
using UnityEngine;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.Combat
{
    public struct ImpactResolution
    {
        public bool HitShield;
        public bool DidRicochet;
        public Vector3 RicochetDirection;
        public float HullDamageDealt;
        public bool PiercedInternalCritical;
    }

    public static class CombatDamageResolver
    {
        // Cumulative battle telemetry hook (consumed by Step 7 Post-Battle Summary)
        public static event Action<int, float> OnTeamDamageDealt;

        private const float BaseRicochetIncidenceDeg = 68f;
        private const float GrazingPartialIncidenceDeg = 52f;

        public static ImpactResolution ResolveShipHit(
            CombatUnit target,
            int attackerTeamId,
            WeaponDefinitionSO weapon,
            Vector3 hitPoint,
            Vector3 hitNormal,
            Vector3 projectileDir)
        {
            var result = new ImpactResolution();
            if (target == null || !target.IsAlive || weapon == null) return result;

            ShipStats stats = target.Stats;
            float baseDamage = weapon.BaseDamage;

            // Target size/class modifier (e.g. Flak shreds Fighters, Artillery punishes Cruisers)
            float classMult = stats.IsSmallClass ? weapon.SmallTargetMultiplier : weapon.LargeTargetMultiplier;
            float incomingDamage = baseDamage * classMult;

            ShipVoxelDamageGrid voxelGrid = target.Compiled != null ? target.Compiled.VoxelDamageGrid : null;
            ShipAutopsyReport autopsy = voxelGrid != null ? voxelGrid.AutopsyReport : null;
            Vector3 localHitPos = autopsy != null ? target.transform.InverseTransformPoint(hitPoint) : Vector3.zero;
            Vector3 localIncomingDir = autopsy != null ? target.transform.InverseTransformDirection(projectileDir.normalized).normalized : Vector3.forward;

            // --- 1. SHIELD CHECK ---
            if (stats.HasActiveShield){
                float beforeShield = stats.CurrentShield;
                float overflow = stats.ApplyShieldDamage(incomingDamage, weapon.ShieldMultiplier);
                float shieldDmgDone = beforeShield - stats.CurrentShield;

                target.Compiled?.Shield?.TriggerImpactFlash();
                ProjectilePoolManager.Instance?.SpawnImpactVfx(hitPoint, new Color(0.25f, 0.85f, 1f), 1.6f);

                if (shieldDmgDone > 0f)
                {
                    OnTeamDamageDealt?.Invoke(attackerTeamId, shieldDmgDone);
                    autopsy?.RecordEvent(new AutopsyEvent
                    {
                        Type = AutopsyEventType.ShieldImpact,
                        LocalHitPos = localHitPos,
                        LocalIncomingDir = localIncomingDir,
                        Weapon = weapon.Archetype,
                        Damage = shieldDmgDone,
                        Summary = $"Shield hit ({weapon.DisplayName}, -{shieldDmgDone:0})"
                    });
                }

                result.HitShield = true;
                if (overflow <= 0.01f) return result;

                incomingDamage = overflow;
            }

            // --- 1B. LOCALIZED VOXEL ARMOR LOOKUP (Middle-Path Citadel System) ---
            bool passedThroughBreach = false;
            RuntimeBlockState struckBlock = voxelGrid != null
                ? voxelGrid.ResolveStruckBlock(hitPoint, hitNormal, projectileDir, out passedThroughBreach)
                : null;

            // --- 2. LOCALIZED SLOPE RICOCHET CHECK ---
            // Uses the EXACT struck block's ricochet bonus (never averaged from armor placed elsewhere!).
            // Breached outer armor holes grant 0 ricochet bonus.
            float localRicochetBonus = passedThroughBreach
                ? 0f
                : (struckBlock != null ? struckBlock.RicochetAngleBonus : stats.AverageRicochetBonus);

            // Incidence = 0° (perpendicular/flat hit), 90° (parallel grazing hit)
            float incidenceDeg = Vector3.Angle(-projectileDir.normalized, hitNormal.normalized);
            float effectiveRicochetThreshold = Mathf.Clamp(
                BaseRicochetIncidenceDeg - localRicochetBonus * 0.65f,
                38f,
                75f
            );
            float effectiveGrazingThreshold = Mathf.Clamp(
                GrazingPartialIncidenceDeg - localRicochetBonus * 0.5f,
                25f,
                60f
            );

            if (weapon.CanRicochet && incidenceDeg >= effectiveRicochetThreshold)
            {
                // Full grazing ricochet off sloped armor!
                result.DidRicochet = true;
                result.RicochetDirection = Vector3.Reflect(projectileDir.normalized, hitNormal.normalized);

                float scrapeDamage = incomingDamage * 0.12f * weapon.HullMultiplier;
                if (voxelGrid != null && struckBlock != null)
                    scrapeDamage = voxelGrid.ApplyLocalizedBlockDamage(struckBlock, scrapeDamage, stats);

                stats.ApplyHullDamage(scrapeDamage);
                result.HullDamageDealt = scrapeDamage;
                if (scrapeDamage > 0f) OnTeamDamageDealt?.Invoke(attackerTeamId, scrapeDamage);

                autopsy?.RecordEvent(new AutopsyEvent
                {
                    Type = AutopsyEventType.Ricochet,
                    LocalHitPos = localHitPos,
                    LocalIncomingDir = localIncomingDir,
                    Weapon = weapon.Archetype,
                    Damage = scrapeDamage,
                    BlockIndex = struckBlock != null ? struckBlock.BlockIndex : -1,
                    Summary = $"Ricochet off sloped armor ({weapon.DisplayName}, {incidenceDeg:0}°)"
                });

                ProjectilePoolManager.Instance?.SpawnImpactVfx(hitPoint, new Color(1f, 0.92f, 0.45f), 1.1f);
                return result;
            }

            float slopeDamageMult = 1f;
            if (weapon.CanRicochet && incidenceDeg >= effectiveGrazingThreshold)
            {
                float t = Mathf.InverseLerp(effectiveGrazingThreshold, effectiveRicochetThreshold, incidenceDeg);
                slopeDamageMult = Mathf.Lerp(1f, 0.45f, t);
            }

            // --- 3. LOCALIZED ARMOR & BLOCK DAMAGE ---
            // Armor resistance is strictly determined by the ACTUAL block struck at the impact point!
            float localArmorValue = struckBlock != null ? struckBlock.ArmorValue : stats.AverageArmorValue;
            float armorMitigation = 1f;
            float effectiveArmor = Mathf.Max(0f, localArmorValue - weapon.ArmorPenetration);
            if (effectiveArmor > 0f)
            {
                armorMitigation = 1f / (1f + effectiveArmor * 0.075f);
            }

            float rawLocalDamage = incomingDamage * weapon.HullMultiplier * slopeDamageMult * armorMitigation;
            float finalHullDamage = (voxelGrid != null && struckBlock != null)
                ? voxelGrid.ApplyLocalizedBlockDamage(struckBlock, rawLocalDamage, stats)
                : rawLocalDamage;

            stats.ApplyHullDamage(finalHullDamage);
            result.HullDamageDealt = finalHullDamage;
            if (finalHullDamage > 0f) OnTeamDamageDealt?.Invoke(attackerTeamId, finalHullDamage);

            autopsy?.RecordEvent(new AutopsyEvent
            {
                Type = AutopsyEventType.HullHit,
                LocalHitPos = localHitPos,
                LocalIncomingDir = localIncomingDir,
                Weapon = weapon.Archetype,
                Damage = finalHullDamage,
                BlockIndex = struckBlock != null ? struckBlock.BlockIndex : -1,
                Summary = $"Hull hit: {struckBlock?.Definition?.DisplayName ?? "Hull"} (-{finalHullDamage:0} {weapon.DisplayName})"
            });

            // EMP Disruption debuff when shields are down
            if (weapon.EmpDisruptionDuration > 0f)
            {
                stats.ApplyEmpDisruption(weapon.EmpDisruptionDuration);
                ProjectilePoolManager.Instance?.SpawnImpactVfx(hitPoint, new Color(1.0f, 0.90f, 0.15f), 1.8f);
            }
            else
            {
                ProjectilePoolManager.Instance?.SpawnImpactVfx(hitPoint, weapon.ProjectileColor, 1.35f);
            }

            // --- 4. CITADEL PENETRATION TO INTERNALS (Reactors & Ammo Depots) ---
            // Only dedicated high-pen weapons can pierce into internals, and intact outer armor strongly stops them!
            if (!stats.IsDestroyed && weapon.InternalPenetrationDepth > 0.05f && slopeDamageMult > 0.6f)
            {
                Vector3 penOrigin = hitPoint + projectileDir.normalized * 0.08f;
                RaycastHit[] internalHits = Physics.RaycastAll(
                    penOrigin,
                    projectileDir.normalized,
                    weapon.InternalPenetrationDepth,
                    ~0,
                    QueryTriggerInteraction.Collide
                );

                for (int i = 0; i < internalHits.Length; i++)
                {
                    var critBox = internalHits[i].collider.GetComponent<CriticalComponentHitbox>();
                    if (critBox != null && !critBox.IsDestroyed && critBox.OwnerShip == stats)
                    {
                        // Intact citadel armor layers lying between the impact point and the Reactor/Ammo Depot
                        // physically stop shells until those exact outer plates are breached!
                        float penRemainingFraction = 1f;
                        if (voxelGrid != null)
                        {
                            float citadelCost = voxelGrid.ComputePenetrationCostAlongSegment(hitPoint, internalHits[i].point, struckBlock);
                            if (struckBlock != null && !struckBlock.IsDestroyed)
                            {
                                citadelCost += struckBlock.IsArmorBlock
                                    ? (2.4f + struckBlock.ArmorValue * 0.095f)
                                    : (0.9f + struckBlock.ArmorValue * 0.045f);
                            }

                            if (citadelCost >= weapon.InternalPenetrationDepth)
                            {
                                // Armored citadel stopped the shell before it reached the volatile internals!
                                break;
                            }
                            penRemainingFraction = Mathf.Clamp01(1f - (citadelCost / weapon.InternalPenetrationDepth));
                        }

                        float internalDmg = finalHullDamage * weapon.InternalDamageTransfer * penRemainingFraction;
                        if (internalDmg > 0.5f)
                        {
                            autopsy?.RecordEvent(new AutopsyEvent
                            {
                                Type = AutopsyEventType.InternalCrit,
                                LocalHitPos = target.transform.InverseTransformPoint(internalHits[i].point),
                                LocalIncomingDir = localIncomingDir,
                                Weapon = weapon.Archetype,
                                Damage = internalDmg,
                                Summary = $"INTERNAL CRIT: {critBox.ClusterType} pierced (-{internalDmg:0})"
                            });
                            critBox.ApplyInternalDamage(internalDmg);
                            result.PiercedInternalCritical = true;
                            ProjectilePoolManager.Instance?.SpawnImpactVfx(internalHits[i].point, new Color(1f, 0.35f, 0.05f), 2.4f);
                        }
                        break; // Pierce stops after striking the first internal cluster
                    }
                }
            }

            return result;
        }
    }
}