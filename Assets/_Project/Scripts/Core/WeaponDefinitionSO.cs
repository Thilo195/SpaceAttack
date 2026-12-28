using UnityEngine;

namespace VoxelStarship.Core
{
    public enum WeaponArchetype
    {
        IonEmpCannon,
        HeavyArtillery,
        FlakPointDefense,
        MissileTorpedo,
        LaserCannon
    }

    [CreateAssetMenu(fileName = "NewWeaponDefinition", menuName = "Voxel Starship/Weapon Definition")]
    public class WeaponDefinitionSO : ScriptableObject
    {
        [Header("Identity")]
        public string WeaponId = "weapon_artillery_heavy";
        public string DisplayName = "Heavy Artillery";
        public WeaponArchetype Archetype = WeaponArchetype.HeavyArtillery;

        [Header("Range & Cadence")]
        public float Range = 120f;
        public float FireCooldownSeconds = 3.2f;
        public int BurstCount = 1;
        public float BurstIntervalSeconds = 0.1f;

        [Header("Damage & Armor Math")]
        public float BaseDamage = 140f;
        [Tooltip("Damage multiplier vs active energy shields (Ion ~2.5x).")]
        public float ShieldMultiplier = 0.8f;
        [Tooltip("Damage multiplier vs hull/armor (Ion ~0.25x).")]
        public float HullMultiplier = 1.0f;
        [Tooltip("Compared against target ShipStats.AverageArmorValue.")]
        public float ArmorPenetration = 35f;
        [Tooltip("Bonus or penalty vs Fighter/Corvette class targets (Flak ~2.2x).")]
        public float SmallTargetMultiplier = 0.6f;
        [Tooltip("Bonus or penalty vs Frigate/Cruiser/Dreadnought targets.")]
        public float LargeTargetMultiplier = 1.25f;

        [Header("Internal Penetration & EMP")]
        [Tooltip("Secondary ray depth inside hull to hit Reactors/Ammo Depots (0 = no internal pen).")]
        public float InternalPenetrationDepth = 4.5f;
        [Tooltip("Fraction of hull damage transferred to an internal CriticalComponentHitbox if pierced.")]
        [Range(0f, 1.5f)]
        public float InternalDamageTransfer = 0.75f;
        [Tooltip("Duration of slow/disruption debuff when hitting a ship with shields down (Ion/EMP).")]
        public float EmpDisruptionDuration = 0f;
        [Tooltip("If true, shallow angles on sloped armor can deflect/reduce damage.")]
        public bool CanRicochet = true;

        [Header("Turret Tracking & Recoil")]
        public float TrackingDegPerSec = 22f;
        public float FireAngleToleranceDeg = 4.5f;
        [Tooltip("Maximum horizontal yaw swing in degrees from forward (180 = full 360° turret, 10 = fixed casemate ±10°).")]
        [Range(1f, 180f)]
        public float MaxYawDeg = 180f;
        public float MinPitchDeg = -10f;
        public float MaxPitchDeg = 82f;
        public float RecoilDistance = 0.28f;
        public float RecoilRecoverySpeed = 4f;

        /// <summary>Safe effective yaw limit (treats legacy YAML assets with uninitialized 0 as full 180° turrets).</summary>
        public float EffectiveMaxYawDeg => MaxYawDeg > 0.01f ? MaxYawDeg : 180f;
        /// <summary>True only for intentionally restricted fixed/casemate weapons (e.g. ±10° Fixed Lasers).</summary>
        public bool IsFixedArc => MaxYawDeg > 0.01f && MaxYawDeg < 179f;

        [Header("Projectile & Homing")]
        public float ProjectileSpeed = 160f;
        public float MaxTravelDistance = 5000f;
        public bool IsInstantBeam = false;
        public bool IsHoming = false;
        public float HomingTurnRateDeg = 95f;
        public float MissileHealth = 25f;

        [Header("Point Defense / Interception")]
        public bool CanInterceptMissiles = false;
        public float InterceptRange = 42f;
        public float FlakProximityRadius = 2.2f;

        [Header("Live Resource Drain")]
        public float PowerCostPerShot = 0f;
        public float AmmoCostPerShot = 4f;

        [Header("Visuals")]
        public Color ProjectileColor = new Color(1f, 0.78f, 0.25f, 1f);
        public Vector3 ProjectileScale = new Vector3(0.22f, 0.22f, 1.6f);

        /// <summary>
        /// Generates a balanced default WeaponDefinitionSO in memory if a Weapon block has none assigned yet.
        /// </summary>
        public static WeaponDefinitionSO CreateRuntimeFallback(WeaponArchetype archetype)
        {
            var def = CreateInstance<WeaponDefinitionSO>();
            def.Archetype = archetype;

            switch (archetype)
            {
                case WeaponArchetype.IonEmpCannon:
                    def.WeaponId = "fallback_ion";
                    def.DisplayName = "Ion / EMP Cannon";
                    def.Range = 95f;
                    def.FireCooldownSeconds = 1.4f;
                    def.BaseDamage = 48f;
                    def.ShieldMultiplier = 2.5f;
                    def.HullMultiplier = 0.25f;
                    def.ArmorPenetration = 8f;
                    def.SmallTargetMultiplier = 1.0f;
                    def.LargeTargetMultiplier = 1.0f;
                    def.InternalPenetrationDepth = 0f;
                    def.EmpDisruptionDuration = 4.0f;
                    def.CanRicochet = false;
                    def.TrackingDegPerSec = 65f;
                    def.FireAngleToleranceDeg = 6f;
                    def.RecoilDistance = 0.08f;
                    def.ProjectileSpeed = 125f;
                    def.PowerCostPerShot = 26f;
                    def.AmmoCostPerShot = 0f;
                    def.ProjectileColor = new Color(0.22f, 0.85f, 1f, 1f);
                    def.ProjectileScale = new Vector3(0.26f, 0.26f, 1.5f);
                    break;

                case WeaponArchetype.HeavyArtillery:
                    def.WeaponId = "fallback_artillery";
                    def.DisplayName = "Heavy Artillery Railgun";
                    def.Range = 175f;
                    def.FireCooldownSeconds = 3.4f;
                    def.BaseDamage = 150f;
                    def.ShieldMultiplier = 0.75f;
                    def.HullMultiplier = 1.25f;
                    def.ArmorPenetration = 40f;
                    def.SmallTargetMultiplier = 0.8f;
                    def.LargeTargetMultiplier = 1.35f;
                    def.InternalPenetrationDepth = 5.5f;
                    def.InternalDamageTransfer = 0.85f;
                    def.CanRicochet = true;
                    def.TrackingDegPerSec = 18f;
                    def.FireAngleToleranceDeg = 3.5f;
                    def.RecoilDistance = 0.35f;
                    def.ProjectileSpeed = 210f;
                    def.PowerCostPerShot = 8f;
                    def.AmmoCostPerShot = 6f;
                    def.ProjectileColor = new Color(1f, 0.62f, 0.15f, 1f);
                    def.ProjectileScale = new Vector3(0.28f, 0.28f, 2.4f);
                    break;

                case WeaponArchetype.FlakPointDefense:
                    def.WeaponId = "fallback_flak_pd";
                    def.DisplayName = "Flak Point-Defense Laser";
                    def.Range = 65f;
                    def.FireCooldownSeconds = 0.24f;
                    def.BaseDamage = 14f;
                    def.ShieldMultiplier = 0.55f;
                    def.HullMultiplier = 0.85f;
                    def.ArmorPenetration = 4f;
                    def.SmallTargetMultiplier = 2.2f;
                    def.LargeTargetMultiplier = 0.25f;
                    def.InternalPenetrationDepth = 0f;
                    def.CanRicochet = true;
                    def.TrackingDegPerSec = 220f;
                    def.FireAngleToleranceDeg = 8f;
                    def.RecoilDistance = 0.04f;
                    def.ProjectileSpeed = 320f;
                    def.IsInstantBeam = true;
                    def.CanInterceptMissiles = true;
                    def.InterceptRange = 52f;
                    def.FlakProximityRadius = 2.5f;
                    def.PowerCostPerShot = 4f;
                    def.AmmoCostPerShot = 0f;
                    def.ProjectileColor = new Color(0.35f, 1f, 0.45f, 1f);
                    def.ProjectileScale = new Vector3(0.11f, 0.11f, 1.0f);
                    break;

                case WeaponArchetype.MissileTorpedo:
                    def.WeaponId = "fallback_missile";
                    def.DisplayName = "Homing Torpedo Launcher";
                    def.Range = 155f;
                    def.FireCooldownSeconds = 4.0f;
                    def.BurstCount = 2;
                    def.BurstIntervalSeconds = 0.22f;
                    def.BaseDamage = 95f;
                    def.ShieldMultiplier = 0.9f;
                    def.HullMultiplier = 1.2f;
                    def.ArmorPenetration = 28f;
                    def.SmallTargetMultiplier = 0.65f;
                    def.LargeTargetMultiplier = 1.3f;
                    def.InternalPenetrationDepth = 3.5f;
                    def.InternalDamageTransfer = 0.7f;
                    def.CanRicochet = false;
                    def.TrackingDegPerSec = 55f;
                    def.FireAngleToleranceDeg = 18f;
                    def.RecoilDistance = 0.12f;
                    def.ProjectileSpeed = 42f;
                    def.IsHoming = true;
                    def.HomingTurnRateDeg = 105f;
                    def.MissileHealth = 22f;
                    def.PowerCostPerShot = 0f;
                    def.AmmoCostPerShot = 5f;
                    def.ProjectileColor = new Color(1f, 0.28f, 0.22f, 1f);
                    def.ProjectileScale = new Vector3(0.30f, 0.30f, 1.35f);
                    break;
            }

            return def;
        }
    }
}