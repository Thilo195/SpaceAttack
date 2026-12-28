using System;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;

namespace VoxelStarship.Combat
{
    public class CombatProjectile : MonoBehaviour
    {
        private WeaponDefinitionSO _weapon;
        private CombatUnit _owner;
        private CombatUnit _homingTarget;
        private Action<CombatProjectile> _releaseCallback;

        private Vector3 _velocity;
        private float _distanceTraveled;
        private float _missileHp;
        private bool _isRicocheted;
        private bool _isActive;

        // Archetype-specific visual sub-hierarchies (pooled, toggled cleanly on Launch)
        private GameObject _artilleryGroup;
        private Transform _artillerySpinRoot;
        private Renderer _artilleryTracerRenderer;

        private GameObject _rocketGroup;
        private Transform _rocketFlameTransform;

        private GameObject _empGroup;
        private Transform _empOuterTransform;
        private Transform _empHaloTransform;

        private GameObject _blasterGroup;
        private Renderer _blasterGlowRenderer;

        private TrailRenderer _trail;
        private MaterialPropertyBlock _mpb;
        private WeaponArchetype _activeArchetype;
        private float _vfxPhaseOffset;

        private static Mesh _cachedBulletMesh;
        private static Mesh _cachedRocketBodyMesh;
        private static Mesh _cachedRocketConeMesh;
        private static Mesh _cachedCapsuleMesh;
        private static Mesh _cachedSphereMesh;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        public bool IsActive => _isActive;
        public int TeamId { get; private set; }
        public bool IsHomingMissile => _weapon != null && _weapon.IsHoming && !_isRicocheted;
        public Vector3 Velocity => _velocity;

        public void InitializeVisuals(Material unlitMat, Material additiveGlowMat, Material litMetalMat, Material trailMat)
        {
            _mpb = new MaterialPropertyBlock();
            EnsureSharedMeshes();

            BuildArtilleryVisual(litMetalMat, additiveGlowMat);
            BuildRocketVisual(litMetalMat, additiveGlowMat);
            BuildEmpVisual(unlitMat, additiveGlowMat);
            BuildBlasterVisual(unlitMat, additiveGlowMat);

            _trail = gameObject.AddComponent<TrailRenderer>();
            _trail.sharedMaterial = trailMat;
            _trail.time = 0.22f;
            _trail.startWidth = 0.22f;
            _trail.endWidth = 0.02f;
            _trail.shadowCastingMode = ShadowCastingMode.Off;
            _trail.receiveShadows = false;
        }

        public void Launch(
            WeaponDefinitionSO weapon,
            CombatUnit owner,
            Vector3 origin,
            Vector3 direction,
            CombatUnit homingTarget,
            Action<CombatProjectile> onRelease)
        {
            _weapon = weapon;
            _owner = owner;
            TeamId = owner != null ? owner.TeamId : 0;
            _homingTarget = weapon.IsHoming ? homingTarget : null;
            _releaseCallback = onRelease;
            _activeArchetype = weapon.Archetype;

            Vector3 dir = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
            _velocity = dir * weapon.ProjectileSpeed;
            _distanceTraveled = 0f;
            _missileHp = weapon.MissileHealth;
            _isRicocheted = false;
            _isActive = true;
            _vfxPhaseOffset = UnityEngine.Random.Range(0f, 100f);

            transform.position = origin;
            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            ConfigureVisualForWeapon(weapon, TeamId);
        }

        private void ConfigureVisualForWeapon(WeaponDefinitionSO weapon, int teamId)
        {
            _artilleryGroup.SetActive(false);
            _rocketGroup.SetActive(false);
            _empGroup.SetActive(false);
            _blasterGroup.SetActive(false);

            Vector3 baseScale = weapon.ProjectileScale;
            float sizeScale = Mathf.Max(0.25f, baseScale.x);

            switch (weapon.Archetype)
            {
                case WeaponArchetype.HeavyArtillery:
                {
                    _artilleryGroup.SetActive(true);
                    // Large physical tapered artillery bullet (scales up massively for 3x3x3 Capital Cannon!)
                    float radial = Mathf.Max(0.42f, baseScale.x * 1.15f);
                    float length = Mathf.Max(1.65f, baseScale.z * 0.95f);
                    transform.localScale = new Vector3(radial, radial, length);

                    Color tracerCol = new Color(1.0f, 0.62f, 0.14f, 1f);
                    ApplyTint(_artilleryTracerRenderer, tracerCol);

                    SetupTrail(
                        time: Mathf.Lerp(0.18f, 0.34f, Mathf.InverseLerp(0.4f, 0.95f, radial)),
                        startWidth: radial * 0.72f,
                        endWidth: 0.04f,
                        startColor: new Color(1.0f, 0.70f, 0.25f, 0.90f),
                        endColor: new Color(0.55f, 0.50f, 0.45f, 0f)
                    );
                    break;
                }

                case WeaponArchetype.MissileTorpedo:
                {
                    _rocketGroup.SetActive(true);
                    float radial = Mathf.Max(0.46f, sizeScale * 1.1f);
                    float length = Mathf.Max(1.85f, baseScale.z * 1.05f);
                    transform.localScale = new Vector3(radial, radial, length);

                    SetupTrail(
                        time: 0.72f,
                        startWidth: radial * 0.85f,
                        endWidth: radial * 0.15f,
                        startColor: new Color(1.0f, 0.58f, 0.16f, 0.92f),
                        endColor: new Color(0.62f, 0.64f, 0.68f, 0f)
                    );
                    break;
                }

                case WeaponArchetype.IonEmpCannon:
                {
                    _empGroup.SetActive(true);
                    // Vivid electric yellow EMP plasma bolt
                    float radial = Mathf.Max(0.32f, sizeScale * 1.15f);
                    float length = Mathf.Max(2.1f, baseScale.z * 1.15f);
                    transform.localScale = new Vector3(radial, radial, length);

                    SetupTrail(
                        time: 0.16f,
                        startWidth: radial * 0.95f,
                        endWidth: 0.02f,
                        startColor: new Color(1.0f, 0.92f, 0.18f, 0.92f),
                        endColor: new Color(1.0f, 0.75f, 0.05f, 0f)
                    );
                    break;
                }

                case WeaponArchetype.LaserCannon:
                {
                    _blasterGroup.SetActive(true);
                    // Heavy Star Wars Turbolaser / Fixed Laser Array bolt (brighter, thicker, longer than Flak PD!)
                    Color laserCol = teamId == 0
                        ? new Color(0.18f, 0.78f, 1.0f, 0.98f)   // Republic/Rebel Blue-Cyan Heavy Laser
                        : new Color(1.0f, 0.16f, 0.12f, 0.98f);  // Imperial Crimson Heavy Turbolaser

                    ApplyTint(_blasterGlowRenderer, laserCol);

                    float radial = Mathf.Max(0.32f, sizeScale * 1.1f);
                    float length = Mathf.Max(3.6f, baseScale.z * 1.65f);
                    transform.localScale = new Vector3(radial, radial, length);

                    SetupTrail(
                        time: 0.14f,
                        startWidth: radial * 0.95f,
                        endWidth: 0.03f,
                        startColor: laserCol,
                        endColor: new Color(laserCol.r, laserCol.g, laserCol.b, 0f)
                    );
                    break;
                }

                case WeaponArchetype.FlakPointDefense:
                default:
                {
                    _blasterGroup.SetActive(true);
                    // Star Wars-style crisp laser blaster bolt (Allies: Rebel/Jedi Green or Blue; Enemies: Imperial Red)
                    Color blasterCol = teamId == 0
                        ? new Color(0.18f, 1.0f, 0.36f, 0.95f)  // Star Wars Green Blaster
                        : new Color(1.0f, 0.14f, 0.14f, 0.95f); // Star Wars Red Blaster

                    ApplyTint(_blasterGlowRenderer, blasterCol);

                    float radial = Mathf.Max(0.20f, sizeScale * 0.85f);
                    float length = Mathf.Max(2.8f, baseScale.z * 1.55f);
                    transform.localScale = new Vector3(radial, radial, length);

                    SetupTrail(
                        time: 0.09f,
                        startWidth: radial * 0.90f,
                        endWidth: 0.02f,
                        startColor: blasterCol,
                        endColor: new Color(blasterCol.r, blasterCol.g, blasterCol.b, 0f)
                    );
                    break;
                }
            }
        }

        private void SetupTrail(float time, float startWidth, float endWidth, Color startColor, Color endColor)
        {
            if (_trail == null) return;
            _trail.Clear();
            _trail.time = time;
            _trail.startWidth = startWidth;
            _trail.endWidth = endWidth;
            _trail.startColor = startColor;
            _trail.endColor = endColor;
        }

        public void ApplyInterceptDamage(float damage)
        {
            if (!_isActive || !IsHomingMissile) return;

            _missileHp -= damage;
            if (_missileHp <= 0f)
            {
                ProjectilePoolManager.Instance?.SpawnImpactVfx(transform.position, new Color(1f, 0.65f, 0.2f), 1.8f);
                DeactivateAndRelease();
            }
        }

        private void Update()
        {
            if (!_isActive || _weapon == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // Subtle per-archetype flight animations
            if (_activeArchetype == WeaponArchetype.HeavyArtillery && _artillerySpinRoot != null)
            {
                _artillerySpinRoot.Rotate(0f, 0f, 720f * dt, Space.Self);
            }
            else if (_activeArchetype == WeaponArchetype.MissileTorpedo && _rocketFlameTransform != null)
            {
                float flicker = 0.82f + 0.36f * Mathf.PerlinNoise(Time.time * 32f, _vfxPhaseOffset);
                _rocketFlameTransform.localScale = new Vector3(0.58f, 0.58f, 0.95f * flicker);
            }
            else if (_activeArchetype == WeaponArchetype.IonEmpCannon)
            {
                float crackle = 0.88f + 0.26f * Mathf.Sin(Time.time * 42f + _vfxPhaseOffset);
                if (_empOuterTransform != null)
                    _empOuterTransform.localScale = new Vector3(1.55f * crackle, 1.55f * crackle, 1.15f);
                if (_empHaloTransform != null)
                    _empHaloTransform.Rotate(0f, 0f, 540f * dt, Space.Self);
            }

            // Homing steering for Missiles/Torpedoes (aims at real living hull blocks + lead, works for negative-Y / asymmetric ships)
            if (IsHomingMissile && _homingTarget != null && _homingTarget.IsAlive)
            {
                Vector3 aimPos = GetHomingAimPoint(_homingTarget);
                Vector3 toAim = aimPos - transform.position;
                float dist = toAim.magnitude;

                if (dist > 0.01f)
                {
                    // Lead moving targets proportionally to time-to-impact
                    if (_homingTarget.Motor != null && _weapon.ProjectileSpeed > 1f)
                    {
                        float leadTime = Mathf.Min(1.25f, dist / _weapon.ProjectileSpeed);
                        Vector3 leadPos = aimPos + _homingTarget.Motor.CurrentVelocity * leadTime;
                        toAim = leadPos - transform.position;
                    }

                    Vector3 toTarget = toAim.normalized;
                    Vector3 currentDir = _velocity.normalized;
                    float targetRadius = _homingTarget.Stats != null ? _homingTarget.Stats.BoundingRadius : 4f;
                    // Boost turn authority in terminal phase so missiles never orbit a target endlessly
                    float terminalBoost = dist < Mathf.Max(18f, targetRadius * 2.2f) ? 1.85f : 1.0f;
                    float maxRadians = _weapon.HomingTurnRateDeg * terminalBoost * Mathf.Deg2Rad * dt;
                    Vector3 steered = Vector3.RotateTowards(currentDir, toTarget, maxRadians, 0f);
                    _velocity = steered * _weapon.ProjectileSpeed;
                    transform.rotation = Quaternion.LookRotation(steered, Vector3.up);
                }
            }

            Vector3 prevPos = transform.position;
            Vector3 step = _velocity * dt;
            float stepDist = step.magnitude;

            // Continuous raycast prevents high-speed railgun shells from tunneling through hull meshes
            if (stepDist > 0.0001f)
            {
                Vector3 dir = step / stepDist;

                // Flak/blaster projectiles also check proximity detonation against enemy missiles
                if (_weapon.CanInterceptMissiles && TryInterceptMissileAlongSegment(prevPos, dir, stepDist))
                {
                    DeactivateAndRelease();
                    return;
                }

                RaycastHit[] hits = Physics.RaycastAll(prevPos, dir, stepDist, ~0, QueryTriggerInteraction.Ignore);
                if (hits.Length == 0 && IsHomingMissile)
                {
                    // Forgiving warhead proximity sweep so homing missiles never graze past thin wings or offset hulls
                    hits = Physics.SphereCastAll(prevPos, 0.42f, dir, stepDist, ~0, QueryTriggerInteraction.Ignore);
                }
                if (hits.Length > 0)
                {
                    Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

                    for (int i = 0; i < hits.Length; i++)
                    {
                        CombatUnit hitUnit = hits[i].collider.GetComponentInParent<CombatUnit>();
                        if (hitUnit == null || !hitUnit.IsAlive) continue;

                        if (hitUnit == _owner || hitUnit.TeamId == TeamId) continue;

                        if (_isRicocheted)
                        {
                            DeactivateAndRelease();
                            return;
                        }

                        Vector3 hitPoint = hits[i].distance > 0.001f ? hits[i].point : prevPos;
                        Vector3 hitNormal = hits[i].normal.sqrMagnitude > 0.001f ? hits[i].normal : -dir;

                        ImpactResolution res = CombatDamageResolver.ResolveShipHit(
                            hitUnit,
                            TeamId,
                            _weapon,
                            hitPoint,
                            hitNormal,
                            dir
                        );

                        if (res.DidRicochet)
                        {
                            _isRicocheted = true;
                            _homingTarget = null;
                            transform.position = hitPoint + hitNormal * 0.15f;
                            _velocity = res.RicochetDirection * (_weapon.ProjectileSpeed * 0.65f);
                            transform.rotation = Quaternion.LookRotation(_velocity.normalized, Vector3.up);
                            transform.localScale *= 0.7f;
                            ApplyTint(_artilleryTracerRenderer, new Color(1f, 0.95f, 0.55f, 1f));
                            return;
                        }

                        DeactivateAndRelease();
                        return;
                    }
                }
            }

            transform.position = prevPos + step;
            _distanceTraveled += stepDist;

            float maxDist = _isRicocheted ? Mathf.Min(120f, _weapon.MaxTravelDistance) : _weapon.MaxTravelDistance;
            if (_distanceTraveled >= maxDist)
            {
                DeactivateAndRelease();
            }
        }

        private static Vector3 GetHomingAimPoint(CombatUnit target)
        {
            if (target == null) return Vector3.zero;
            if (target.Compiled != null && target.Compiled.VoxelDamageGrid != null)
            {
                return target.Compiled.VoxelDamageGrid.GetLivingAimCenterWorld();
            }
            if (target.Compiled != null && target.Compiled.HullCollider != null)
            {
                return target.Compiled.HullCollider.bounds.center;
            }
            return target.transform.position;
        }

        private bool TryInterceptMissileAlongSegment(Vector3 start, Vector3 dir, float length)
        {
            if (ProjectilePoolManager.Instance == null) return false;
            var missiles = ProjectilePoolManager.Instance.ActiveMissiles;
            float proxSqr = _weapon.FlakProximityRadius * _weapon.FlakProximityRadius;

            for (int i = missiles.Count - 1; i >= 0; i--)
            {
                CombatProjectile m = missiles[i];
                if (m == null || !m.IsActive || m.TeamId == TeamId) continue;

                Vector3 toMissile = m.transform.position - start;
                float proj = Mathf.Clamp(Vector3.Dot(toMissile, dir), 0f, length);
                Vector3 closest = start + dir * proj;

                if ((m.transform.position - closest).sqrMagnitude <= proxSqr)
                {
                    m.ApplyInterceptDamage(_weapon.BaseDamage * 1.5f);
                    return true;
                }
            }

            return false;
        }

        private void ApplyTint(Renderer r, Color c)
        {
            if (r == null) return;
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, c);
            _mpb.SetColor(ColorId, c);
            r.SetPropertyBlock(_mpb);
        }

        public void DeactivateAndRelease()
        {
            if (!_isActive) return;
            _isActive = false;
            _releaseCallback?.Invoke(this);
        }

        // =========================================================================
        // DISTINCT ARCHETYPE VISUAL BUILDERS
        // =========================================================================

        private void BuildArtilleryVisual(Material litMetalMat, Material additiveGlowMat)
        {
            _artilleryGroup = new GameObject("ArtilleryShellVisual");
            _artilleryGroup.transform.SetParent(transform, false);
            _artillerySpinRoot = _artilleryGroup.transform;

            // Metallic brass/steel tapered ballistic shell
            Renderer shellR = AddMeshChild("BulletBody", _artilleryGroup.transform, _cachedBulletMesh, litMetalMat,
                Vector3.zero, Quaternion.identity, Vector3.one);
            ApplyTint(shellR, new Color(0.86f, 0.72f, 0.42f, 1f));

            // Glowing molten tracer base at the rear of the bullet
            _artilleryTracerRenderer = AddMeshChild("TracerGlow", _artilleryGroup.transform, _cachedSphereMesh, additiveGlowMat,
                new Vector3(0f, 0f, -0.52f), Quaternion.identity, new Vector3(0.85f, 0.85f, 0.95f));
            ApplyTint(_artilleryTracerRenderer, new Color(1.0f, 0.65f, 0.15f, 1f));
        }

        private void BuildRocketVisual(Material litMetalMat, Material additiveGlowMat)
        {
            _rocketGroup = new GameObject("RocketVisual");
            _rocketGroup.transform.SetParent(transform, false);

            // Silver-white rocket fuselage + 4 tail fins
            Renderer bodyR = AddMeshChild("RocketBody", _rocketGroup.transform, _cachedRocketBodyMesh, litMetalMat,
                Vector3.zero, Quaternion.identity, Vector3.one);
            ApplyTint(bodyR, new Color(0.88f, 0.90f, 0.94f, 1f));

            // Bright crimson warhead nosecone
            Renderer coneR = AddMeshChild("WarheadCone", _rocketGroup.transform, _cachedRocketConeMesh, litMetalMat,
                new Vector3(0f, 0f, 0.42f), Quaternion.identity, Vector3.one);
            ApplyTint(coneR, new Color(0.92f, 0.18f, 0.14f, 1f));

            // Glowing orange-white rocket exhaust flame at tail
            Renderer flameR = AddMeshChild("ExhaustFlame", _rocketGroup.transform, _cachedRocketConeMesh, additiveGlowMat,
                new Vector3(0f, 0f, -0.45f), Quaternion.Euler(180f, 0f, 0f), new Vector3(0.58f, 0.58f, 0.95f));
            ApplyTint(flameR, new Color(1.0f, 0.70f, 0.20f, 0.95f));
            _rocketFlameTransform = flameR.transform;
        }

        private void BuildEmpVisual(Material unlitMat, Material additiveGlowMat)
        {
            _empGroup = new GameObject("EmpYellowBoltVisual");
            _empGroup.transform.SetParent(transform, false);

            // White-yellow hot plasma core
            Renderer coreR = AddMeshChild("EmpCore", _empGroup.transform, _cachedCapsuleMesh, unlitMat,
                Vector3.zero, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.55f, 0.48f, 0.55f));
            ApplyTint(coreR, new Color(1.0f, 0.98f, 0.72f, 1f));

            // Outer additive electric yellow plasma aura
            Renderer outerR = AddMeshChild("EmpAura", _empGroup.transform, _cachedCapsuleMesh, additiveGlowMat,
                Vector3.zero, Quaternion.Euler(90f, 0f, 0f), new Vector3(1.55f, 0.58f, 1.55f));
            ApplyTint(outerR, new Color(1.0f, 0.86f, 0.08f, 0.78f));
            _empOuterTransform = outerR.transform;

            // Crackling yellow cross-halo ring
            Renderer haloR = AddMeshChild("EmpHalo", _empGroup.transform, _cachedSphereMesh, additiveGlowMat,
                Vector3.zero, Quaternion.identity, new Vector3(1.9f, 0.35f, 0.45f));
            ApplyTint(haloR, new Color(1.0f, 0.92f, 0.22f, 0.85f));
            _empHaloTransform = haloR.transform;
        }

        private void BuildBlasterVisual(Material unlitMat, Material additiveGlowMat)
        {
            _blasterGroup = new GameObject("StarWarsBlasterVisual");
            _blasterGroup.transform.SetParent(transform, false);

            // Classic Star Wars pure white-hot inner laser core
            Renderer coreR = AddMeshChild("BlasterWhiteCore", _blasterGroup.transform, _cachedCapsuleMesh, unlitMat,
                Vector3.zero, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.45f, 0.52f, 0.45f));
            ApplyTint(coreR, Color.white);

            // Vivid additive outer laser halo (tinted Red / Green / Blue per team)
            _blasterGlowRenderer = AddMeshChild("BlasterColorHalo", _blasterGroup.transform, _cachedCapsuleMesh, additiveGlowMat,
                Vector3.zero, Quaternion.Euler(90f, 0f, 0f), new Vector3(1.35f, 0.58f, 1.35f));
            ApplyTint(_blasterGlowRenderer, new Color(1.0f, 0.14f, 0.14f, 0.95f));
        }

        private static Renderer AddMeshChild(
            string childName,
            Transform parent,
            Mesh mesh,
            Material mat,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return mr;
        }

        // =========================================================================
        // PROCEDURAL PROJECTILE MESHES (CACHED ONCE)
        // =========================================================================

        private static void EnsureSharedMeshes()
        {
            if (_cachedBulletMesh == null) _cachedBulletMesh = BuildOgiveBulletMesh();
            if (_cachedRocketBodyMesh == null) _cachedRocketBodyMesh = BuildRocketBodyWithFinsMesh();
            if (_cachedRocketConeMesh == null) _cachedRocketConeMesh = BuildConeMesh(radius: 0.36f, length: 0.48f, segments: 10);
            if (_cachedCapsuleMesh == null) _cachedCapsuleMesh = ExtractPrimitive(PrimitiveType.Capsule);
            if (_cachedSphereMesh == null) _cachedSphereMesh = ExtractPrimitive(PrimitiveType.Sphere);
        }

        private static Mesh ExtractPrimitive(PrimitiveType type)
        {
            var temp = GameObject.CreatePrimitive(type);
            Mesh m = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
            return m;
        }

        /// <summary>
        /// Tapered ballistic artillery shell pointing along +Z (z = -0.5 base to z = +0.6 tip).
        /// </summary>
        private static Mesh BuildOgiveBulletMesh()
        {
            const int segs = 12;
            float[] ringZ = { -0.50f, 0.08f, 0.34f, 0.56f };
            float[] ringR = {  0.42f, 0.42f, 0.28f, 0.02f };

            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();

            for (int r = 0; r < ringZ.Length; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    float a = (s / (float)segs) * Mathf.PI * 2f;
                    verts.Add(new Vector3(Mathf.Cos(a) * ringR[r], Mathf.Sin(a) * ringR[r], ringZ[r]));
                }
            }

            for (int r = 0; r < ringZ.Length - 1; r++)
            {
                int rowA = r * segs;
                int rowB = (r + 1) * segs;
                for (int s = 0; s < segs; s++)
                {
                    int sn = (s + 1) % segs;
                    tris.Add(rowA + s); tris.Add(rowB + s); tris.Add(rowB + sn);
                    tris.Add(rowA + s); tris.Add(rowB + sn); tris.Add(rowA + sn);
                }
            }

            // Rear flat cap
            int rearCenter = verts.Count;
            verts.Add(new Vector3(0f, 0f, ringZ[0]));
            for (int s = 0; s < segs; s++)
            {
                int sn = (s + 1) % segs;
                tris.Add(rearCenter); tris.Add(sn); tris.Add(s);
            }

            var mesh = new Mesh { name = "ArtilleryBulletMesh" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Cylindrical rocket body along +Z with 4 swept rear stabilizing fins.
        /// </summary>
        private static Mesh BuildRocketBodyWithFinsMesh()
        {
            const int segs = 10;
            const float r = 0.36f;
            const float zBack = -0.45f;
            const float zFront = 0.42f;

            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();

            // Cylinder body
            for (int s = 0; s < segs; s++)
            {
                float a = (s / (float)segs) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, zBack));
                verts.Add(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, zFront));
            }
            for (int s = 0; s < segs; s++)
            {
                int sn = (s + 1) % segs;
                int i0 = s * 2, i1 = s * 2 + 1, i2 = sn * 2, i3 = sn * 2 + 1;
                tris.Add(i0); tris.Add(i1); tris.Add(i3);
                tris.Add(i0); tris.Add(i3); tris.Add(i2);
            }

            // 4 swept fins at 0, 90, 180, 270 deg (double-sided)
            for (int f = 0; f < 4; f++)
            {
                float angle = f * 90f * Mathf.Deg2Rad;
                Vector3 radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                Vector3 p0 = radial * (r * 0.9f) + new Vector3(0f, 0f, zBack);
                Vector3 p1 = radial * (r * 0.9f) + new Vector3(0f, 0f, zBack + 0.36f);
                Vector3 p2 = radial * (r * 2.25f) + new Vector3(0f, 0f, zBack - 0.12f);

                int b = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2);
                tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
            }

            var mesh = new Mesh { name = "RocketBodyMesh" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildConeMesh(float radius, float length, int segments)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();

            int tipIdx = 0;
            verts.Add(new Vector3(0f, 0f, length));

            for (int s = 0; s < segments; s++)
            {
                float a = (s / (float)segments) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f));
            }

            for (int s = 0; s < segments; s++)
            {
                int curr = 1 + s;
                int next = 1 + ((s + 1) % segments);
                tris.Add(tipIdx); tris.Add(next); tris.Add(curr);
            }

            var mesh = new Mesh { name = "RocketConeMesh" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
