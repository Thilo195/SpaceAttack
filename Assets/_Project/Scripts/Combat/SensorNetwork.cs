using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Core;

namespace VoxelStarship.Combat
{
    public static class SensorNetwork
    {
        /// <summary>
        /// Returns true if targetPosition is inside the SensorRange of any alive unit on observerTeamId.
        /// </summary>
        public static bool IsDetectedByTeam(int observerTeamId, Vector3 targetPosition)
        {
            List<CombatUnit> all = CombatUnit.AllUnits;
            for (int i = 0; i < all.Count; i++)
            {
                CombatUnit ally = all[i];
                if (ally == null || !ally.IsAlive || ally.TeamId != observerTeamId || ally.Stats == null)
                    continue;

                float range = ally.Stats.SensorRange;
                if ((ally.transform.position - targetPosition).sqrMagnitude <= range * range)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Picks the highest-priority visible enemy ship inside weaponRange for the given weapon archetype.
        /// </summary>
        public static CombatUnit FindBestEnemyTarget(CombatUnit shooter, WeaponDefinitionSO weapon)
        {
            if (shooter == null || weapon == null) return null;

            float maxRangeSqr = weapon.Range * weapon.Range;
            Vector3 shooterPos = shooter.transform.position;

            // 1. Honor player/AI manual focus target if alive and in weapon range (accounting for target hull radius)
            CombatUnit assigned = shooter.AssignedTarget;
            if (assigned != null && assigned.IsAlive && assigned.TeamId != shooter.TeamId)
            {
                float assignedRadius = assigned.Stats != null ? assigned.Stats.BoundingRadius : 0f;
                float assignedEffRange = weapon.Range + assignedRadius;
                float dSqr = (assigned.transform.position - shooterPos).sqrMagnitude;
                if (dSqr <= assignedEffRange * assignedEffRange)
                {
                    return assigned;
                }
            }

            // 2. Otherwise score all visible enemy ships in range by archetype preference
            CombatUnit best = null;
            float bestScore = float.MinValue;
            List<CombatUnit> all = CombatUnit.AllUnits;

            for (int i = 0; i < all.Count; i++)
            {
                CombatUnit candidate = all[i];
                if (candidate == null || !candidate.IsAlive || candidate.TeamId == shooter.TeamId)
                    continue;

                float candRadius = candidate.Stats != null ? candidate.Stats.BoundingRadius : 0f;
                float candEffRange = weapon.Range + candRadius;
                float distSqr = (candidate.transform.position - shooterPos).sqrMagnitude;
                if (distSqr > candEffRange * candEffRange) continue;

                if (!IsDetectedByTeam(shooter.TeamId, candidate.transform.position))
                    continue;

                float dist = Mathf.Sqrt(distSqr);
                float score = 100f - (dist / Mathf.Max(1f, weapon.Range)) * 60f;

                switch (weapon.Archetype)
                {
                    case WeaponArchetype.IonEmpCannon:
                        if (candidate.Stats.CurrentShield > 1f) score += 50f;
                        break;

                    case WeaponArchetype.HeavyArtillery:
                    case WeaponArchetype.MissileTorpedo:
                        if (!candidate.Stats.IsSmallClass) score += 45f;
                        break;

                    case WeaponArchetype.FlakPointDefense:
                        if (candidate.Stats.IsSmallClass) score += 60f;
                        break;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            return best;
        }

        /// <summary>
        /// Finds the nearest incoming enemy missile within point-defense intercept range.
        /// </summary>
        public static CombatProjectile FindNearestEnemyMissile(CombatUnit defender, float interceptRange)
        {
            if (defender == null || ProjectilePoolManager.Instance == null) return null;

            IReadOnlyList<CombatProjectile> missiles = ProjectilePoolManager.Instance.ActiveMissiles;
            if (missiles.Count == 0) return null;

            Vector3 pos = defender.transform.position;
            float bestDistSqr = interceptRange * interceptRange;
            CombatProjectile best = null;

            for (int i = 0; i < missiles.Count; i++)
            {
                CombatProjectile m = missiles[i];
                if (m == null || !m.IsActive || m.TeamId == defender.TeamId) continue;

                float dSqr = (m.transform.position - pos).sqrMagnitude;
                if (dSqr < bestDistSqr)
                {
                    bestDistSqr = dSqr;
                    best = m;
                }
            }

            return best;
        }
    }
}