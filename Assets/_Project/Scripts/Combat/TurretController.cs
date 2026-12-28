using UnityEngine;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.Combat
{
    [RequireComponent(typeof(TurretMount))]
    public class TurretController : MonoBehaviour
    {
        [Header("Own-Hull LOS Settings")]
        [SerializeField] private float ownHullCheckDistance = 12f;
        [SerializeField] private float fireSpreadDegrees = 0.35f;

        private CombatUnit _owner;
        private TurretMount _mount;
        private WeaponDefinitionSO _weapon;

        private CombatUnit _currentShipTarget;
        private CombatProjectile _currentMissileTarget;
        private RuntimeBlockState _lockedAimBlock;
        private int _aimSeed;
        private float _aimRepickTimer;

        private float _cooldownTimer;
        private int _burstRemaining;
        private float _burstTimer;
        private float _retargetTimer;

        private Vector3 _barrelRestLocalPos;
        private float _currentRecoilOffset;
        private bool _ownsClonedWeapon;

        public WeaponDefinitionSO Weapon => _weapon;
        public bool IsBlockedByOwnHull { get; private set; }
        public string StatusReason { get; private set; } = "INIT";
        public float LastAngleToTargetDeg { get; private set; }
        public bool HasAmmoFeed => _mount == null
                                   || _mount.RequiredAmmoKind == AmmoKind.None
                                   || (_mount.LinkedAmmoPool != null && (_weapon == null || _mount.LinkedAmmoPool.HasAmmo(_weapon.AmmoCostPerShot)));

        private void OnDestroy()
        {
            if (_ownsClonedWeapon && _weapon != null)
            {
                WeaponDefinitionSO sourceAsset = _mount != null && _mount.SourceDefinition != null
                    ? _mount.SourceDefinition.WeaponDefinition
                    : null;
                if (_weapon != sourceAsset)
                {
                    Destroy(_weapon);
                }
                _weapon = null;
                _ownsClonedWeapon = false;
            }
        }

        public void Initialize(CombatUnit owner)
        {
            // Clean up any previous runtime-cloned SO if Initialize is called more than once
            if (_ownsClonedWeapon && _weapon != null)
            {
                WeaponDefinitionSO prevSource = _mount != null && _mount.SourceDefinition != null
                    ? _mount.SourceDefinition.WeaponDefinition
                    : null;
                if (_weapon != prevSource)
                    Destroy(_weapon);
                _ownsClonedWeapon = false;
                _weapon = null;
            }

            _owner = owner;
            _mount = GetComponent<TurretMount>();

            if (_mount.SourceDefinition != null && _mount.SourceDefinition.WeaponDefinition != null)
            {
                _weapon = _mount.SourceDefinition.WeaponDefinition;
                _ownsClonedWeapon = false;
            }
            else
            {
                _weapon = WeaponDefinitionSO.CreateRuntimeFallback(InferArchetype(_mount.SourceDefinition));
                _ownsClonedWeapon = true;
            }

            // Apply multistructure Energy Weapon Hub upgrades onto a per-turret cloned WeaponDefinitionSO
            if (_mount != null && _mount.UpgradeModifiers.HasAnyUpgrade && _weapon != null)
            {
                if (!_ownsClonedWeapon)
                {
                    _weapon = Instantiate(_weapon);
                    _ownsClonedWeapon = true;
                }

                WeaponUpgradeModifiers mods = _mount.UpgradeModifiers;
                _weapon.Range *= Mathf.Max(0.5f, mods.RangeMultiplier);
                _weapon.FireCooldownSeconds /= Mathf.Max(0.25f, mods.FireRateMultiplier);
                _weapon.BaseDamage *= Mathf.Max(0.5f, mods.DamageMultiplier);
                _weapon.ArmorPenetration += mods.BonusArmorPenetration;
                _weapon.HullMultiplier += mods.BonusHullMultiplier;
                _weapon.PowerCostPerShot *= Mathf.Max(1f, mods.ShotPowerCostMultiplier);
            }

            if (_mount.BarrelPitchTransform != null)
            {
                _barrelRestLocalPos = _mount.BarrelPitchTransform.localPosition;
            }

            _retargetTimer = Random.Range(0f, 0.15f);
            _aimSeed = Random.Range(1, 100000);
        }

        private void Update()
        {
            if (_owner == null || !_owner.IsAlive || _weapon == null) { StatusReason = "NO_WEAPON"; return; }
            if (_mount != null && _mount.PowerEfficiency <= 0.01f) { StatusReason = "UNPOWERED"; return; }
            if (!HasAmmoFeed) { StatusReason = "NO_AMMO"; return; }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            RecoverBarrelRecoil(dt);

            float efficiencyScale = (_mount != null ? _mount.PowerEfficiency : 1f) * _owner.Stats.CommandEfficiency;
            float cooldownDt = dt * Mathf.Clamp(efficiencyScale, 0.25f, 1f);

            if (_cooldownTimer > 0f) _cooldownTimer -= cooldownDt;
            if (_burstTimer > 0f) _burstTimer -= cooldownDt;

            _retargetTimer -= dt;
            if (_retargetTimer <= 0f || !IsCurrentTargetValid())
            {
                AcquireTarget();
                _retargetTimer = 0.25f;
            }

            if (!TryGetAimPoint(out Vector3 aimPoint))
            {
                IsBlockedByOwnHull = false;
                StatusReason = "NO_TARGET";
                return;
            }

            float trackingSpeed = _weapon.TrackingDegPerSec * _owner.Stats.EmpTurretMultiplier * Mathf.Clamp(efficiencyScale, 0.25f, 1f);
            float angleToTarget = RotateTowardPoint(aimPoint, trackingSpeed, dt);
            LastAngleToTargetDeg = angleToTarget;

            bool readyToFire = _burstRemaining > 0 ? (_burstTimer <= 0f) : (_cooldownTimer <= 0f);
            if (!readyToFire) { StatusReason = "RELOAD"; return; }

            float fireTol = _weapon.IsFixedArc ? Mathf.Max(_weapon.FireAngleToleranceDeg, 5.5f) : _weapon.FireAngleToleranceDeg;
            if (angleToTarget > fireTol) { StatusReason = $"ARC({angleToTarget:0.#}°)"; return; }

            IsBlockedByOwnHull = CheckOwnHullObstruction(aimPoint);
            if (IsBlockedByOwnHull) { StatusReason = "OWN_HULL"; return; }

            if (_weapon.PowerCostPerShot > 0f && _owner.Stats.CurrentPower < _weapon.PowerCostPerShot)
            {
                StatusReason = $"LOW_PWR({_owner.Stats.CurrentPower:0}/{_weapon.PowerCostPerShot:0})";
                return;
            }

            StatusReason = "FIRING";
            TryFireShot(aimPoint);
        }

        private void AcquireTarget()
        {
            CombatUnit prevTarget = _currentShipTarget;
            _currentMissileTarget = null;
            _currentShipTarget = null;

            if (_weapon.CanInterceptMissiles)
            {
                _currentMissileTarget = SensorNetwork.FindNearestEnemyMissile(_owner, _weapon.InterceptRange);
                if (_currentMissileTarget != null) return;
            }

            _currentShipTarget = SensorNetwork.FindBestEnemyTarget(_owner, _weapon);
            if (_currentShipTarget != prevTarget)
            {
                _lockedAimBlock = null;
                _aimRepickTimer = 0f;
            }
        }

        private bool IsCurrentTargetValid()
        {
            if (_currentMissileTarget != null)
            {
                if (!_currentMissileTarget.IsActive) return false;
                float dSqr = (_currentMissileTarget.transform.position - transform.position).sqrMagnitude;
                return dSqr <= _weapon.InterceptRange * _weapon.InterceptRange;
            }

            if (_currentShipTarget != null)
            {
                if (!_currentShipTarget.IsAlive) return false;
                float targetRadius = _currentShipTarget.Stats != null ? _currentShipTarget.Stats.BoundingRadius : 0f;
                float effRange = _weapon.Range + targetRadius;
                float dSqr = (_currentShipTarget.transform.position - transform.position).sqrMagnitude;
                if (dSqr > effRange * effRange) return false;
                if (_currentShipTarget == _owner.AssignedTarget) return true;
                return SensorNetwork.IsDetectedByTeam(_owner.TeamId, _currentShipTarget.transform.position);
            }

            return false;
        }

        private bool TryGetAimPoint(out Vector3 aimPoint)
        {
            Vector3 muzzlePos = _mount.MuzzlePoint != null ? _mount.MuzzlePoint.position : transform.position;

            if (_currentMissileTarget != null && _currentMissileTarget.IsActive)
            {
                aimPoint = PredictInterceptExact(muzzlePos, _currentMissileTarget.transform.position, _currentMissileTarget.Velocity, _weapon.ProjectileSpeed);
                return true;
            }

            if (_currentShipTarget != null && _currentShipTarget.IsAlive)
            {
                Vector3 targetPoint = GetAimPointOnUnit(_currentShipTarget, muzzlePos);
                Vector3 targetVel = _currentShipTarget.Motor != null ? _currentShipTarget.Motor.CurrentVelocity : Vector3.zero;
                aimPoint = _weapon.IsInstantBeam
                    ? targetPoint
                    : PredictInterceptExact(muzzlePos, targetPoint, targetVel, _weapon.ProjectileSpeed);
                return true;
            }

            aimPoint = Vector3.zero;
            return false;
        }

        private float RotateTowardPoint(Vector3 worldTarget, float trackingDegPerSec, float dt)
        {
            if (_mount.BaseYawTransform == null || _mount.BarrelPitchTransform == null)
            {
                Vector3 fallbackDir = (worldTarget - transform.position).normalized;
                return Vector3.Angle(transform.forward, fallbackDir);
            }

            Vector3 localDir = transform.InverseTransformPoint(worldTarget) - _mount.BaseYawTransform.localPosition;
            if (localDir.sqrMagnitude < 0.0001f) return 0f;

            float desiredYaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            bool isFixedMount = _weapon.IsFixedArc;
            if (isFixedMount)
            {
                float maxYaw = _weapon.EffectiveMaxYawDeg;
                desiredYaw = Mathf.Clamp(desiredYaw, -maxYaw, maxYaw);
            }

            Quaternion targetYawRot = Quaternion.Euler(0f, desiredYaw, 0f);
            _mount.BaseYawTransform.localRotation = Quaternion.RotateTowards(
                _mount.BaseYawTransform.localRotation,
                targetYawRot,
                trackingDegPerSec * dt
            );

            Vector3 inYawSpace = _mount.BaseYawTransform.InverseTransformPoint(worldTarget) - _mount.BarrelPitchTransform.localPosition;
            float horizDist = Mathf.Sqrt(inYawSpace.x * inYawSpace.x + inYawSpace.z * inYawSpace.z);
            float elevationDeg = Mathf.Atan2(inYawSpace.y, Mathf.Max(0.001f, horizDist)) * Mathf.Rad2Deg;
            float minPitch = isFixedMount ? _weapon.MinPitchDeg : Mathf.Min(_weapon.MinPitchDeg, -25f);
            float clampedElev = Mathf.Clamp(elevationDeg, minPitch, _weapon.MaxPitchDeg);

            Quaternion targetPitchRot = Quaternion.Euler(-clampedElev, 0f, 0f);
            _mount.BarrelPitchTransform.localRotation = Quaternion.RotateTowards(
                _mount.BarrelPitchTransform.localRotation,
                targetPitchRot,
                trackingDegPerSec * dt
            );

            Transform muzzle = _mount.MuzzlePoint != null ? _mount.MuzzlePoint : _mount.BarrelPitchTransform;
            return Vector3.Angle(muzzle.forward, (worldTarget - muzzle.position).normalized);
        }

        private bool CheckOwnHullObstruction(Vector3 aimPoint)
        {
            Transform muzzle = _mount.MuzzlePoint != null ? _mount.MuzzlePoint : transform;
            Vector3 checkDir = (aimPoint - muzzle.position).normalized;

            RaycastHit[] hits = Physics.RaycastAll(
                muzzle.position + checkDir * 0.15f,
                checkDir,
                ownHullCheckDistance,
                ~0,
                QueryTriggerInteraction.Ignore
            );

            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider.GetComponentInParent<CombatUnit>() == _owner)
                {
                    return true;
                }
            }

            return false;
        }

        private void TryFireShot(Vector3 aimPoint)
        {
            if (ProjectilePoolManager.Instance == null) return;

            if (_weapon.PowerCostPerShot > 0f && _owner.Stats.CurrentPower < _weapon.PowerCostPerShot) return;

            if (_mount != null && _mount.RequiredAmmoKind != AmmoKind.None)
            {
                if (_mount.LinkedAmmoPool == null || !_mount.LinkedAmmoPool.HasAmmo(_weapon.AmmoCostPerShot))
                    return;
                _mount.LinkedAmmoPool.TryConsume(_weapon.AmmoCostPerShot);
                _owner.Stats.TryConsumeAmmo(_weapon.AmmoCostPerShot);
            }
            else if (_weapon.AmmoCostPerShot > 0f)
            {
                if (_owner.Stats.CurrentAmmo < _weapon.AmmoCostPerShot) return;
                _owner.Stats.TryConsumeAmmo(_weapon.AmmoCostPerShot);
            }

            _owner.Stats.TryConsumePower(_weapon.PowerCostPerShot);

            Transform muzzle = _mount.MuzzlePoint != null ? _mount.MuzzlePoint : transform;
            Vector3 muzzlePos = muzzle.position;

            // Fire cleanly along the true aim vector once the barrel is aligned within tolerance (with tiny realistic spread)
            Vector3 exactDir = (aimPoint - muzzlePos).normalized;
            Vector3 fireDir = ApplySpread(exactDir, _weapon.IsHoming ? 1.5f : fireSpreadDegrees);

            if (_weapon.IsInstantBeam)
            {
                FireInstantPointDefenseLaser(muzzlePos, fireDir);
            }
            else
            {
                ProjectilePoolManager.Instance.SpawnProjectile(
                    _weapon,
                    _owner,
                    muzzlePos,
                    fireDir,
                    _currentShipTarget
                );
            }

            // Crisp archetype-colored muzzle flash at barrel tip
            Color flashCol = _weapon.Archetype switch
            {
                WeaponArchetype.HeavyArtillery => new Color(1.0f, 0.65f, 0.16f, 1f),
                WeaponArchetype.IonEmpCannon => new Color(1.0f, 0.92f, 0.14f, 1f),
                WeaponArchetype.MissileTorpedo => new Color(1.0f, 0.55f, 0.18f, 1f),
                WeaponArchetype.LaserCannon => _owner.TeamId == 0 ? new Color(0.20f, 0.80f, 1.0f, 1f) : new Color(1.0f, 0.18f, 0.14f, 1f),
                _ => _owner.TeamId == 0 ? new Color(0.20f, 1.0f, 0.38f, 1f) : new Color(1.0f, 0.18f, 0.18f, 1f)
            };
            float flashRadius = Mathf.Clamp(_weapon.ProjectileScale.x * 2.4f, 0.55f, 2.2f);
            ProjectilePoolManager.Instance.SpawnImpactVfx(muzzlePos, flashCol, flashRadius, 0.08f);

            _currentRecoilOffset = _weapon.RecoilDistance;

            if (_burstRemaining <= 0)
                _burstRemaining = Mathf.Max(0, _weapon.BurstCount - 1);
            else
                _burstRemaining--;

            if (_burstRemaining > 0)
                _burstTimer = _weapon.BurstIntervalSeconds;
            else
                _cooldownTimer = _weapon.FireCooldownSeconds / Mathf.Max(0.25f, _owner.Stats.EmpTurretMultiplier);
        }

        private void FireInstantPointDefenseLaser(Vector3 muzzlePos, Vector3 fireDir)
        {
            if (_currentMissileTarget != null && _currentMissileTarget.IsActive)
            {
                Vector3 hitPos = _currentMissileTarget.transform.position;
                ProjectilePoolManager.Instance.SpawnBeamTracer(muzzlePos, hitPos, _weapon.ProjectileColor, 0.14f, 0.08f);
                _currentMissileTarget.ApplyInterceptDamage(_weapon.BaseDamage * 1.4f);
                return;
            }

            Vector3 endPoint = muzzlePos + fireDir * _weapon.Range;
            RaycastHit[] hits = Physics.RaycastAll(muzzlePos, fireDir, _weapon.Range, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            for (int i = 0; i < hits.Length; i++)
            {
                CombatUnit hitUnit = hits[i].collider.GetComponentInParent<CombatUnit>();
                if (hitUnit == null || !hitUnit.IsAlive || hitUnit == _owner || hitUnit.TeamId == _owner.TeamId)
                    continue;

                endPoint = hits[i].point;
                CombatDamageResolver.ResolveShipHit(
                    hitUnit,
                    _owner.TeamId,
                    _weapon,
                    hits[i].point,
                    hits[i].normal,
                    fireDir
                );
                break;
            }

            ProjectilePoolManager.Instance.SpawnBeamTracer(muzzlePos, endPoint, _weapon.ProjectileColor, 0.12f, 0.08f);
        }

        private void RecoverBarrelRecoil(float dt)
        {
            if (_mount.BarrelPitchTransform == null) return;

            if (_currentRecoilOffset > 0.0001f)
            {
                _currentRecoilOffset = Mathf.MoveTowards(_currentRecoilOffset, 0f, _weapon.RecoilRecoverySpeed * dt);
                Vector3 localBack = _mount.BarrelPitchTransform.localRotation * Vector3.back;
                _mount.BarrelPitchTransform.localPosition = _barrelRestLocalPos + localBack * _currentRecoilOffset;
            }
        }

        private Vector3 GetAimPointOnUnit(CombatUnit unit, Vector3 shooterWorldPos)
        {
            ShipVoxelDamageGrid grid = unit.Compiled != null ? unit.Compiled.VoxelDamageGrid : null;
            if (grid != null)
            {
                bool isFixedMount = _weapon != null && _weapon.IsFixedArc;
                _aimRepickTimer -= Time.deltaTime;

                bool needRepick = _lockedAimBlock == null || _lockedAimBlock.IsDestroyed || _aimRepickTimer <= 0f;
                if (!needRepick && isFixedMount)
                {
                    // If our previously locked block drifted outside our narrow ±10° firing cone, immediately pick a better block in front of us!
                    Vector3 curBlockWorld = unit.transform.TransformPoint(_lockedAimBlock.LocalCenterPos);
                    if (Vector3.Angle(transform.forward, (curBlockWorld - shooterWorldPos).normalized) > _weapon.EffectiveMaxYawDeg * 0.95f)
                    {
                        needRepick = true;
                    }
                }

                if (needRepick)
                {
                    Vector3? prefDir = isFixedMount ? transform.forward : (Vector3?)null;
                    _lockedAimBlock = grid.PickIntactAimBlock(shooterWorldPos, _aimSeed, prefDir);
                    _aimRepickTimer = isFixedMount ? 0.5f : Random.Range(2.5f, 4.5f);
                }

                if (_lockedAimBlock != null && !_lockedAimBlock.IsDestroyed)
                {
                    return unit.transform.TransformPoint(_lockedAimBlock.LocalCenterPos);
                }

                return grid.GetLivingAimCenterWorld();
            }

            if (unit.Compiled != null && unit.Compiled.HullCollider != null)
            {
                return unit.Compiled.HullCollider.bounds.center;
            }
            return unit.transform.position;
        }

        /// <summary>
        /// Exact quadratic intercept calculation for moving targets.
        /// </summary>
        private static Vector3 PredictInterceptExact(Vector3 shooterPos, Vector3 targetPos, Vector3 targetVel, float projectileSpeed)
        {
            if (projectileSpeed <= 0.01f || targetVel.sqrMagnitude < 0.01f)
                return targetPos;

            Vector3 toTarget = targetPos - shooterPos;
            float a = Vector3.Dot(targetVel, targetVel) - projectileSpeed * projectileSpeed;
            float b = 2f * Vector3.Dot(toTarget, targetVel);
            float c = Vector3.Dot(toTarget, toTarget);

            float t;
            if (Mathf.Abs(a) < 0.0001f)
            {
                t = b < -0.0001f ? -c / b : 0f;
            }
            else
            {
                float disc = b * b - 4f * a * c;
                if (disc < 0f) return targetPos;

                float sqrtDisc = Mathf.Sqrt(disc);
                float t1 = (-b - sqrtDisc) / (2f * a);
                float t2 = (-b + sqrtDisc) / (2f * a);
                t = (t1 > 0f && t2 > 0f) ? Mathf.Min(t1, t2) : Mathf.Max(t1, t2);
            }

            if (t <= 0f || t > 6f) return targetPos;
            return targetPos + targetVel * t;
        }

        private static Vector3 ApplySpread(Vector3 dir, float maxAngleDeg)
        {
            if (maxAngleDeg <= 0.001f) return dir;
            Quaternion spread = Quaternion.Euler(
                Random.Range(-maxAngleDeg, maxAngleDeg),
                Random.Range(-maxAngleDeg, maxAngleDeg),
                0f
            );
            return (spread * dir).normalized;
        }

        private static WeaponArchetype InferArchetype(BlockDefinitionSO def)
        {
            if (def == null || string.IsNullOrEmpty(def.BlockId))
                return WeaponArchetype.HeavyArtillery;

            string id = def.BlockId.ToLowerInvariant();
            if (id.Contains("ion") || id.Contains("emp")) return WeaponArchetype.IonEmpCannon;
            if (id.Contains("flak") || id.Contains("pd") || id.Contains("laser")) return WeaponArchetype.FlakPointDefense;
            if (id.Contains("missile") || id.Contains("torpedo")) return WeaponArchetype.MissileTorpedo;
            return WeaponArchetype.HeavyArtillery;
        }
    }
}