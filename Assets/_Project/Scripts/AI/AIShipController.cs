using UnityEngine;
using VoxelStarship.Combat;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.AI
{
    public enum AIState
    {
        Idle,
        Approach,
        Engage,
        EvadeRetreat
    }

    public enum AIRole
    {
        SwarmFighter,
        IonFrigate,
        MissileSupport,
        ArtilleryCruiser
    }

    [RequireComponent(typeof(CombatUnit))]
    public class AIShipController : MonoBehaviour
    {
        [Header("AI Tuning")]
        [SerializeField] private float decisionInterval = 0.45f;
        [SerializeField] private float retreatShieldThreshold = 0.20f;
        [SerializeField] private float recoverShieldThreshold = 0.48f;
        [SerializeField] private float retreatDistance = 120f;

        public AIState CurrentState { get; private set; } = AIState.Idle;
        public AIRole Role { get; private set; } = AIRole.IonFrigate;

        private CombatUnit _unit;
        private ShipStats _stats;
        private WeaponDefinitionSO _primaryWeapon;
        private bool _hasEnergyWeapons;
        private bool _hasAmmoWeapons;
        private bool _loadoutAnalyzed;
        private float _decisionTimer;
        private float _orbitDirection = 1f;
        private float _verticalPhase;

        private void Awake()
        {
            _unit = GetComponent<CombatUnit>();
            _orbitDirection = Random.value > 0.5f ? 1f : -1f;
            _verticalPhase = Random.Range(0f, Mathf.PI * 2f);
            _decisionTimer = Random.Range(0.1f, decisionInterval);
        }

        private void Start()
        {
            InitializeFromCompiledShip();
        }

        public void InitializeFromCompiledShip()
        {
            if (_unit == null) _unit = GetComponent<CombatUnit>();
            if (_unit == null) return;

            _stats = _unit.Stats != null ? _unit.Stats : GetComponent<ShipStats>();

            // Ensure TurretControllers exist even if called before CombatUnit.Start()
            if (_unit.TurretControllers.Count == 0)
                _unit.InitializeTurrets();

            AnalyzeLoadout();
        }

        private void AnalyzeLoadout()
        {
            int artillery = 0, ion = 0, missile = 0;
            float longestRange = 45f;
            _hasEnergyWeapons = false;
            _hasAmmoWeapons = false;
            _primaryWeapon = null;

            for (int i = 0; i < _unit.TurretControllers.Count; i++)
            {
                var turret = _unit.TurretControllers[i];
                if (turret == null || turret.Weapon == null) continue;

                WeaponDefinitionSO w = turret.Weapon;
                if (w.PowerCostPerShot > 0f) _hasEnergyWeapons = true;
                if (w.AmmoCostPerShot > 0f) _hasAmmoWeapons = true;

                if (w.Range > longestRange)
                {
                    longestRange = w.Range;
                    _primaryWeapon = w;
                }

                switch (w.Archetype)
                {
                    case WeaponArchetype.HeavyArtillery: artillery++; break;
                    case WeaponArchetype.IonEmpCannon: ion++; break;
                    case WeaponArchetype.MissileTorpedo: missile++; break;
                }
            }

            if (artillery > 0)
            {
                Role = AIRole.ArtilleryCruiser;
                _unit.PreferredCombatRange = longestRange * 0.85f;
            }
            else if (missile > 0 && missile >= ion)
            {
                Role = AIRole.MissileSupport;
                _unit.PreferredCombatRange = longestRange * 0.80f;
            }
            else if (ion > 0 && (_stats == null || _stats.MaxHull > 350f))
            {
                Role = AIRole.IonFrigate;
                _unit.PreferredCombatRange = longestRange * 0.65f;
            }
            else
            {
                Role = AIRole.SwarmFighter;
                _unit.PreferredCombatRange = Mathf.Clamp(longestRange * 0.55f, 22f, 55f);
            }

            _loadoutAnalyzed = _unit.TurretControllers.Count > 0;
        }

        private void Update()
        {
            if (_unit == null || !_unit.IsAlive || _unit.Motor == null)
                return;

            if (!_loadoutAnalyzed)
                InitializeFromCompiledShip();

            _decisionTimer -= Time.deltaTime;
            if (_decisionTimer > 0f) return;
            _decisionTimer = decisionInterval;

            EvaluateStateMachine();
        }

        private void EvaluateStateMachine()
        {
            CombatUnit target = AcquirePriorityTarget();

            if (ShouldRetreat())
            {
                CurrentState = AIState.EvadeRetreat;
                ExecuteEvadeRetreat(target);
                return;
            }

            if (target == null)
            {
                CurrentState = AIState.Approach;
                AdvanceTowardEnemyArea();
                return;
            }

            _unit.AssignedTarget = target;
            float dist = Vector3.Distance(transform.position, target.transform.position);
            float engageThreshold = _unit.PreferredCombatRange * 1.25f;

            if (dist > engageThreshold)
            {
                CurrentState = AIState.Approach;
                ExecuteApproach(target);
            }
            else
            {
                CurrentState = AIState.Engage;
                ExecuteEngage(target, dist);
            }
        }

        private bool ShouldRetreat()
        {
            if (_stats == null) return false;

            bool ammoDepleted = _hasAmmoWeapons && !_hasEnergyWeapons && _stats.MaxAmmo > 0f && _stats.CurrentAmmo <= 0.01f;
            if (ammoDepleted) return true;

            if (_stats.MaxShield > 0f)
            {
                float shieldRatio = _stats.CurrentShield / _stats.MaxShield;
                if (CurrentState == AIState.EvadeRetreat)
                {
                    if (!_stats.HasActiveShield || shieldRatio < recoverShieldThreshold)
                        return true;
                }
                else if (_stats.IsShieldBroken || shieldRatio < retreatShieldThreshold)
                {
                    return true;
                }
            }

            return false;
        }

        private CombatUnit AcquirePriorityTarget()
        {
            if (_unit.AssignedTarget != null &&
                _unit.AssignedTarget.IsAlive &&
                SensorNetwork.IsDetectedByTeam(_unit.TeamId, _unit.AssignedTarget.transform.position))
            {
                return _unit.AssignedTarget;
            }

            if (_primaryWeapon != null)
            {
                var best = SensorNetwork.FindBestEnemyTarget(_unit, _primaryWeapon);
                if (best != null && best.IsAlive) return best;
            }

            CombatUnit nearest = null;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
            {
                CombatUnit other = CombatUnit.AllUnits[i];
                if (other == null || !other.IsAlive || other.TeamId == _unit.TeamId) continue;
                if (!SensorNetwork.IsDetectedByTeam(_unit.TeamId, other.transform.position)) continue;

                float dSq = (other.transform.position - transform.position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearest = other;
                }
            }
            return nearest;
        }

        private void AdvanceTowardEnemyArea()
        {
            Vector3 searchTarget = Vector3.zero;
            int count = 0;
            for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
            {
                CombatUnit other = CombatUnit.AllUnits[i];
                if (other == null || !other.IsAlive || other.TeamId == _unit.TeamId) continue;
                searchTarget += other.transform.position;
                count++;
            }

            if (count > 0) searchTarget /= count;
            Vector3 dir = searchTarget - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 400f) return;

            _unit.Motor.SetMoveDestination(searchTarget, dir.normalized);
        }

        private void ExecuteApproach(CombatUnit target)
        {
            Vector3 toTarget = target.transform.position - transform.position;
            Vector3 dir = toTarget.sqrMagnitude > 0.01f ? toTarget.normalized : transform.forward;
            Vector3 stopPos = target.transform.position - dir * (_unit.PreferredCombatRange * 0.9f);
            _unit.Motor.SetMoveDestination(stopPos, dir);
        }

        private void ExecuteEngage(CombatUnit target, float currentDist)
        {
            Vector3 toTarget = target.transform.position - transform.position;
            Vector3 dirToTarget = toTarget.sqrMagnitude > 0.01f ? toTarget.normalized : transform.forward;
            Vector3 lateral = Vector3.Cross(Vector3.up, dirToTarget).normalized * _orbitDirection;

            switch (Role)
            {
                case AIRole.SwarmFighter:
                {
                    float verticalOffset = Mathf.Sin(Time.time * 0.9f + _verticalPhase) * 14f;
                    Vector3 orbitPoint = target.transform.position
                        - dirToTarget * _unit.PreferredCombatRange
                        + lateral * 28f
                        + Vector3.up * verticalOffset;

                    Vector3 moveHeading = (orbitPoint - transform.position).normalized;
                    _unit.Motor.SetMoveDestination(orbitPoint, moveHeading);
                    break;
                }

                case AIRole.ArtilleryCruiser:
                {
                    float minComfortable = _unit.PreferredCombatRange * 0.78f;
                    if (currentDist < minComfortable)
                    {
                        Vector3 kitePos = target.transform.position - dirToTarget * _unit.PreferredCombatRange;
                        _unit.Motor.SetMoveDestination(kitePos, dirToTarget);
                    }
                    else
                    {
                        // Hold max standoff while keeping front sloped armor pointed at target
                        Vector3 slightHoldPos = transform.position + lateral * 2f;
                        _unit.Motor.SetMoveDestination(slightHoldPos, dirToTarget);
                    }
                    break;
                }

                case AIRole.MissileSupport:
                {
                    Vector3 standoffPos = target.transform.position
                        - dirToTarget * _unit.PreferredCombatRange
                        + lateral * 18f;
                    _unit.Motor.SetMoveDestination(standoffPos, dirToTarget);
                    break;
                }

                case AIRole.IonFrigate:
                default:
                {
                    Vector3 strafePos = target.transform.position
                        - dirToTarget * _unit.PreferredCombatRange
                        + lateral * 20f;
                    _unit.Motor.SetMoveDestination(strafePos, dirToTarget);
                    break;
                }
            }
        }

        private void ExecuteEvadeRetreat(CombatUnit threat)
        {
            Vector3 awayDir;
            if (threat != null && threat.IsAlive)
            {
                awayDir = transform.position - threat.transform.position;
                awayDir.y *= 0.25f;
                awayDir = awayDir.sqrMagnitude > 0.01f ? awayDir.normalized : -transform.forward;
            }
            else
            {
                awayDir = Vector3.forward;
            }

            Vector3 lateral = Vector3.Cross(Vector3.up, awayDir).normalized * _orbitDirection * 0.3f;
            Vector3 evadeDir = (awayDir + lateral).normalized;
            Vector3 retreatAnchor = transform.position + evadeDir * retreatDistance;

            _unit.Motor.SetMoveDestination(retreatAnchor, evadeDir);
        }
    }
}