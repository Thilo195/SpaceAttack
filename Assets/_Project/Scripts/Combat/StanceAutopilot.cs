using UnityEngine;

namespace VoxelStarship.Combat
{
    [RequireComponent(typeof(CombatUnit))]
    public class StanceAutopilot : MonoBehaviour
    {
        [SerializeField] private float tickInterval = 0.5f;

        private CombatUnit _unit;
        private float _timer;
        private float _orbitSign;
        private float _manualOverrideUntil;
        private bool _rangeInitialized;

        private void Awake()
        {
            _unit = GetComponent<CombatUnit>();
            _orbitSign = Random.value > 0.5f ? 1f : -1f;
        }

        public void NotifyManualMoveOrder(float graceSeconds = 4.0f)
        {
            _manualOverrideUntil = Time.time + graceSeconds;
        }

        private void InitPreferredRangeFromWeapons()
        {
            if (_unit.TurretControllers.Count == 0) return;

            float maxRange = 0f;
            for (int i = 0; i < _unit.TurretControllers.Count; i++)
            {
                var t = _unit.TurretControllers[i];
                if (t != null && t.Weapon != null && t.Weapon.Range > maxRange)
                    maxRange = t.Weapon.Range;
            }

            if (maxRange > 0f)
                _unit.PreferredCombatRange = maxRange * 0.78f;

            _rangeInitialized = true;
        }

        private void Update()
        {
            if (_unit == null || !_unit.IsAlive || !_unit.IsPlayerUnit || _unit.Motor == null)
                return;

            if (!_rangeInitialized)
                InitPreferredRangeFromWeapons();

            if (_unit.Stance == CombatStance.HoldPosition) return;
            if (_unit.HasActiveAttackOrder) return;
            if (Time.time < _manualOverrideUntil) return;

            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            _timer = tickInterval;

            // Yield while actively traveling to a manual waypoint unless focusing an enemy target
            if (_unit.Motor.HasMoveOrder && _unit.AssignedTarget == null)
                return;

            CombatUnit target = ResolveTarget();
            if (target == null) return;

            Vector3 toTarget = target.transform.position - transform.position;
            float dist = toTarget.magnitude;
            if (dist < 0.01f) return;
            Vector3 dir = toTarget / dist;

            float optRange = Mathf.Max(25f, _unit.PreferredCombatRange);

            if (_unit.Stance == CombatStance.EngagePursue)
            {
                if (dist > optRange * 0.85f)
                {
                    Vector3 dest = target.transform.position - dir * (optRange * 0.7f);
                    _unit.Motor.SetMoveDestination(dest, dir);
                }
            }
            else if (_unit.Stance == CombatStance.MaintainOptimalRange)
            {
                Vector3 lateral = Vector3.Cross(Vector3.up, dir).normalized * _orbitSign;
                float minRange = optRange * 0.8f;
                float maxRange = optRange * 1.1f;

                if (dist < minRange)
                {
                    Vector3 kiteDest = target.transform.position - dir * optRange + lateral * 10f;
                    _unit.Motor.SetMoveDestination(kiteDest, dir);
                }
                else if (dist > maxRange)
                {
                    Vector3 approachDest = target.transform.position - dir * (optRange * 0.95f);
                    _unit.Motor.SetMoveDestination(approachDest, dir);
                }
                else
                {
                    Vector3 orbitDest = target.transform.position - dir * optRange + lateral * 18f;
                    _unit.Motor.SetMoveDestination(orbitDest, dir);
                }
            }
        }

        private CombatUnit ResolveTarget()
        {
            if (_unit.AssignedTarget != null &&
                _unit.AssignedTarget.IsAlive &&
                SensorNetwork.IsDetectedByTeam(_unit.TeamId, _unit.AssignedTarget.transform.position))
            {
                return _unit.AssignedTarget;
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
    }
}