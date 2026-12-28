using UnityEngine;

namespace VoxelStarship.Core
{
    [CreateAssetMenu(fileName = "NewBlockDefinition", menuName = "Voxel Starship/Block Definition")]
    public class BlockDefinitionSO : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Unique ID used in blueprint JSON (e.g. hull_cube_1x1x1, slope_2x5x1).")]
        public string BlockId;
        public string DisplayName;
        public BlockCategory Category = BlockCategory.Hull;
        public Sprite Icon;

        [Header("Grid Footprint")]
        [Tooltip("Grid size in cells (X=Width, Y=Height, Z=Length).")]
        public Vector3Int Dimensions = Vector3Int.one;
        [Tooltip("Geometry profile when Category == Slope (Wedge, Star Destroyer ArrowheadTriangle, or 3D CornerPyramid).")]
        public SlopeShape SlopeShape = SlopeShape.Wedge;
        [Tooltip("Custom non-box voxel occupancy shape (Box, Star3D, PlusCross3D, TShape, HFrame, RoundedOctagon, RoundedCylinderZ).")]
        public BlockFootprintShape FootprintShape = BlockFootprintShape.Box;

        [Header("Visuals & Baking")]
        [Tooltip("Prefab instantiated inside ShipEditorScene (must have Collider for raycasting).")]
        public GameObject EditorPrefab;

        [Tooltip("Static mesh merged by ShipCompiler during mesh baking (Hull/Slope/Armor).")]
        public Mesh StaticMesh;

        [Tooltip("Material used for both editor display and runtime mesh baking.")]
        public Material Material;

        [Tooltip("Optional dynamic prefab spawned at runtime for Turrets, Engines, or Shield Emitters.")]
        public GameObject RuntimePrefab;

        [Tooltip("If true, ShipCompiler bakes StaticMesh into the unified hull mesh instead of spawning RuntimePrefab.")]
        public bool BakeIntoStaticHull = true;

        [Header("Symmetry (Optional)")]
        [Tooltip("Optional mirrored counterpart for chiral/asymmetric slope blocks when X-mirroring.")]
        public BlockDefinitionSO MirroredVariant;

        [Header("Structural & Defense Stats")]
        public float Mass = 10f;
        public float MaxHealth = 100f;
        public float ArmorValue = 10f;
        [Range(0f, 45f)]
        [Tooltip("Extra effective grazing angle bonus in degrees (higher for sloped armor).")]
        public float RicochetAngleBonus = 0f;
        public float ShieldCapacity = 0f;

        [Header("Power, Heat & Propulsion")]
        public float PowerGeneration = 0f;
        public float PowerConsumption = 0f;
        [Tooltip("Built-in power transfer capacity (MW) for dedicated conduit blocks (e.g. 600 MW for 1x1x1 Heavy Power Bus).")]
        public float BuiltInPowerTransferCapacity = 0f;
        [Tooltip("Whether embedded internal cables (T1-T3) can be routed through this block's cells.")]
        public bool SupportsEmbeddedCable = true;
        public float HeatGeneration = 0f;
        public float HeatDissipation = 0f;
        public float ThrustForce = 0f;
        [Tooltip("Seconds required for this thruster to spool from idle to full output (larger drives ramp up slower).")]
        public float ThrusterRampUpSeconds = 0.65f;
        [Tooltip("Internal reaction-wheel rotational torque (kN·m) provided by Gyroscope Stabilizer blocks for faster turning without exterior side thrusters.")]
        public float GyroTorque = 0f;
        public float AmmoCapacity = 0f;

        [Header("Ammunition Logistics (Shells vs Rockets)")]
        [Tooltip("Munition type stored by this depot, carried by this conveyor, or consumed by this weapon.")]
        public AmmoKind AmmoType = AmmoKind.None;
        [Tooltip("If true, this fragile non-volatile block links matching Ammo/Fuel/Cargo Depots to consumers.")]
        public bool IsAmmoConveyor = false;
        [Tooltip("If true, this exterior hangar/construction bay provides exterior space access for linked Cargo Holds.")]
        public bool IsCargoBay = false;

        [Header("Command & Control")]
        [Tooltip("Command Points provided by Cockpits and Command Bridges.")]
        public int CommandPointGeneration = 0;
        [Tooltip("Command Points required to operate active systems (Weapons, Engines, Shields).")]
        public int CommandPointCost = 0;

        [Header("Multistructure Hub & Upgrade Modules")]
        [Tooltip("If true, this base hub connects an Energy Weapon to adjacent Upgrade Modules.")]
        public bool IsMultistructureHub = false;
        [Tooltip("Target system type if this block acts as a hub or multistructure upgrade module.")]
        public BlockUpgradeTarget UpgradeTarget = BlockUpgradeTarget.None;
        [Tooltip("Specific weapon stat enhanced by this energy upgrade module.")]
        public WeaponUpgradeStat UpgradeStat = WeaponUpgradeStat.None;
        [Tooltip("Specific shield stat enhanced by this shield upgrade module.")]
        public ShieldUpgradeStat ShieldUpgradeStat = ShieldUpgradeStat.None;
        [Tooltip("Specific thruster stat enhanced by this thruster upgrade module.")]
        public ThrusterUpgradeStat ThrusterUpgradeStat = ThrusterUpgradeStat.None;
        [Tooltip("Specific reactor stat enhanced by this reactor upgrade module.")]
        public ReactorUpgradeStat ReactorUpgradeStat = ReactorUpgradeStat.None;
        [Tooltip("Additive bonus value (e.g. 0.25 for +25% Range/FireRate/Damage, or 18 for +18 Armor Pen).")]
        public float UpgradeBonusValue = 0f;
        [Tooltip("Optional upper bound on flat stat gain per upgrade module (0 = uncapped). Prevents a 1x1x1 module from giving an overpowered % boost to massive capital systems.")]
        public float UpgradeMaxFlatGain = 0f;
        [Tooltip("Additional per-shot power cost multiplier added to connected energy weapons (e.g. 0.20 = +20% shot power).")]
        public float UpgradeShotPowerMultiplier = 0f;

        [Header("Weapon Configuration (Category == Weapon)")]
        [Tooltip("Assign a WeaponDefinitionSO for Weapon blocks.")]
        public WeaponDefinitionSO WeaponDefinition;
        [Tooltip("If true, the lower Y=0 layer is baked as a solid square Gun Base (for hull attachment & ammo/power feed) with the rotating Barbette + Turret mounted on top.")]
        public bool HasGunBase = false;

        [Header("Resource Cost & Construction")]
        public ResourceCost Cost;
        public float BuildTimeSeconds = 1f;

        [Header("Placement & Validation Rules")]
        [Tooltip("Engines require unobstructed cells directly behind them (-Z local).")]
        public bool RequiresClearBack = false;

        [Tooltip("Turrets require clearance above (+Y local) for unobstructed firing arcs.")]
        public bool RequiresClearTop = false;

        [Tooltip("Exterior Cargo / Construction Bays require unobstructed space directly in front (+Z local) for drone/cargo launch.")]
        public bool RequiresClearFront = false;

        [Tooltip("Reactors and Ammo Depots generate internal critical hitboxes that can chain-detonate.")]
        public bool IsVolatile = false;

        private void OnValidate()
        {
            if (string.IsNullOrWhiteSpace(BlockId))
            {
                BlockId = name.ToLowerInvariant().Replace(" ", "_");
            }

            if (string.IsNullOrWhiteSpace(DisplayName))
            {
                DisplayName = name;
            }

            Dimensions = new Vector3Int(
                Mathf.Max(1, Dimensions.x),
                Mathf.Max(1, Dimensions.y),
                Mathf.Max(1, Dimensions.z)
            );

            Mass = Mathf.Max(0.01f, Mass);
            MaxHealth = Mathf.Max(1f, MaxHealth);
            BuildTimeSeconds = Mathf.Max(0f, BuildTimeSeconds);
        }
    }
}