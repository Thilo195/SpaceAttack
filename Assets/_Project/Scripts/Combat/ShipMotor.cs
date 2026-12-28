using UnityEngine;
using VoxelStarship.Compiler;

namespace VoxelStarship.Combat
{
    [RequireComponent(typeof(CombatUnit))]
    public class ShipMotor : MonoBehaviour
    {
        [Header("Steering & Arrival")]
        [SerializeField] private float arrivalTolerance = 1.6f;
        [SerializeField] private float maxPitchAngle = 55f;
        [SerializeField] private float linearDrag = 0.65f;

        [Header("Banking Feel")]
        [SerializeField] private float maxFighterBankDeg = 42f;
        [SerializeField] private float bankResponsiveness = 4.5f;

        [Header("Boids Separation")]
        [SerializeField] private float separationPadding = 3.5f;
        [SerializeField] private float separationStrength = 1.6f;

        private CombatUnit _unit;
        private ShipStats _stats;
        private CompiledShip _compiled;

        private Vector3 _velocity;
        private Quaternion _headingRotation;
        private float _currentBankAngle;
        private float _engineSpool;

        public bool HasMoveOrder { get; private set; }
        public bool IsTacticalTracking { get; private set; }
        public Vector3 MoveDestination { get; private set; }
        public bool HasFormationHeading { get; private set; }
        public Vector3 FormationHeading { get; private set; } = Vector3.forward;

        public Quaternion HeadingRotation => _headingRotation;
        public Vector3 CurrentVelocity => _velocity;
        public float CurrentSpeed => _velocity.magnitude;
        public float EngineSpool => _engineSpool;

        private void Awake()
        {
            _unit = GetComponent<CombatUnit>();
            _stats = GetComponent<ShipStats>();
            _compiled = GetComponent<CompiledShip>();
            _headingRotation = transform.rotation;
        }

        private void Start()
        {
            _headingRotation = transform.rotation;
        }

        public void SetMoveDestination(Vector3 destination, Vector3? formationForward = null)
        {
            MoveDestination = destination;
            HasMoveOrder = true;
            IsTacticalTracking = false;

            if (formationForward.HasValue && formationForward.Value.sqrMagnitude > 0.001f)
            {
                Vector3 flat = Vector3.ProjectOnPlane(formationForward.Value, Vector3.up);
                FormationHeading = flat.sqrMagnitude > 0.001f ? flat.normalized : Vector3.forward;
                HasFormationHeading = true;
            }
            else
            {
                HasFormationHeading = false;
            }
        }

        /// <summary>
        /// Continuously tracks a moving tactical standoff slot around an enemy target while orienting
        /// the ship's nose to the player's chosen 360-degree firing/broadside angle once near the slot.
        /// </summary>
        public void SetTacticalTrackingDestination(Vector3 destination, Vector3 desiredFacing)
        {
            MoveDestination = destination;
            HasMoveOrder = true;
            IsTacticalTracking = true;

            if (desiredFacing.sqrMagnitude > 0.001f)
            {
                Vector3 flat = Vector3.ProjectOnPlane(desiredFacing, Vector3.up);
                FormationHeading = flat.sqrMagnitude > 0.001f ? flat.normalized : Vector3.forward;
                HasFormationHeading = true;
            }
        }

        /// <summary>
        /// Brakes to a halt at the current position while smoothly rotating the ship's nose/guns toward worldFacing
        /// (used for Cosmoteer-style Simple Attack when already in weapon range).
        /// </summary>
        public void SetStationaryFacing(Vector3 worldFacing)
        {
            HasMoveOrder = false;
            IsTacticalTracking = false;

            if (worldFacing.sqrMagnitude > 0.001f)
            {
                FormationHeading = worldFacing.normalized;
                HasFormationHeading = true;
            }
        }

        public void ClearMoveOrder()
        {
            HasMoveOrder = false;
            IsTacticalTracking = false;
        }

        private void Update()
        {
            if (_stats == null || _stats.IsDestroyed)
            {
                _velocity = Vector3.Lerp(_velocity, Vector3.zero, Time.deltaTime * 1.5f);
                transform.position += _velocity * Time.deltaTime;
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // Ships with zero effective thrust CANNOT translate, though powered Gyroscopes still allow pivoting in place!
            if (!_stats.CanMove)
            {
                _velocity = Vector3.MoveTowards(_velocity, Vector3.zero, 0.35f * dt);
                transform.position += _velocity * dt;
                if (_compiled != null) _compiled.SetAllEngineThrottle(0f);

                if (_stats.CanTurn && HasFormationHeading && FormationHeading.sqrMagnitude > 0.001f)
                {
                    float gyroTurn = _stats.TurnRateDegPerSec * _stats.EmpMovementMultiplier;
                    Vector3 clampedDir = ClampPitchDirection(FormationHeading, maxPitchAngle);
                    Quaternion targetHeading = Quaternion.LookRotation(clampedDir, Vector3.up);
                    _headingRotation = Quaternion.RotateTowards(_headingRotation, targetHeading, gyroTurn * dt);
                    transform.rotation = _headingRotation;
                }
                return;
            }

            float empMult = _stats.EmpMovementMultiplier;
            float maxSpeed = _stats.MaxSpeed * empMult;
            float forwardAccel = _stats.ForwardAccel * empMult;
            float reverseAccel = _stats.ReverseAccel * empMult;
            float rightAccel = _stats.RightAccel * empMult;
            float leftAccel = _stats.LeftAccel * empMult;
            float upAccel = _stats.UpAccel * empMult;
            float downAccel = _stats.DownAccel * empMult;
            float brakingDecel = Mathf.Max(0.5f, _stats.BrakingDecel * empMult);
            float turnRate = _stats.TurnRateDegPerSec * empMult;

            // Dominant linear acceleration for braking distance estimation
            float navAccel = Mathf.Max(0.5f, Mathf.Max(forwardAccel, brakingDecel * 0.75f));

            Vector3 desiredVelocity = Vector3.zero;
            Vector3 desiredFacing = _headingRotation * Vector3.forward;
            bool hasDesiredFacing = false;

            // 1. Seek & Arrive toward active Move Order
            if (HasMoveOrder)
            {
                Vector3 toTarget = MoveDestination - transform.position;
                float dist = toTarget.magnitude;

                if (dist <= arrivalTolerance)
                {
                    if (!IsTacticalTracking)
                    {
                        HasMoveOrder = false;
                    }
                    else if (HasFormationHeading)
                    {
                        desiredFacing = FormationHeading;
                        hasDesiredFacing = true;
                    }
                }
                else
                {
                    Vector3 dir = toTarget / dist;

                    // When close to a tactical attack slot, hold the player's chosen broadside/firing angle;
                    // while approaching from afar, point nose along travel vector for full forward thrust.
                    if (IsTacticalTracking && HasFormationHeading && dist <= 32f)
                    {
                        desiredFacing = FormationHeading;
                    }
                    else
                    {
                        desiredFacing = dir;
                    }
                    hasDesiredFacing = true;

                    float brakingDist = (maxSpeed * maxSpeed) / Mathf.Max(0.5f, 1.85f * brakingDecel);
                    float speedFactor = dist < brakingDist ? Mathf.Clamp01(dist / Mathf.Max(1f, brakingDist)) : 1f;
                    float targetSpeed = maxSpeed * Mathf.Max(0.12f, speedFactor);

                    // Ships with main forward thrusters throttle up as their nose aligns;
                    // ships with dedicated lateral thrusters or close tactical positioning can maneuver smoothly.
                    float alignment = Vector3.Dot(_headingRotation * Vector3.forward, dir);
                    float lateralRatio = Mathf.Clamp01(Mathf.Max(leftAccel, rightAccel) / Mathf.Max(0.5f, navAccel));
                    float minAlignThrottle = IsTacticalTracking && dist <= 32f
                        ? Mathf.Max(0.45f, Mathf.Lerp(0.08f, 0.75f, lateralRatio))
                        : Mathf.Lerp(0.08f, 0.65f, lateralRatio);
                    float alignmentThrottle = forwardAccel > 0.05f
                        ? Mathf.Clamp(alignment, minAlignThrottle, 1f)
                        : 1f;

                    desiredVelocity = dir * (targetSpeed * alignmentThrottle);
                }
            }

            // 2. When arrived, cleanly align nose to the shared Formation Heading
            if (!HasMoveOrder && HasFormationHeading)
            {
                desiredFacing = FormationHeading;
                hasDesiredFacing = true;
            }

            // 3. Boids Separation (lateral push only — never spins ship nose when parked)
            Vector3 separation = ComputeSeparationImpulse(maxSpeed);
            if (separation.sqrMagnitude > 0.01f)
            {
                desiredVelocity += separation;
            }

            if (desiredVelocity.magnitude > maxSpeed)
            {
                desiredVelocity = desiredVelocity.normalized * maxSpeed;
            }

            // 4. Direction-Dependent Acceleration + Thruster Spool Ramp-Up + Automatic Inertial Dampeners
            float rampUpTime = Mathf.Max(0.15f, _stats.ThrusterRampUpSeconds > 0.01f ? _stats.ThrusterRampUpSeconds : 0.65f);
            bool demandingLinearThrust = HasMoveOrder && desiredVelocity.sqrMagnitude > 0.04f;
            if (demandingLinearThrust)
            {
                _engineSpool = Mathf.MoveTowards(_engineSpool, 1f, dt / rampUpTime);
            }
            else
            {
                _engineSpool = Mathf.MoveTowards(_engineSpool, 0f, dt / Mathf.Max(0.45f, rampUpTime * 1.35f));
            }
            // Start with 18% ignition thrust so ships begin responding immediately and surge to 100% as engines spool up
            float spoolThrustFactor = Mathf.Lerp(0.18f, 1f, _engineSpool);

            Vector3 prevVelocity = _velocity;
            Quaternion invHeading = Quaternion.Inverse(_headingRotation);
            Vector3 localVel = invHeading * _velocity;
            Vector3 localDesired = invHeading * desiredVelocity;
            Vector3 localDelta = localDesired - localVel;

            // Per-axis directional thrust limits (braking opposing velocity uses inertial dampeners)
            float maxStepZ = ComputeAxisStepLimit(
                localDelta.z,
                localVel.z,
                positiveAccel: forwardAccel * spoolThrustFactor,
                negativeAccel: Mathf.Max(reverseAccel, forwardAccel * 0.14f) * spoolThrustFactor,
                brakingAccel: brakingDecel,
                dt: dt
            );

            float maxStepX = ComputeAxisStepLimit(
                localDelta.x,
                localVel.x,
                positiveAccel: Mathf.Max(rightAccel, forwardAccel * 0.10f) * spoolThrustFactor,
                negativeAccel: Mathf.Max(leftAccel, forwardAccel * 0.10f) * spoolThrustFactor,
                brakingAccel: Mathf.Max(Mathf.Max(leftAccel, rightAccel), brakingDecel * 0.55f),
                dt: dt
            );

            float maxStepY = ComputeAxisStepLimit(
                localDelta.y,
                localVel.y,
                positiveAccel: Mathf.Max(upAccel, forwardAccel * 0.22f) * spoolThrustFactor,
                negativeAccel: Mathf.Max(downAccel, forwardAccel * 0.22f) * spoolThrustFactor,
                brakingAccel: Mathf.Max(Mathf.Max(upAccel, downAccel), brakingDecel * 0.55f),
                dt: dt
            );

            Vector3 localStep = new Vector3(
                Mathf.Clamp(localDelta.x, -maxStepX, maxStepX),
                Mathf.Clamp(localDelta.y, -maxStepY, maxStepY),
                Mathf.Clamp(localDelta.z, -maxStepZ, maxStepZ)
            );

            _velocity += _headingRotation * localStep;

            // Gentle inertial dampener cleanup when coming to a full stop
            if (desiredVelocity.sqrMagnitude < 0.01f && _velocity.sqrMagnitude > 0f)
            {
                _velocity = Vector3.MoveTowards(_velocity, Vector3.zero, (_velocity.magnitude * linearDrag) * dt);
            }

            // 5. Turn Heading
            float yawDelta = 0f;
            if (turnRate > 0.01f)
            {
                if (hasDesiredFacing && desiredFacing.sqrMagnitude > 0.001f)
                {
                    Vector3 clampedDir = ClampPitchDirection(desiredFacing, maxPitchAngle);
                    Quaternion targetHeading = Quaternion.LookRotation(clampedDir, Vector3.up);

                    Vector3 prevForward = _headingRotation * Vector3.forward;
                    _headingRotation = Quaternion.RotateTowards(_headingRotation, targetHeading, turnRate * dt);
                    Vector3 newForward = _headingRotation * Vector3.forward;

                    yawDelta = Vector3.SignedAngle(
                        Vector3.ProjectOnPlane(prevForward, Vector3.up),
                        Vector3.ProjectOnPlane(newForward, Vector3.up),
                        Vector3.up
                    );
                }
                else
                {
                    Vector3 flatFwd = Vector3.ProjectOnPlane(_headingRotation * Vector3.forward, Vector3.up);
                    if (flatFwd.sqrMagnitude > 0.001f)
                    {
                        Quaternion levelRot = Quaternion.LookRotation(flatFwd.normalized, Vector3.up);
                        _headingRotation = Quaternion.RotateTowards(_headingRotation, levelRot, turnRate * 0.5f * dt);
                    }
                }
            }

            // 6. Visual Roll Banking
            float agilityFactor = Mathf.InverseLerp(18f, 95f, turnRate);
            float maxBank = maxFighterBankDeg * agilityFactor;
            float speedRatio = maxSpeed > 0.01f ? Mathf.Clamp01(_velocity.magnitude / maxSpeed) : 0f;
            float turnRateNorm = turnRate > 0.01f ? Mathf.Clamp(yawDelta / Mathf.Max(0.01f, turnRate * dt), -1f, 1f) : 0f;
            float targetBank = -turnRateNorm * maxBank * speedRatio;

            _currentBankAngle = Mathf.Lerp(_currentBankAngle, targetBank, 1f - Mathf.Exp(-bankResponsiveness * dt));

            transform.position += _velocity * dt;
            transform.rotation = _headingRotation * Quaternion.Euler(0f, 0f, _currentBankAngle);

            if (_compiled != null)
            {
                Vector3 localAccelVec = invHeading * ((_velocity - prevVelocity) / dt);
                Vector3 localAccelNorm = localAccelVec / Mathf.Max(0.5f, navAccel);
                // Add slight cruise glow along forward direction when moving at speed, scaled by engine spool-up
                if (localVel.z > 0.5f)
                {
                    localAccelNorm.z = Mathf.Max(localAccelNorm.z, (localVel.z / maxSpeed) * 0.65f * Mathf.Max(0.25f, _engineSpool));
                }
                else if (demandingLinearThrust)
                {
                    localAccelNorm.z = Mathf.Max(localAccelNorm.z, _engineSpool * 0.85f);
                }
                _compiled.SetDirectionalEngineThrottle(localAccelNorm, turnRateNorm);
            }
        }

        private static float ComputeAxisStepLimit(
            float delta,
            float currentLocalVel,
            float positiveAccel,
            float negativeAccel,
            float brakingAccel,
            float dt)
        {
            // If delta opposes current velocity, ship is braking on this axis -> use inertial dampener brakingAccel
            bool isBraking = (delta * currentLocalVel) < -0.01f;
            float directional = delta >= 0f ? positiveAccel : negativeAccel;
            float effectiveAccel = isBraking ? Mathf.Max(directional, brakingAccel) : directional;
            return Mathf.Max(0f, effectiveAccel) * dt;
        }

        private Vector3 ComputeSeparationImpulse(float maxSpeed)
        {
            Vector3 push = Vector3.zero;
            float myRadius = _stats.BoundingRadius;

            for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
            {
                CombatUnit other = CombatUnit.AllUnits[i];
                if (other == null || other == _unit || !other.IsAlive) continue;

                Vector3 diff = transform.position - other.transform.position;
                float dist = diff.magnitude;
                float minDist = myRadius + other.Stats.BoundingRadius + separationPadding;

                if (dist < minDist)
                {
                    Vector3 away = dist > 0.01f ? (diff / dist) : Random.onUnitSphere;
                    float weight = Mathf.Clamp01((minDist - dist) / minDist);
                    push += away * (weight * maxSpeed * separationStrength);
                }
            }

            return push;
        }

        private static Vector3 ClampPitchDirection(Vector3 dir, float maxPitchDeg)
        {
            dir.Normalize();
            float horiz = Mathf.Sqrt(dir.x * dir.x + dir.z * dir.z);
            float maxY = Mathf.Tan(maxPitchDeg * Mathf.Deg2Rad) * Mathf.Max(0.001f, horiz);
            if (Mathf.Abs(dir.y) > maxY)
            {
                dir.y = Mathf.Sign(dir.y) * maxY;
                dir.Normalize();
            }
            return dir;
        }
    }
}