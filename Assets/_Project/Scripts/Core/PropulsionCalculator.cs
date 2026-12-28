using System.Collections.Generic;
using UnityEngine;

namespace VoxelStarship.Core
{
    public struct ThrusterSample
    {
        public Vector3 LocalPosRelativeToCom;
        public Vector3 LocalThrustDir;
        public float EffectiveThrustKN;
        public float RampUpSeconds;
    }

    public struct PropulsionProfile
    {
        public float TotalEffectiveThrust;
        public float ForwardThrust;   // +Z
        public float ReverseThrust;   // -Z
        public float RightThrust;     // +X
        public float LeftThrust;      // -X
        public float UpThrust;        // +Y
        public float DownThrust;      // -Y

        public float ForwardAccel;
        public float ReverseAccel;
        public float RightAccel;
        public float LeftAccel;
        public float UpAccel;
        public float DownAccel;
        public float BrakingDecel;

        public float MaxSpeed;
        public float TurnRateDegPerSec;
        public float TotalGyroTorque;
        public float MomentOfInertia;
        public float ThrustToWeight;
        public float EffectiveRampUpSeconds;

        public bool CanMove => TotalEffectiveThrust > 0.01f && MaxSpeed > 0.01f;
        public bool CanTurn => TurnRateDegPerSec > 0.01f && (TotalEffectiveThrust > 0.01f || TotalGyroTorque > 0.01f);
    }

    /// <summary>
    /// Shared mass-, direction-, and torque-based propulsion calculator used by both
    /// ShipValidator (Editor) and ShipCompiler (Combat).
    /// Ships with zero effective thrust produce 0 speed, 0 accel, and 0 turn rate.
    /// Ships with active thrusters receive automatic inertial dampening (braking) so
    /// dedicated reverse-facing thrusters are NOT required to come to a stop.
    /// </summary>
    public static class PropulsionCalculator
    {
        public static PropulsionProfile Calculate(
            float totalMass,
            float momentOfInertia,
            IReadOnlyList<ThrusterSample> thrusters,
            float commandEfficiency = 1f,
            float totalGyroTorque = 0f)
        {
            var p = new PropulsionProfile
            {
                MomentOfInertia = Mathf.Max(1f, momentOfInertia),
                TotalGyroTorque = Mathf.Max(0f, totalGyroTorque)
            };

            float safeMass = Mathf.Max(1f, totalMass);
            float cmdMult = Mathf.Clamp(commandEfficiency, 0.2f, 1f);

            float totalTorque = p.TotalGyroTorque;
            float weightedRampUpSum = 0f;

            if (thrusters != null)
            {
                for (int i = 0; i < thrusters.Count; i++)
                {
                    ThrusterSample t = thrusters[i];
                    if (t.EffectiveThrustKN <= 0.001f) continue;

                    Vector3 dir = t.LocalThrustDir.sqrMagnitude > 0.001f
                        ? t.LocalThrustDir.normalized
                        : Vector3.forward;

                    float f = t.EffectiveThrustKN;
                    p.TotalEffectiveThrust += f;
                    weightedRampUpSum += f * Mathf.Max(0.15f, t.RampUpSeconds > 0.01f ? t.RampUpSeconds : 0.65f);

                    // Directional projections along local ship axes
                    if (dir.z > 0.01f) p.ForwardThrust += f * dir.z;
                    else if (dir.z < -0.01f) p.ReverseThrust += f * (-dir.z);

                    if (dir.x > 0.01f) p.RightThrust += f * dir.x;
                    else if (dir.x < -0.01f) p.LeftThrust += f * (-dir.x);

                    if (dir.y > 0.01f) p.UpThrust += f * dir.y;
                    else if (dir.y < -0.01f) p.DownThrust += f * (-dir.y);

                    // Rotational torque from lever arm relative to Center of Mass (r x F) + clean main-engine vectoring gimbal
                    Vector3 forceVec = dir * f;
                    float leverTorque = Vector3.Cross(t.LocalPosRelativeToCom, forceVec).magnitude;
                    float gimbalTorque = f * 0.70f;
                    totalTorque += leverTorque + gimbalTorque;
                }
            }

            // Turn rate derived from (Thruster Vectoring + Internal Gyroscope Reaction Wheels) / Moment of Inertia
            if (totalTorque > 0.01f)
            {
                float effectiveInertia = Mathf.Max(15f, Mathf.Pow(p.MomentOfInertia, 0.88f));
                float angularAccel = totalTorque / effectiveInertia;
                p.TurnRateDegPerSec = Mathf.Clamp(angularAccel * 85f * cmdMult, 6f, 175f);
            }

            if (p.TotalEffectiveThrust <= 0.01f)
            {
                // Strictly immobile (0 speed/accel) when no effective thrust exists,
                // though powered Gyroscopes still allow pivoting in place!
                return p;
            }

            p.ThrustToWeight = p.TotalEffectiveThrust / safeMass;
            p.EffectiveRampUpSeconds = Mathf.Clamp(weightedRampUpSum / Mathf.Max(0.01f, p.TotalEffectiveThrust), 0.15f, 12f);

            // Linear accelerations (F / m scaled to Unity world units/s^2)
            const float accelScale = 10f;
            p.ForwardAccel = (p.ForwardThrust / safeMass) * accelScale * cmdMult;
            p.ReverseAccel = (p.ReverseThrust / safeMass) * accelScale * cmdMult;
            p.RightAccel   = (p.RightThrust   / safeMass) * accelScale * cmdMult;
            p.LeftAccel    = (p.LeftThrust    / safeMass) * accelScale * cmdMult;
            p.UpAccel      = (p.UpThrust      / safeMass) * accelScale * cmdMult;
            p.DownAccel    = (p.DownThrust    / safeMass) * accelScale * cmdMult;

            // Automatic inertial dampeners: ships can always brake cleanly without needing forward retro-thrusters,
            // while dedicated reverse thrusters still grant extra-snappy braking & reverse flight.
            float totalLinearAccel = (p.TotalEffectiveThrust / safeMass) * accelScale * cmdMult;
            p.BrakingDecel = Mathf.Max(p.ForwardAccel * 0.9f, p.ReverseAccel, totalLinearAccel * 0.55f);

            // Top speed scales realistically with forward TWR (with reduced cap if ship only has lateral/vertical engines)
            float dominantThrust = Mathf.Max(p.ForwardThrust, p.TotalEffectiveThrust * 0.45f);
            float dominantTwr = dominantThrust / safeMass;
            p.MaxSpeed = Mathf.Clamp((3.5f + Mathf.Pow(dominantTwr, 0.72f) * 18f) * cmdMult, 1.5f, 65f);

            return p;
        }
    }
}
