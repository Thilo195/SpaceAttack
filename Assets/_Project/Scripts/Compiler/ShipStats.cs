using System;
using UnityEngine;

namespace VoxelStarship.Compiler
{
    public class ShipStats : MonoBehaviour
    {
        [Header("Identity")]
        public string BlueprintId;
        public string ShipName = "Vessel";
        public string ShipClass = "Corvette";
        public int TeamId = 0;

        [Header("Baked Mobility Stats")]
        public float TotalMass = 100f;
        public float MomentOfInertia = 100f;
        public float EffectiveThrust = 0f;
        public float ForwardThrust = 0f;
        public float ReverseThrust = 0f;
        public float LateralThrust = 0f;
        public float VerticalThrust = 0f;

        public float MaxSpeed = 0f;
        public float Acceleration = 0f;
        public float ForwardAccel = 0f;
        public float ReverseAccel = 0f;
        public float RightAccel = 0f;
        public float LeftAccel = 0f;
        public float UpAccel = 0f;
        public float DownAccel = 0f;
        public float BrakingDecel = 0f;
        public float TurnRateDegPerSec = 0f;
        public float EffectiveGyroTorque = 0f;
        public float ThrusterRampUpSeconds = 0.65f;

        [Header("Command & Power Network")]
        public int CommandPointsProvided = 0;
        public int CommandPointsUsed = 0;
        [Range(0.2f, 1f)]
        public float CommandEfficiency = 1f;
        public int UnpoweredBlockCount = 0;
        public int OverloadedCableCount = 0;

        public bool CanMove => EffectiveThrust > 0.01f && MaxSpeed > 0.01f;
        public bool CanTurn => TurnRateDegPerSec > 0.01f && (EffectiveThrust > 0.01f || EffectiveGyroTorque > 0.01f);

        [Header("Baked Defense Stats")]
        public float MaxHull = 500f;
        public float CurrentHull = 500f;
        public float AverageArmorValue = 10f;
        public float AverageRicochetBonus = 0f;

        public float MaxShield = 0f;
        public float CurrentShield = 0f;
        public float ShieldRegenPerSec = 0f;
        public float ShieldRegenDelay = 4f;
        [Range(0f, 0.6f)]
        [Tooltip("Fractional damage reduction on incoming shield hits (from Shield Hardener upgrade modules).")]
        public float ShieldDamageResistance = 0f;
        [Range(0.1f, 0.5f)]
        [Tooltip("Fraction of MaxShield required before a shattered shield comes back online.")]
        public float ShieldRebootFraction = 0.25f;

        [Header("Baked Resource Pools")]
        public float MaxPower = 100f;
        public float CurrentPower = 100f;
        public float PowerRegenPerSec = 10f;

        public float MaxAmmo = 0f;
        public float CurrentAmmo = 0f;
        public float MaxFuel = 0f;
        public float CurrentFuel = 0f;
        public float MaxCargo = 0f;
        public float CurrentCargo = 0f;
        public int ActiveCargoBayCount = 0;

        [Header("Sensors & Dimensions")]
        public float SensorRange = 180f;
        public float BoundingRadius = 5f;

        [Header("Runtime State")]
        [SerializeField] private float shieldDelayTimer;
        [SerializeField] private float empDisruptionTimer;
        [SerializeField] private bool isShieldBroken;
        [SerializeField] private bool isDestroyed;

        public bool IsDestroyed => isDestroyed;
        public bool IsShieldBroken => isShieldBroken;
        public bool HasActiveShield => MaxShield > 0f && !isShieldBroken && CurrentShield > 0.01f;
        public bool IsEmpDisrupted => empDisruptionTimer > 0f;
        public float EmpDisruptionRemaining => empDisruptionTimer;
        public float EmpMovementMultiplier => IsEmpDisrupted ? 0.45f : 1f;
        public float EmpTurretMultiplier => IsEmpDisrupted ? 0.55f : 1f;

        public bool IsSmallClass => ShipClass == "Fighter" || ShipClass == "Corvette";

        public float HullNormalized => MaxHull > 0f ? Mathf.Clamp01(CurrentHull / MaxHull) : 0f;
        public float ShieldNormalized => MaxShield > 0f ? Mathf.Clamp01(CurrentShield / MaxShield) : 0f;
        public float PowerNormalized => MaxPower > 0f ? Mathf.Clamp01(CurrentPower / MaxPower) : 0f;
        public float AmmoNormalized => MaxAmmo > 0f ? Mathf.Clamp01(CurrentAmmo / MaxAmmo) : 1f;
        public float FuelNormalized => MaxFuel > 0f ? Mathf.Clamp01(CurrentFuel / MaxFuel) : 1f;
        public float CargoNormalized => MaxCargo > 0f ? Mathf.Clamp01(CurrentCargo / MaxCargo) : 0f;

        public event Action<ShipStats> OnStatsChanged;
        public event Action<ShipStats> OnShieldShattered;
        public event Action<ShipStats> OnShipDestroyed;

        private void Update()
        {
            if (isDestroyed) return;

            bool dirty = false;

            if (empDisruptionTimer > 0f)
            {
                empDisruptionTimer = Mathf.Max(0f, empDisruptionTimer - Time.deltaTime);
                dirty = true;
            }

            if (CurrentPower < MaxPower && PowerRegenPerSec > 0f)
            {
                float regenScale = IsEmpDisrupted ? 0.5f : 1f;
                CurrentPower = Mathf.Min(MaxPower, CurrentPower + PowerRegenPerSec * regenScale * Time.deltaTime);
                dirty = true;
            }

            if (shieldDelayTimer > 0f)
            {
                shieldDelayTimer -= Time.deltaTime;
            }
            else if (!IsEmpDisrupted && MaxShield > 0f && CurrentShield < MaxShield && ShieldRegenPerSec > 0f)
            {
                CurrentShield = Mathf.Min(MaxShield, CurrentShield + ShieldRegenPerSec * Time.deltaTime);
                if (isShieldBroken && CurrentShield >= MaxShield * ShieldRebootFraction)
                {
                    isShieldBroken = false; // Shield reboots cleanly once threshold is met
                }
                dirty = true;
            }

            if (dirty) OnStatsChanged?.Invoke(this);
        }

        public void ResetLivePools()
        {
            CurrentHull = MaxHull;
            CurrentShield = MaxShield;
            CurrentPower = MaxPower;
            CurrentAmmo = MaxAmmo;
            CurrentFuel = MaxFuel;
            CurrentCargo = MaxCargo;
            shieldDelayTimer = 0f;
            empDisruptionTimer = 0f;
            isShieldBroken = false;
            isDestroyed = false;
            OnStatsChanged?.Invoke(this);
        }

        public void ApplyEmpDisruption(float durationSeconds)
        {
            if (isDestroyed || durationSeconds <= 0f) return;
            empDisruptionTimer = Mathf.Max(empDisruptionTimer, durationSeconds);
            shieldDelayTimer = Mathf.Max(shieldDelayTimer, durationSeconds);
            OnStatsChanged?.Invoke(this);
        }

        public bool TryConsumePower(float amount)
        {
            if (amount <= 0f) return true;
            if (CurrentPower < amount) return false;
            CurrentPower -= amount;
            OnStatsChanged?.Invoke(this);
            return true;
        }

        public bool TryConsumeAmmo(float amount)
        {
            if (amount <= 0f) return true;
            if (CurrentAmmo < amount) return false;
            CurrentAmmo -= amount;
            OnStatsChanged?.Invoke(this);
            return true;
        }

        public float ApplyShieldDamage(float rawDamage, float shieldMultiplier = 1f)
        {
            if (isDestroyed || !HasActiveShield || rawDamage <= 0f) return rawDamage;

            shieldDelayTimer = ShieldRegenDelay;
            float resistMult = 1f - Mathf.Clamp(ShieldDamageResistance, 0f, 0.6f);
            float effectiveShieldDmg = rawDamage * Mathf.Max(0.01f, shieldMultiplier) * resistMult;

            if (effectiveShieldDmg < CurrentShield)
            {
                CurrentShield -= effectiveShieldDmg;
                OnStatsChanged?.Invoke(this);
                return 0f;
            }

            float absorbedFraction = CurrentShield / effectiveShieldDmg;
            CurrentShield = 0f;
            isShieldBroken = true;
            OnShieldShattered?.Invoke(this);
            OnStatsChanged?.Invoke(this);
            return rawDamage * (1f - absorbedFraction);
        }

        public void ApplyHullDamage(float damage)
        {
            if (isDestroyed || damage <= 0f) return;

            // Sustained hull hits suppress broken shield recharge so shields never flicker back on mid-fire
            if (MaxShield > 0f)
            {
                shieldDelayTimer = Mathf.Max(shieldDelayTimer, ShieldRegenDelay);
            }

            CurrentHull = Mathf.Max(0f, CurrentHull - damage);
            OnStatsChanged?.Invoke(this);

            if (CurrentHull <= 0f)
            {
                isDestroyed = true;
                OnShipDestroyed?.Invoke(this);
            }
        }
    }
}