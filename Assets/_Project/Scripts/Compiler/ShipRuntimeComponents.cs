using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;

namespace VoxelStarship.Compiler
{
    /// <summary>
    /// Live runtime ammunition pool shared by all weapons connected to a specific Depot+Conveyor cluster.
    /// </summary>
    public class RuntimeAmmoPool
    {
        public int ClusterId;
        public AmmoKind Kind;
        public float MaxAmmo;
        public float CurrentAmmo;

        public bool HasAmmo(float needed) => CurrentAmmo >= needed;

        public bool TryConsume(float amount)
        {
            if (amount <= 0f) return true;
            if (CurrentAmmo < amount) return false;
            CurrentAmmo -= amount;
            return true;
        }

        public void OnDepotDestroyed(float depotCapacity)
        {
            if (depotCapacity <= 0f) return;
            MaxAmmo = Mathf.Max(0f, MaxAmmo - depotCapacity);
            CurrentAmmo = Mathf.Min(CurrentAmmo, MaxAmmo);
        }
    }

    /// <summary>
    /// Runtime turret hierarchy with separate Yaw base and Pitch barrel for tracking.
    /// </summary>
    public class TurretMount : MonoBehaviour
    {
        public BlockDefinitionSO SourceDefinition;
        public Transform BaseYawTransform;
        public Transform BarrelPitchTransform;
        public Transform MuzzlePoint;
        public Color PaintedColor = Color.gray;
        public float PowerEfficiency = 1f;
        public AmmoKind RequiredAmmoKind = AmmoKind.None;
        [System.NonSerialized] public RuntimeAmmoPool LinkedAmmoPool;
        [System.NonSerialized] public WeaponUpgradeModifiers UpgradeModifiers = WeaponUpgradeModifiers.Identity;

        private static readonly Dictionary<PrimitiveType, Mesh> ColoredPrimitiveCache = new();

        public void InitializePlaceholder(BlockDefinitionSO def, Color color, Material mat)
        {
            SourceDefinition = def;
            PaintedColor = color;
            BuildWeaponVisual(transform, def, color, mat, out BaseYawTransform, out BarrelPitchTransform, out MuzzlePoint, applyPropertyBlocks: true);
        }

        /// <summary>
        /// Builds the exact 3D weapon silhouette (barbette + turret + barrels, or X-Wing fixed laser barrel)
        /// under parent. Shared by Combat runtime, 3D Ship Editor, Ghost Preview, Hull Scanner, and Ship Autopsy!
        /// </summary>
        public static void BuildWeaponVisual(
            Transform parent,
            BlockDefinitionSO def,
            Color color,
            Material mat,
            out Transform yawOut,
            out Transform pitchOut,
            out Transform muzzleOut,
            bool applyPropertyBlocks = true)
        {
            WeaponArchetype archetype = ResolveArchetype(def);
            bool isFixedCasemate = def != null && !def.HasGunBase && def.WeaponDefinition != null && def.WeaponDefinition.IsFixedArc;

            if (isFixedCasemate)
            {
                BuildFixedLaserArrayVisual(parent, def, color, mat, out yawOut, out pitchOut, out muzzleOut, applyPropertyBlocks);
                return;
            }

            var yawPivot = new GameObject("TurretBase_Yaw");
            yawPivot.transform.SetParent(parent, false);
            yawPivot.transform.localPosition = new Vector3(0f, -0.26f, 0f);
            yawOut = yawPivot.transform;

            CreatePart(
                "BasePedestalMesh",
                PrimitiveType.Cylinder,
                yawOut,
                Vector3.zero,
                new Vector3(0.84f, 0.28f, 0.84f),
                mat,
                color * 0.95f,
                null,
                applyPropertyBlocks
            );

            var pitchPivot = new GameObject("BarrelPivot_Pitch");
            pitchPivot.transform.SetParent(yawOut, false);
            pitchPivot.transform.localPosition = new Vector3(0f, 0.34f, 0f);
            pitchOut = pitchPivot.transform;

            Color accentColor = color * 0.82f;
            float muzzleZ = 1.2f;

            switch (archetype)
            {
                case WeaponArchetype.LaserCannon:
                    CreatePart("LaserTurretHousing", PrimitiveType.Cube, pitchOut,
                        new Vector3(0f, 0.04f, -0.04f), new Vector3(0.54f, 0.32f, 0.62f), mat, color, null, applyPropertyBlocks);
                    CreatePart("LeftLaserBarrel", PrimitiveType.Cube, pitchOut,
                        new Vector3(-0.14f, 0.04f, 0.68f), new Vector3(0.12f, 0.14f, 1.22f), mat, accentColor, null, applyPropertyBlocks);
                    CreatePart("RightLaserBarrel", PrimitiveType.Cube, pitchOut,
                        new Vector3(0.14f, 0.04f, 0.68f), new Vector3(0.12f, 0.14f, 1.22f), mat, accentColor, null, applyPropertyBlocks);
                    CreatePart("LaserLensGlow", PrimitiveType.Cube, pitchOut,
                        new Vector3(0f, 0.04f, 0.34f), new Vector3(0.24f, 0.12f, 0.20f), mat, new Color(0.25f, 0.85f, 1f), null, applyPropertyBlocks);
                    muzzleZ = 1.38f;
                    break;

                case WeaponArchetype.HeavyArtillery:
                    bool isCapital = def != null && (def.Dimensions.x >= 3 || def.Dimensions.z >= 3);
                    if (isCapital)
                    {
                        CreatePart("ArmoredTurretHouse", PrimitiveType.Cube, pitchOut,
                            new Vector3(0f, 0.06f, -0.06f), new Vector3(0.76f, 0.42f, 0.84f), mat, color, null, applyPropertyBlocks);
                        CreatePart("RearBustle", PrimitiveType.Cube, pitchOut,
                            new Vector3(0f, 0.08f, -0.52f), new Vector3(0.58f, 0.30f, 0.24f), mat, accentColor, null, applyPropertyBlocks);
                        CreatePart("LeftMainBarrel", PrimitiveType.Cube, pitchOut,
                            new Vector3(-0.17f, 0.06f, 0.82f), new Vector3(0.18f, 0.18f, 1.65f), mat, accentColor, null, applyPropertyBlocks);
                        CreatePart("RightMainBarrel", PrimitiveType.Cube, pitchOut,
                            new Vector3(0.17f, 0.06f, 0.82f), new Vector3(0.18f, 0.18f, 1.65f), mat, accentColor, null, applyPropertyBlocks);
                        CreatePart("LeftMuzzleBrake", PrimitiveType.Cube, pitchOut,
                            new Vector3(-0.17f, 0.06f, 1.60f), new Vector3(0.24f, 0.24f, 0.22f), mat, accentColor * 0.8f, null, applyPropertyBlocks);
                        CreatePart("RightMuzzleBrake", PrimitiveType.Cube, pitchOut,
                            new Vector3(0.17f, 0.06f, 1.60f), new Vector3(0.24f, 0.24f, 0.22f), mat, accentColor * 0.8f, null, applyPropertyBlocks);
                        muzzleZ = 1.78f;
                    }
                    else
                    {
                        CreatePart("Breech", PrimitiveType.Cube, pitchOut,
                            new Vector3(0f, 0.04f, -0.05f), new Vector3(0.56f, 0.36f, 0.68f), mat, color, null, applyPropertyBlocks);
                        CreatePart("MainBarrel", PrimitiveType.Cube, pitchOut,
                            new Vector3(0f, 0.04f, 0.78f), new Vector3(0.22f, 0.22f, 1.45f), mat, accentColor, null, applyPropertyBlocks);
                        CreatePart("MuzzleBrake", PrimitiveType.Cube, pitchOut,
                            new Vector3(0f, 0.04f, 1.45f), new Vector3(0.30f, 0.28f, 0.20f), mat, accentColor * 0.85f, null, applyPropertyBlocks);
                        muzzleZ = 1.62f;
                    }
                    break;

                case WeaponArchetype.IonEmpCannon:
                    CreatePart("EmitterBody", PrimitiveType.Cube, pitchOut,
                        new Vector3(0f, 0.02f, 0.0f), new Vector3(0.52f, 0.30f, 0.56f), mat, color, null, applyPropertyBlocks);
                    CreatePart("LeftRail", PrimitiveType.Cube, pitchOut,
                        new Vector3(-0.16f, 0.02f, 0.62f), new Vector3(0.11f, 0.16f, 1.08f), mat, accentColor, null, applyPropertyBlocks);
                    CreatePart("RightRail", PrimitiveType.Cube, pitchOut,
                        new Vector3(0.16f, 0.02f, 0.62f), new Vector3(0.11f, 0.16f, 1.08f), mat, accentColor, null, applyPropertyBlocks);
                    CreatePart("IonCore", PrimitiveType.Cylinder, pitchOut,
                        new Vector3(0f, 0.02f, 0.45f), new Vector3(0.14f, 0.32f, 0.14f), mat, new Color(0.35f, 0.9f, 1f),
                        Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                    muzzleZ = 1.24f;
                    break;

                case WeaponArchetype.FlakPointDefense:
                    CreatePart("PdHousing", PrimitiveType.Cube, pitchOut,
                        new Vector3(0f, 0.02f, -0.02f), new Vector3(0.46f, 0.28f, 0.44f), mat, color, null, applyPropertyBlocks);
                    CreatePart("BarrelTL", PrimitiveType.Cube, pitchOut,
                        new Vector3(-0.11f, 0.08f, 0.48f), new Vector3(0.08f, 0.08f, 0.82f), mat, accentColor, null, applyPropertyBlocks);
                    CreatePart("BarrelTR", PrimitiveType.Cube, pitchOut,
                        new Vector3(0.11f, 0.08f, 0.48f), new Vector3(0.08f, 0.08f, 0.82f), mat, accentColor, null, applyPropertyBlocks);
                    CreatePart("BarrelBL", PrimitiveType.Cube, pitchOut,
                        new Vector3(-0.11f, -0.04f, 0.48f), new Vector3(0.08f, 0.08f, 0.82f), mat, accentColor, null, applyPropertyBlocks);
                    CreatePart("BarrelBR", PrimitiveType.Cube, pitchOut,
                        new Vector3(0.11f, -0.04f, 0.48f), new Vector3(0.08f, 0.08f, 0.82f), mat, accentColor, null, applyPropertyBlocks);
                    muzzleZ = 0.96f;
                    break;

                case WeaponArchetype.MissileTorpedo:
                    CreatePart("LauncherPod", PrimitiveType.Cube, pitchOut,
                        new Vector3(0f, 0.08f, 0.12f), new Vector3(0.68f, 0.46f, 0.82f), mat, color, null, applyPropertyBlocks);
                    CreatePart("PodCap", PrimitiveType.Cube, pitchOut,
                        new Vector3(0f, 0.08f, 0.55f), new Vector3(0.58f, 0.36f, 0.08f), mat, accentColor * 0.7f, null, applyPropertyBlocks);
                    muzzleZ = 0.68f;
                    break;

                default:
                    CreatePart("BarrelMesh", PrimitiveType.Cube, pitchOut,
                        new Vector3(0f, 0f, 0.55f), new Vector3(0.24f, 0.24f, 1.15f), mat, accentColor, null, applyPropertyBlocks);
                    muzzleZ = 1.22f;
                    break;
            }

            var muzzleGo = new GameObject("MuzzlePoint");
            muzzleGo.transform.SetParent(pitchOut, false);
            muzzleGo.transform.localPosition = new Vector3(0f, 0.04f, muzzleZ);
            muzzleOut = muzzleGo.transform;
        }

        private static void BuildFixedLaserArrayVisual(
            Transform parent,
            BlockDefinitionSO def,
            Color color,
            Material mat,
            out Transform yawOut,
            out Transform pitchOut,
            out Transform muzzleOut,
            bool applyPropertyBlocks)
        {
            Vector3Int dim = def != null ? def.Dimensions : new Vector3Int(1, 1, 2);
            bool isLarge = dim.x >= 2 || dim.y >= 2 || dim.z >= 3;
            Color darkMetal = color * 0.62f;
            Color accent = color * 0.82f;
            Color coreGlow = new Color(0.24f, 0.88f, 1.0f, 1f);

            var yawPivot = new GameObject("FixedLaserGimbal_Yaw");
            yawPivot.transform.SetParent(parent, false);
            yawPivot.transform.localPosition = Vector3.zero;
            yawOut = yawPivot.transform;

            var pitchPivot = new GameObject("FixedLaserGimbal_Pitch");
            pitchPivot.transform.SetParent(yawOut, false);
            pitchPivot.transform.localPosition = Vector3.zero;
            pitchOut = pitchPivot.transform;

            if (isLarge)
            {
                CreatePart("GimbalCollar", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, 0f, 0.18f), new Vector3(1.52f, 1.42f, 0.42f), mat, darkMetal, null, applyPropertyBlocks);
                CreatePart("MainBarrelTube", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 1.18f), new Vector3(0.56f, 0.96f, 0.56f), mat, accent, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("PlasmaCoreTube", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 1.45f), new Vector3(0.28f, 0.92f, 0.28f), mat, coreGlow, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("TopRail", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, 0.44f, 1.28f), new Vector3(0.42f, 0.22f, 2.08f), mat, darkMetal, null, applyPropertyBlocks);
                CreatePart("BottomRail", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, -0.44f, 1.28f), new Vector3(0.42f, 0.22f, 2.08f), mat, darkMetal, null, applyPropertyBlocks);
                CreatePart("LeftSideFin", PrimitiveType.Cube, pitchOut,
                    new Vector3(-0.46f, 0f, 0.92f), new Vector3(0.22f, 0.44f, 1.25f), mat, color, null, applyPropertyBlocks);
                CreatePart("RightSideFin", PrimitiveType.Cube, pitchOut,
                    new Vector3(0.46f, 0f, 0.92f), new Vector3(0.22f, 0.44f, 1.25f), mat, color, null, applyPropertyBlocks);
                CreatePart("CoolRingA", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 0.72f), new Vector3(0.76f, 0.08f, 0.76f), mat, darkMetal, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("CoolRingB", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 1.32f), new Vector3(0.70f, 0.08f, 0.70f), mat, darkMetal, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("GlowCoil", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 1.92f), new Vector3(0.62f, 0.09f, 0.62f), mat, coreGlow, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("ProngTop", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, 0.26f, 2.38f), new Vector3(0.18f, 0.14f, 0.48f), mat, darkMetal, null, applyPropertyBlocks);
                CreatePart("ProngBottom", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, -0.26f, 2.38f), new Vector3(0.18f, 0.14f, 0.48f), mat, darkMetal, null, applyPropertyBlocks);
            }
            else
            {
                CreatePart("GimbalCollar", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, 0f, 0.08f), new Vector3(0.66f, 0.62f, 0.22f), mat, darkMetal, null, applyPropertyBlocks);
                CreatePart("MainBarrel", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 0.62f), new Vector3(0.26f, 0.56f, 0.26f), mat, accent, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("BarrelJacket", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, 0f, 0.40f), new Vector3(0.38f, 0.24f, 0.56f), mat, color, null, applyPropertyBlocks);
                CreatePart("CoolRing", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 0.72f), new Vector3(0.34f, 0.05f, 0.34f), mat, darkMetal, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("GlowCoil", PrimitiveType.Cylinder, pitchOut,
                    new Vector3(0f, 0f, 0.98f), new Vector3(0.30f, 0.06f, 0.30f), mat, coreGlow, Quaternion.Euler(90f, 0f, 0f), applyPropertyBlocks);
                CreatePart("ProngTop", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, 0.11f, 1.18f), new Vector3(0.08f, 0.06f, 0.26f), mat, darkMetal, null, applyPropertyBlocks);
                CreatePart("ProngBottom", PrimitiveType.Cube, pitchOut,
                    new Vector3(0f, -0.11f, 1.18f), new Vector3(0.08f, 0.06f, 0.26f), mat, darkMetal, null, applyPropertyBlocks);
            }

            var muzzleGo = new GameObject("MuzzlePoint");
            muzzleGo.transform.SetParent(pitchOut, false);
            muzzleGo.transform.localPosition = new Vector3(0f, 0f, isLarge ? 2.70f : 1.38f);
            muzzleOut = muzzleGo.transform;
        }

        private static WeaponArchetype ResolveArchetype(BlockDefinitionSO def)
        {
            if (def != null && def.WeaponDefinition != null)
                return def.WeaponDefinition.Archetype;

            string id = (def != null && def.BlockId != null) ? def.BlockId.ToLowerInvariant() : string.Empty;
            if (id.Contains("laser")) return WeaponArchetype.LaserCannon;
            if (id.Contains("ion") || id.Contains("emp")) return WeaponArchetype.IonEmpCannon;
            if (id.Contains("flak") || id.Contains("pd")) return WeaponArchetype.FlakPointDefense;
            if (id.Contains("missile") || id.Contains("torpedo") || id.Contains("launcher")) return WeaponArchetype.MissileTorpedo;
            return WeaponArchetype.HeavyArtillery;
        }

        private static void CreatePart(
            string partName,
            PrimitiveType primitive,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            Color color,
            Quaternion? localRot = null,
            bool applyPropertyBlock = true)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot ?? Quaternion.identity;
            go.transform.localScale = localScale;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetWhiteColoredPrimitiveMesh(primitive);

            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;

            if (applyPropertyBlock)
            {
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor("_BaseColor", color);
                mpb.SetColor("_Color", color);
                mr.SetPropertyBlock(mpb);
            }
        }

        private static Mesh GetWhiteColoredPrimitiveMesh(PrimitiveType primitive)
        {
            if (ColoredPrimitiveCache.TryGetValue(primitive, out Mesh cached) && cached != null)
                return cached;

            var temp = GameObject.CreatePrimitive(primitive);
            Mesh src = temp.GetComponent<MeshFilter>().sharedMesh;
            var copy = Instantiate(src);
            copy.name = $"TurretPrim_{primitive}";

            var white = new Color32(255, 255, 255, 255);
            var colors = new Color32[copy.vertexCount];
            for (int i = 0; i < colors.Length; i++) colors[i] = white;
            copy.colors32 = colors;
            if (copy.tangents == null || copy.tangents.Length != copy.vertexCount)
                copy.RecalculateTangents();

            if (Application.isPlaying) Destroy(temp);
            else DestroyImmediate(temp);
            ColoredPrimitiveCache[primitive] = copy;
            return copy;
        }
    }

    /// <summary>
    /// Runtime engine mount with throttle-reactive thruster exhaust particles.
    /// </summary>
    public class EngineThruster : MonoBehaviour
    {
        public BlockDefinitionSO SourceDefinition;
        public float EffectiveOutputMultiplier = 1f;
        public Vector3 LocalThrustDir = Vector3.forward;
        public Vector3 LocalPosRelativeToCom = Vector3.zero;
        public ParticleSystem ExhaustParticles;

        private float _baseStartSpeed = 5.5f;
        private float _baseStartSize = 0.45f;
        private float _baseRateOverTime = 28f;
        private float _currentThrottle;
        private Renderer _nozzleLinerRenderer;
        private Renderer _nozzleCoreRenderer;
        private MaterialPropertyBlock _glowMpb;
        private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");

        public void InitializeProceduralExhaust(BlockDefinitionSO def, float outputMultiplier, Material particleMat)
        {
            SourceDefinition = def;
            EffectiveOutputMultiplier = Mathf.Clamp01(outputMultiplier);

            // Attach the glowing Star Destroyer ion bell interior liner + central core dome
            VoxelStarship.EditorMode.ProceduralBlockMesh.BuildThrusterGlowVisual(
                transform,
                def.Dimensions,
                out _nozzleLinerRenderer,
                out _nozzleCoreRenderer
            );
            _glowMpb = new MaterialPropertyBlock();

            var psGo = new GameObject("ThrusterPlume");
            psGo.transform.SetParent(transform, false);
            // Exhaust points backward (-Z local)
            psGo.transform.localPosition = new Vector3(
                (def.Dimensions.x - 1) * 0.5f,
                (def.Dimensions.y - 1) * 0.5f,
                -0.55f
            );
            psGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

            float nozzleCross = Mathf.Max(1f, (def.Dimensions.x + def.Dimensions.y) * 0.5f);
            float lengthScale = Mathf.Clamp(def.Dimensions.z * 0.45f, 0.8f, 3.2f);
            _baseStartSpeed = 5.5f * Mathf.Sqrt(lengthScale);
            _baseStartSize = 0.45f * nozzleCross;
            _baseRateOverTime = 28f * Mathf.Clamp(nozzleCross, 1f, 3f);

            var ps = psGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startLifetime = Mathf.Lerp(0.35f, 0.65f, (nozzleCross - 1f) * 0.5f);
            main.startSpeed = _baseStartSpeed;
            main.startSize = _baseStartSize;
            main.startColor = nozzleCross >= 2.5f
                ? new Color(0.42f, 0.86f, 1f, 0.95f)
                : new Color(0.25f, 0.75f, 1f, 0.9f);
            main.maxParticles = Mathf.RoundToInt(64 * nozzleCross);

            var emission = ps.emission;
            emission.rateOverTime = _baseRateOverTime;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 8f;
            shape.radius = 0.22f * nozzleCross;

            var sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            AnimationCurve curve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, curve);

            var psRenderer = psGo.GetComponent<ParticleSystemRenderer>();
            if (particleMat != null) psRenderer.sharedMaterial = particleMat;
            psRenderer.shadowCastingMode = ShadowCastingMode.Off;
            psRenderer.receiveShadows = false;

            ExhaustParticles = ps;
            SetThrottle(0.2f);
        }

        public void SetThrottle(float normalizedThrottle)
        {
            _currentThrottle = Mathf.Clamp01(normalizedThrottle);
            if (ExhaustParticles == null) return;

            float scaled = _currentThrottle * EffectiveOutputMultiplier;
            var main = ExhaustParticles.main;
            var emission = ExhaustParticles.emission;

            if (EffectiveOutputMultiplier <= 0.01f)
            {
                emission.rateOverTime = 0f;
                UpdateNozzleGlow(0f);
                return;
            }

            main.startSpeed = Mathf.Lerp(1.2f, _baseStartSpeed * 2.2f, scaled);
            main.startSize = Mathf.Lerp(_baseStartSize * 0.45f, _baseStartSize * 1.25f, scaled);
            emission.rateOverTime = Mathf.Lerp(6f, _baseRateOverTime * 2f, scaled);
            UpdateNozzleGlow(scaled);
        }

        private void UpdateNozzleGlow(float scaledThrottle)
        {
            if (_glowMpb == null) _glowMpb = new MaterialPropertyBlock();

            if (_nozzleLinerRenderer != null)
            {
                Color linerIdle = new Color(0.14f, 0.34f, 0.52f, 1f);
                Color linerFull = new Color(0.55f, 0.90f, 1.0f, 1f);
                Color c = scaledThrottle <= 0.001f
                    ? new Color(0.06f, 0.10f, 0.14f, 1f)
                    : Color.Lerp(linerIdle, linerFull, Mathf.Clamp01(scaledThrottle));
                _nozzleLinerRenderer.GetPropertyBlock(_glowMpb);
                _glowMpb.SetColor(BaseColorPropId, c);
                _glowMpb.SetColor(ColorPropId, c);
                _nozzleLinerRenderer.SetPropertyBlock(_glowMpb);
            }

            if (_nozzleCoreRenderer != null)
            {
                Color coreIdle = new Color(0.45f, 0.78f, 0.98f, 1f);
                Color coreFull = new Color(1.0f, 1.0f, 1.0f, 1f);
                Color c = scaledThrottle <= 0.001f
                    ? new Color(0.08f, 0.12f, 0.18f, 1f)
                    : Color.Lerp(coreIdle, coreFull, Mathf.Clamp01(scaledThrottle));
                _nozzleCoreRenderer.GetPropertyBlock(_glowMpb);
                _glowMpb.SetColor(BaseColorPropId, c);
                _glowMpb.SetColor(ColorPropId, c);
                _nozzleCoreRenderer.SetPropertyBlock(_glowMpb);
            }
        }
    }

    /// <summary>
    /// Procedural energy shield ellipsoid scaled to the ship's hull bounds.
    /// Plays a one-time shatter burst when depleted and stays offline until shields reboot.
    /// </summary>
    public class ShieldBubble : MonoBehaviour
    {
        private Renderer _renderer;
        private Material _shieldMat;
        private ShipStats _stats;

        private Color _baseShieldColor = new Color(0.2f, 0.72f, 1f, 0.14f);
        private Color _hitFlashColor = new Color(0.55f, 0.92f, 1f, 0.48f);
        private Color _shatterColor = new Color(0.85f, 0.96f, 1f, 0.75f);

        private float _hitFlashTimer;
        private float _shatterTimer;
        private Vector3 _baseScale;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        public void Initialize(
            ShipStats ownerStats,
            Bounds localHullBounds,
            System.Collections.Generic.IReadOnlyList<Vector3> localCellCenters = null,
            float gridScale = 1f)
        {
            _stats = ownerStats;
            if (_stats != null) _stats.OnShieldShattered += HandleShieldShattered;

            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "ShieldEllipsoidMesh";
            sphere.transform.SetParent(transform, false);
            Vector3 center = localHullBounds.center;
            sphere.transform.localPosition = center;

            // Compute proportional semi-axes, then expand minimally so EVERY occupied block corner
            // lies strictly inside (x/rx)^2 + (y/ry)^2 + (z/rz)^2 <= 1 for any ship silhouette.
            float pad = Mathf.Max(0.85f, gridScale * 0.85f);
            Vector3 semi = new Vector3(
                Mathf.Max(1.4f, localHullBounds.extents.x + pad),
                Mathf.Max(1.4f, localHullBounds.extents.y + pad),
                Mathf.Max(1.4f, localHullBounds.extents.z + pad)
            );

            float maxNorm = 1.0f;
            float halfCell = gridScale * 0.52f;
            if (localCellCenters != null && localCellCenters.Count > 0)
            {
                for (int i = 0; i < localCellCenters.Count; i++)
                {
                    Vector3 rel = localCellCenters[i] - center;
                    float ax = (Mathf.Abs(rel.x) + halfCell) / semi.x;
                    float ay = (Mathf.Abs(rel.y) + halfCell) / semi.y;
                    float az = (Mathf.Abs(rel.z) + halfCell) / semi.z;
                    float norm = Mathf.Sqrt(ax * ax + ay * ay + az * az);
                    if (norm > maxNorm) maxNorm = norm;
                }
            }
            else
            {
                // Fallback when only AABB is available: enclose all 8 corners of the bounding box
                float ax = localHullBounds.extents.x / semi.x;
                float ay = localHullBounds.extents.y / semi.y;
                float az = localHullBounds.extents.z / semi.z;
                maxNorm = Mathf.Max(1.0f, Mathf.Sqrt(ax * ax + ay * ay + az * az));
            }

            // Unity's PrimitiveType.Sphere has radius 0.5 (diameter 1.0), so localScale = 2 * semi-axes
            semi *= Mathf.Max(1.04f, maxNorm * 1.07f);
            _baseScale = semi * 2f;
            sphere.transform.localScale = _baseScale;
            sphere.layer = 2; // Ignore Raycast

            if (sphere.TryGetComponent(out Collider col))
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            _renderer = sphere.GetComponent<Renderer>();
            _shieldMat = CreateShieldMaterial(_baseShieldColor);
            _renderer.sharedMaterial = _shieldMat;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
        }

        private void OnDestroy()
        {
            if (_stats != null) _stats.OnShieldShattered -= HandleShieldShattered;
            if (_shieldMat != null)
            {
                if (Application.isPlaying) Destroy(_shieldMat);
                else DestroyImmediate(_shieldMat);
            }
        }

        public void TriggerImpactFlash()
        {
            if (_stats != null && _stats.HasActiveShield)
            {
                _hitFlashTimer = 0.28f;
            }
        }

        private void HandleShieldShattered(ShipStats _)
        {
            _shatterTimer = 0.25f;
            _hitFlashTimer = 0f;
        }

        private void Update()
        {
            if (_renderer == null || _stats == null) return;

            if (_stats.IsDestroyed)
            {
                _renderer.enabled = false;
                return;
            }

            // One-time shatter expand-and-fade effect when shield breaks
            if (_shatterTimer > 0f)
            {
                _shatterTimer = Mathf.Max(0f, _shatterTimer - Time.deltaTime);
                float t = 1f - (_shatterTimer / 0.25f);
                _renderer.enabled = true;
                _renderer.transform.localScale = _baseScale * Mathf.Lerp(1f, 1.32f, t);

                Color sc = _shatterColor;
                sc.a = Mathf.Lerp(0.65f, 0f, t);
                _shieldMat.SetColor(BaseColorId, sc);
                _shieldMat.SetColor(ColorId, sc);
                return;
            }

            bool shieldsUp = _stats.HasActiveShield;
            _renderer.enabled = shieldsUp;
            if (!shieldsUp) return;

            _renderer.transform.localScale = _baseScale;

            if (_hitFlashTimer > 0f)
            {
                _hitFlashTimer = Mathf.Max(0f, _hitFlashTimer - Time.deltaTime);
            }

            float flashT = _hitFlashTimer / 0.28f;
            Color c = Color.Lerp(_baseShieldColor, _hitFlashColor, flashT);
            c.a *= Mathf.Lerp(0.45f, 1f, _stats.ShieldNormalized);

            _shieldMat.SetColor(BaseColorId, c);
            _shieldMat.SetColor(ColorId, c);
        }

        private static Material CreateShieldMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { name = "ShieldBubbleRuntimeMat" };
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor(BaseColorId, color);
            mat.SetColor(ColorId, color);
            return mat;
        }
    }

    /// <summary>
    /// Root runtime container generated by ShipCompiler.
    /// </summary>
    public class CompiledShip : MonoBehaviour
    {
        public ShipStats Stats;
        public MeshFilter BakedHullMeshFilter;
        public MeshRenderer BakedHullMeshRenderer;
        public Collider HullCollider;
        public ShieldBubble Shield;
        public ShipVoxelDamageGrid VoxelDamageGrid;

        public Bounds LocalBounds;
        public Vector3 CenterOfMassGridOffset;

        public readonly List<TurretMount> Turrets = new();
        public readonly List<EngineThruster> Engines = new();
        public readonly List<CriticalComponentHitbox> CriticalHitboxes = new();
        public readonly List<RuntimeAmmoPool> AmmoPools = new();

        public int BakedVertexCount { get; set; }
        public int BakedTriangleCount { get; set; }
        public int BakedSubmeshCount { get; set; }

        public void SetAllEngineThrottle(float throttle)
        {
            for (int i = 0; i < Engines.Count; i++)
            {
                if (Engines[i] != null) Engines[i].SetThrottle(throttle);
            }
        }

        public void SetDirectionalEngineThrottle(Vector3 localAccelNorm, float yawTurnNorm)
        {
            for (int i = 0; i < Engines.Count; i++)
            {
                EngineThruster eng = Engines[i];
                if (eng == null) continue;

                float linearMatch = Mathf.Clamp01(Vector3.Dot(eng.LocalThrustDir, localAccelNorm));
                // Torque contribution around Y (yaw)
                Vector3 torque = Vector3.Cross(eng.LocalPosRelativeToCom, eng.LocalThrustDir);
                float turnMatch = Mathf.Clamp01(torque.y * yawTurnNorm * 0.5f);

                float throttle = Mathf.Clamp01(Mathf.Max(linearMatch, turnMatch));
                eng.SetThrottle(eng.EffectiveOutputMultiplier > 0.01f ? Mathf.Max(0.06f, throttle) : 0f);
            }
        }
    }
}