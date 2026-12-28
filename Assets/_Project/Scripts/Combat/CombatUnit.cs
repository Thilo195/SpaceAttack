using System;
using System.Collections.Generic;
using UnityEngine;
using VoxelStarship.Compiler;

namespace VoxelStarship.Combat
{
    public enum CombatStance
    {
        HoldPosition = 0,
        EngagePursue = 1,
        MaintainOptimalRange = 2
    }

    public enum AttackOrderMode
    {
        /// <summary>Simple Cosmoteer-style focus-fire: stay in place if in weapon range and turn nose/guns toward the enemy (or close to range if too far).</summary>
        DirectEngage = 0,
        /// <summary>Tactical standoff: maintain exact player-chosen distance, relative orbit angle, and 360-degree firing/broadside angle.</summary>
        TacticalStandoff = 1
    }

    [Serializable]
    public struct TacticalAttackOrder
    {
        public bool IsActive;
        public AttackOrderMode Mode;
        public CombatUnit Target;
        /// <summary>Desired standoff position in the enemy target's local frame (rotates with the enemy).</summary>
        public Vector3 TargetLocalOffset;
        /// <summary>Lateral/vertical multi-ship formation slot offset in the enemy target's local frame.</summary>
        public Vector3 FormationLocalSlotOffset;
        /// <summary>Our ship's desired facing angle relative to the line toward the enemy (0=nose-on, 90=broadside, 180=stern).</summary>
        public float FacingOffsetYawDeg;
    }

    [RequireComponent(typeof(CompiledShip))]
    public class CombatUnit : MonoBehaviour
    {
        public static readonly List<CombatUnit> AllUnits = new();

        [Header("Combat State")]
        public CombatStance Stance = CombatStance.EngagePursue;
        public float PreferredCombatRange = 45f;
        public CombatUnit AssignedTarget;
        public TacticalAttackOrder AttackOrder;

        public CompiledShip Compiled { get; private set; }
        public ShipStats Stats { get; private set; }
        public ShipMotor Motor { get; private set; }
        public UnitVisualFeedback Visuals { get; private set; }
        public List<TurretController> TurretControllers { get; } = new();
        public float EffectiveMaxWeaponRange { get; private set; } = 60f;

        public int TeamId => Stats != null ? Stats.TeamId : 0;
        public bool IsPlayerUnit => TeamId == 0;
        public bool IsAlive => Stats != null && !Stats.IsDestroyed;
        public bool IsSelected { get; private set; }
        public bool HasActiveAttackOrder => AttackOrder.IsActive && AttackOrder.Target != null && AttackOrder.Target.IsAlive;

        public event Action<bool> OnSelectionChanged;

        private void Awake()
        {
            Compiled = GetComponent<CompiledShip>();
            Stats = GetComponent<ShipStats>();
            Motor = GetComponent<ShipMotor>() ?? gameObject.AddComponent<ShipMotor>();
            Visuals = GetComponent<UnitVisualFeedback>() ?? gameObject.AddComponent<UnitVisualFeedback>();
        }

        private void Start()
        {
            InitializeTurrets();
        }

        private void Update()
        {
            if (!IsAlive || !AttackOrder.IsActive) return;

            if (AttackOrder.Target == null || !AttackOrder.Target.IsAlive)
            {
                ClearAttackOrder();
                return;
            }

            if (Motor != null)
            {
                if (AttackOrder.Mode == AttackOrderMode.DirectEngage)
                {
                    UpdateDirectEngageOrder();
                }
                else
                {
                    ComputeAttackSlotAndFacing(out Vector3 worldSlot, out Vector3 worldFacing);
                    Motor.SetTacticalTrackingDestination(worldSlot, worldFacing);
                }
            }
        }

        private void UpdateDirectEngageOrder()
        {
            CombatUnit enemy = AttackOrder.Target;
            Vector3 enemyAimPos = (enemy.Compiled != null && enemy.Compiled.VoxelDamageGrid != null)
                ? enemy.Compiled.VoxelDamageGrid.GetLivingAimCenterWorld()
                : enemy.transform.position;
            Vector3 toEnemy = enemyAimPos - transform.position;
            float dist = toEnemy.magnitude;
            float sensorCap = Stats != null ? Stats.SensorRange * 0.90f : EffectiveMaxWeaponRange;
            float engageRange = Mathf.Max(20f, Mathf.Min(EffectiveMaxWeaponRange * 0.85f, sensorCap));

            // Already in firing range (or on Hold Position): stay stationary and pivot front/guns straight at the enemy!
            if (dist <= engageRange || Stance == CombatStance.HoldPosition)
            {
                Motor.SetStationaryFacing(toEnemy);
            }
            else
            {
                // Out of weapon range: close directly toward the enemy until comfortably inside firing range
                Vector3 dir = dist > 0.01f ? toEnemy / dist : transform.forward;
                Vector3 stopPoint = enemyAimPos - dir * (engageRange * 0.82f);
                Motor.SetTacticalTrackingDestination(stopPoint, dir);
            }
        }

        public void ComputeAttackSlotAndFacing(out Vector3 worldSlot, out Vector3 worldFacing)
        {
            CombatUnit enemy = AttackOrder.Target;
            Quaternion enemyRot = enemy.Motor != null ? enemy.Motor.HeadingRotation : enemy.transform.rotation;
            Vector3 enemyPos = enemy.transform.position;

            worldSlot = enemyPos + enemyRot * (AttackOrder.TargetLocalOffset + AttackOrder.FormationLocalSlotOffset);

            Vector3 toEnemy = enemyPos - worldSlot;
            Vector3 toEnemyFlat = Vector3.ProjectOnPlane(toEnemy, Vector3.up);
            if (toEnemyFlat.sqrMagnitude < 0.01f)
            {
                // Directly above or below the enemy -> align base reference with enemy heading
                toEnemyFlat = Vector3.ProjectOnPlane(enemyRot * Vector3.forward, Vector3.up);
                if (toEnemyFlat.sqrMagnitude < 0.01f) toEnemyFlat = Vector3.forward;
            }

            worldFacing = Quaternion.AngleAxis(AttackOrder.FacingOffsetYawDeg, Vector3.up) * toEnemyFlat.normalized;
        }

        private void OnEnable()
        {
            if (!AllUnits.Contains(this)) AllUnits.Add(this);
            if (Stats != null)
            {
                Stats.OnShipDestroyed += HandleShipDestroyed;
                Stats.OnShieldShattered += HandleShieldShattered;
            }
            if (Compiled != null && Compiled.VoxelDamageGrid != null)
            {
                Compiled.VoxelDamageGrid.VelocityProvider = () => Motor != null ? Motor.CurrentVelocity : Vector3.zero;
                Compiled.VoxelDamageGrid.OnBlockPhysicallyDestroyed += HandleBlockPhysicallyDestroyed;
                Compiled.VoxelDamageGrid.OnVolatileBlastDetonated += HandleVolatileBlastDetonated;
            }
        }

        private void OnDisable()
        {
            AllUnits.Remove(this);
            if (Stats != null)
            {
                Stats.OnShipDestroyed -= HandleShipDestroyed;
                Stats.OnShieldShattered -= HandleShieldShattered;
            }
            if (Compiled != null && Compiled.VoxelDamageGrid != null)
            {
                Compiled.VoxelDamageGrid.OnBlockPhysicallyDestroyed -= HandleBlockPhysicallyDestroyed;
                Compiled.VoxelDamageGrid.OnVolatileBlastDetonated -= HandleVolatileBlastDetonated;
            }
        }

        private void HandleShieldShattered(ShipStats _)
        {
            Compiled?.VoxelDamageGrid?.AutopsyReport?.RecordEvent(new AutopsyEvent
            {
                Type = AutopsyEventType.ShieldShattered,
                Summary = "SHIELDS SHATTERED!"
            });
        }

        private void HandleBlockPhysicallyDestroyed(Vector3 worldPos, bool isSevered)
        {
            if (isSevered || ProjectilePoolManager.Instance == null) return;
            ProjectilePoolManager.Instance.SpawnImpactVfx(worldPos, new Color(1f, 0.38f, 0.10f), 1.85f, 0.34f);
        }

        private void HandleVolatileBlastDetonated(Vector3 worldPos, float blastRadius)
        {
            if (ProjectilePoolManager.Instance == null) return;
            ProjectilePoolManager.Instance.SpawnImpactVfx(worldPos, new Color(1f, 0.55f, 0.08f), blastRadius * 1.35f, 0.55f);
            ProjectilePoolManager.Instance.SpawnImpactVfx(worldPos, new Color(1f, 0.92f, 0.65f), blastRadius * 0.75f, 0.30f);
        }

        public void InitializeTurrets()
        {
            TurretControllers.Clear();
            EffectiveMaxWeaponRange = Mathf.Max(30f, PreferredCombatRange);
            if (Compiled == null) return;

            float maxRange = 0f;
            float minMainWeaponRange = float.MaxValue;
            for (int i = 0; i < Compiled.Turrets.Count; i++)
            {
                TurretMount mount = Compiled.Turrets[i];
                if (mount == null) continue;

                var ctrl = mount.GetComponent<TurretController>() ?? mount.gameObject.AddComponent<TurretController>();
                ctrl.Initialize(this);
                TurretControllers.Add(ctrl);

                if (ctrl.Weapon != null && ctrl.Weapon.Range > 1f)
                {
                    if (ctrl.Weapon.Range > maxRange)
                        maxRange = ctrl.Weapon.Range;

                    // Track shortest primary offensive weapon (excluding short-range Flak PD) so mixed-loadout ships
                    // (e.g. Rockets + Fixed Lasers) close far enough for BOTH rockets AND lasers to fire!
                    if (ctrl.Weapon.Archetype != VoxelStarship.Core.WeaponArchetype.FlakPointDefense
                        && ctrl.Weapon.Range < minMainWeaponRange)
                    {
                        minMainWeaponRange = ctrl.Weapon.Range;
                    }
                }
            }

            if (maxRange > 1f)
            {
                EffectiveMaxWeaponRange = minMainWeaponRange < float.MaxValue ? minMainWeaponRange : maxRange;
                PreferredCombatRange = Mathf.Clamp(EffectiveMaxWeaponRange * 0.72f, 35f, 175f);
            }
        }

        public void SetSelected(bool selected)
        {
            if (IsSelected == selected) return;
            IsSelected = selected;
            OnSelectionChanged?.Invoke(selected);
        }

        public void SetStance(CombatStance newStance)
        {
            Stance = newStance;
            if (newStance == CombatStance.HoldPosition && Motor != null)
            {
                Motor.ClearMoveOrder();
            }
        }

        public void IssueMoveOrder(Vector3 worldDestination, Vector3? formationForward = null)
        {
            if (!IsAlive || Motor == null) return;
            AttackOrder.IsActive = false;
            AssignedTarget = null;
            Motor.SetMoveDestination(worldDestination, formationForward);
        }

        /// <summary>
        /// Simple Cosmoteer-style Attack order (quick RMB click on enemy):
        /// Focuses all guns on the enemy and turns the ship's nose toward them while staying stationary if in range
        /// (or flying straight into weapon range if too far).
        /// </summary>
        public void IssueAttackTargetOrder(CombatUnit enemy)
        {
            if (!IsAlive || enemy == null || !enemy.IsAlive || enemy.TeamId == TeamId) return;

            AssignedTarget = enemy;
            AttackOrder = new TacticalAttackOrder
            {
                IsActive = true,
                Mode = AttackOrderMode.DirectEngage,
                Target = enemy
            };

            if (Motor != null)
            {
                UpdateDirectEngageOrder();
            }
        }

        public void IssueTacticalAttackOrder(
            CombatUnit enemy,
            Vector3 targetLocalOffset,
            float facingOffsetYawDeg,
            Vector3 formationLocalSlotOffset)
        {
            if (!IsAlive || enemy == null || !enemy.IsAlive || enemy.TeamId == TeamId) return;

            AssignedTarget = enemy;
            AttackOrder = new TacticalAttackOrder
            {
                IsActive = true,
                Mode = AttackOrderMode.TacticalStandoff,
                Target = enemy,
                TargetLocalOffset = targetLocalOffset,
                FormationLocalSlotOffset = formationLocalSlotOffset,
                FacingOffsetYawDeg = facingOffsetYawDeg
            };

            if (Motor != null)
            {
                ComputeAttackSlotAndFacing(out Vector3 worldSlot, out Vector3 worldFacing);
                Motor.SetTacticalTrackingDestination(worldSlot, worldFacing);
            }
        }

        public void ClearAttackOrder()
        {
            AttackOrder.IsActive = false;
            AttackOrder.Target = null;
            AssignedTarget = null;
            Motor?.ClearMoveOrder();
        }

        public void StopMovement()
        {
            AttackOrder.IsActive = false;
            Motor?.ClearMoveOrder();
        }

        private void HandleShipDestroyed(ShipStats _)
        {
            SetSelected(false);
            Vector3 deathVel = Motor != null ? Motor.CurrentVelocity : Vector3.zero;
            Motor?.ClearMoveOrder();
            Compiled?.SetAllEngineThrottle(0f);

            // Finalize Ship Autopsy Report before shattering into wreckage
            if (Compiled != null && Compiled.VoxelDamageGrid != null && Compiled.VoxelDamageGrid.AutopsyReport != null)
            {
                Compiled.VoxelDamageGrid.AutopsyReport.FinalizeDestruction(Compiled.VoxelDamageGrid.InferCauseOfDeath());
            }

            // Physically shatter the surviving hull into 2-4 tumbling wreckage hulks!
            Compiled?.VoxelDamageGrid?.BreakApartIntoWreckage(deathVel);

            float blastRadius = Stats != null ? Mathf.Max(4f, Stats.BoundingRadius * 2.2f) : 5f;
            ProjectilePoolManager.Instance?.SpawnImpactVfx(transform.position, new Color(1f, 0.45f, 0.1f), blastRadius, 0.65f);
            ProjectilePoolManager.Instance?.SpawnImpactVfx(transform.position, new Color(1f, 0.88f, 0.55f), blastRadius * 0.6f, 0.35f);

            // Disable colliders and original ship renderers (detached hulks live independently in world space)
            foreach (Collider c in GetComponentsInChildren<Collider>()) c.enabled = false;
            foreach (Renderer r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            Destroy(gameObject, 1.5f);
        }
    }
}