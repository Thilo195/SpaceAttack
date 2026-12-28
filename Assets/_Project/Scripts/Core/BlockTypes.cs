using System;
using Newtonsoft.Json;
using UnityEngine;

namespace VoxelStarship.Core
{
    public enum BlockCategory
    {
        Hull,
        Slope,
        Engine,
        Reactor,
        Weapon,
        Shield,
        AmmoDepot,
        Cockpit,
        Utility,
        PowerConduit
    }

    /// <summary>
    /// Internal energy cable tier that can be routed through structural blocks (e.g. Hull/Armor/Slopes).
    /// </summary>
    public enum CableTier
    {
        None = 0,
        Tier1_Copper = 1,
        Tier2_Superconductor = 2,
        Tier3_PlasmaConduit = 3
    }

    /// <summary>
    /// Physical munition type required by ballistic or rocket weapons and supplied by matching depots/conveyors.
    /// </summary>
    public enum AmmoKind
    {
        None = 0,
        Shells = 1,
        Rockets = 2,
        Fuel = 3,
        Cargo = 4
    }

    /// <summary>
    /// Forward-compatible hook for future multistructure upgrade modules attached to main systems.
    /// </summary>
    public enum BlockUpgradeTarget
    {
        None = 0,
        Shield = 1,
        Weapon = 2,
        Engine = 3,
        Reactor = 4
    }

    public enum WeaponUpgradeStat
    {
        None = 0,
        Range = 1,
        FireRate = 2,
        Damage = 3,
        ArmorPenetration = 4
    }

    public enum ShieldUpgradeStat
    {
        None = 0,
        Capacity = 1,
        RechargeRate = 2,
        DamageResistance = 3,
        FastReboot = 4
    }

    public enum ThrusterUpgradeStat
    {
        None = 0,
        ThrustBoost = 1,
        RampUpSpeed = 2,
        Efficiency = 3,
        VectorTorque = 4
    }

    public enum ReactorUpgradeStat
    {
        None = 0,
        PowerOutput = 1,
        HeatCooling = 2,
        Containment = 3
    }

    /// <summary>
    /// Procedural slope geometry profile for BlockCategory.Slope blocks.
    /// </summary>
    public enum SlopeShape
    {
        Wedge = 0,
        ArrowheadTriangle = 1,
        CornerPyramid = 2,
        InvertedCornerPyramid = 3
    }

    /// <summary>
    /// Custom non-box 3D voxel footprint shape for multi-cell blocks (missing corners, stars, crosses, manifolds).
    /// </summary>
    public enum BlockFootprintShape
    {
        Box = 0,
        Star3D = 1,            // 3x3x3 with all 8 outer corners removed (19 voxels)
        PlusCross3D = 2,       // 3x3x3 6-arm 3D cross/jack (7 voxels)
        TShape = 3,            // 3D T-manifold (top bar + center stem)
        HFrame = 4,            // 3D H-frame (two side columns + center bridge)
        RoundedOctagon = 5,    // Round/octagonal XZ footprint with missing corners (e.g. 9x9x9 / 11x11x11 reactors)
        RoundedCylinderZ = 6   // Round/octagonal XY cross-section along Z (e.g. 9x9 / 11x11 mega thrusters)
    }

    public static class CableTierInfo
    {
        public static float GetCapacityMW(CableTier tier) => tier switch
        {
            CableTier.Tier1_Copper => 30f,
            CableTier.Tier2_Superconductor => 90f,
            CableTier.Tier3_PlasmaConduit => 220f,
            _ => 0f
        };

        public static string GetDisplayName(CableTier tier) => tier switch
        {
            CableTier.Tier1_Copper => "T1 Copper (30 MW)",
            CableTier.Tier2_Superconductor => "T2 Supercond (90 MW)",
            CableTier.Tier3_PlasmaConduit => "T3 Plasma (220 MW)",
            _ => "None"
        };

        public static string GetShortName(CableTier tier) => tier switch
        {
            CableTier.Tier1_Copper => "T1 30MW",
            CableTier.Tier2_Superconductor => "T2 90MW",
            CableTier.Tier3_PlasmaConduit => "T3 220MW",
            _ => "Erase"
        };

        public static Color GetColor(CableTier tier) => tier switch
        {
            CableTier.Tier1_Copper => new Color(0.98f, 0.65f, 0.15f, 1f),
            CableTier.Tier2_Superconductor => new Color(0.16f, 0.88f, 1.0f, 1f),
            CableTier.Tier3_PlasmaConduit => new Color(0.78f, 0.42f, 1.0f, 1f),
            _ => Color.gray
        };

        public static ResourceCost GetCostPerCell(CableTier tier) => tier switch
        {
            CableTier.Tier1_Copper => new ResourceCost { Copper = 2 },
            CableTier.Tier2_Superconductor => new ResourceCost { Copper = 4, Titanium = 2 },
            CableTier.Tier3_PlasmaConduit => new ResourceCost { Copper = 6, Titanium = 4, Uranium = 1 },
            _ => default
        };
    }

    [Serializable]
    public struct ResourceCost
    {
        public int Steel;
        public int Copper;
        public int Titanium;
        public int Uranium;

        public static ResourceCost operator +(ResourceCost a, ResourceCost b) => new ResourceCost
        {
            Steel = a.Steel + b.Steel,
            Copper = a.Copper + b.Copper,
            Titanium = a.Titanium + b.Titanium,
            Uranium = a.Uranium + b.Uranium
        };

        public static ResourceCost operator -(ResourceCost a, ResourceCost b) => new ResourceCost
        {
            Steel = Mathf.Max(0, a.Steel - b.Steel),
            Copper = Mathf.Max(0, a.Copper - b.Copper),
            Titanium = Mathf.Max(0, a.Titanium - b.Titanium),
            Uranium = Mathf.Max(0, a.Uranium - b.Uranium)
        };

        public override string ToString() =>
            $"Steel: {Steel}, Copper: {Copper}, Titanium: {Titanium}, Uranium: {Uranium}";
    }

    /// <summary>
    /// Compact integer 3D vector for clean JSON serialization ({ "x": 0, "y": 0, "z": 0 }).
    /// Implicitly converts to and from UnityEngine.Vector3Int.
    /// </summary>
    [Serializable]
    public struct Int3 : IEquatable<Int3>
    {
        [JsonProperty("x")] public int X;
        [JsonProperty("y")] public int Y;
        [JsonProperty("z")] public int Z;

        public Int3(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly Int3 Zero = new Int3(0, 0, 0);

        public static implicit operator Vector3Int(Int3 v) => new Vector3Int(v.X, v.Y, v.Z);
        public static implicit operator Int3(Vector3Int v) => new Int3(v.x, v.y, v.z);

        public Quaternion ToQuaternion() => Quaternion.Euler(X, Y, Z);

        /// <summary>
        /// Normalizes Euler rotation angles into clean 90-degree increments [0, 90, 180, 270].
        /// </summary>
        public Int3 NormalizedRotation90() => new Int3(
            SnapAngle90(X),
            SnapAngle90(Y),
            SnapAngle90(Z)
        );

        private static int SnapAngle90(int angle)
        {
            int snapped = Mathf.RoundToInt(angle / 90f) * 90;
            snapped %= 360;
            return snapped < 0 ? snapped + 360 : snapped;
        }

        public bool Equals(Int3 other) => X == other.X && Y == other.Y && Z == other.Z;
        public override bool Equals(object obj) => obj is Int3 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        public static bool operator ==(Int3 a, Int3 b) => a.Equals(b);
        public static bool operator !=(Int3 a, Int3 b) => !a.Equals(b);
        public override string ToString() => $"({X}, {Y}, {Z})";
    }
}