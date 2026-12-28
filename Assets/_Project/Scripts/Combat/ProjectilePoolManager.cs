using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.Rendering;
using VoxelStarship.Compiler;
using VoxelStarship.Core;

namespace VoxelStarship.Combat
{
    public class ProjectilePoolManager : MonoBehaviour
    {
        public static ProjectilePoolManager Instance { get; private set; }

        [Header("Pool Capacities")]
        [SerializeField] private int defaultProjectilePool = 80;
        [SerializeField] private int maxProjectilePool = 600;
        [SerializeField] private int defaultVfxPool = 40;
        [SerializeField] private int maxVfxPool = 200;

        private UnityEngine.Pool.ObjectPool<CombatProjectile> _projectilePool;
        private UnityEngine.Pool.ObjectPool<PooledBeamTracer> _beamPool;
        private UnityEngine.Pool.ObjectPool<PooledImpactPulse> _vfxPool;

        private readonly List<CombatProjectile> _activeMissiles = new();
        private Material _unlitSolidMat;
        private Material _additiveGlowMat;
        private Material _litMetalMat;
        private Material _trailMat;

        public IReadOnlyList<CombatProjectile> ActiveMissiles => _activeMissiles;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            _unlitSolidMat = CreateUnlitMaterial(transparent: false, additive: false);
            _additiveGlowMat = CreateUnlitMaterial(transparent: true, additive: true);
            _litMetalMat = CreateLitMetalMaterial();
            _trailMat = new Material(Shader.Find("Sprites/Default"));

_projectilePool = new UnityEngine.Pool.ObjectPool<CombatProjectile>(                createFunc: CreateProjectile,
                actionOnGet: p => p.gameObject.SetActive(true),
                actionOnRelease: p =>
                {
                    _activeMissiles.Remove(p);
                    p.gameObject.SetActive(false);
                },
                actionOnDestroy: p => { if (p != null) Destroy(p.gameObject); },
                collectionCheck: false,
                defaultCapacity: defaultProjectilePool,
                maxSize: maxProjectilePool
            );

_beamPool = new UnityEngine.Pool.ObjectPool<PooledBeamTracer>(                createFunc: CreateBeamTracer,
                actionOnGet: b => b.gameObject.SetActive(true),
                actionOnRelease: b => b.gameObject.SetActive(false),
                actionOnDestroy: b => { if (b != null) Destroy(b.gameObject); },
                collectionCheck: false,
                defaultCapacity: 32,
                maxSize: 200
            );

_vfxPool = new UnityEngine.Pool.ObjectPool<PooledImpactPulse>(                createFunc: CreateImpactPulse,
                actionOnGet: v => v.gameObject.SetActive(true),
                actionOnRelease: v => v.gameObject.SetActive(false),
                actionOnDestroy: v => { if (v != null) Destroy(v.gameObject); },
                collectionCheck: false,
                defaultCapacity: defaultVfxPool,
                maxSize: maxVfxPool
            );
            ShipWreckageHulk.OnWreckageBlastVfx += HandleWreckageSecondaryBlast;
        }

        private void OnDestroy()
        {
            ShipWreckageHulk.OnWreckageBlastVfx -= HandleWreckageSecondaryBlast;
            if (Instance == this) Instance = null;
            if (_unlitSolidMat != null) Destroy(_unlitSolidMat);
            if (_additiveGlowMat != null) Destroy(_additiveGlowMat);
            if (_litMetalMat != null) Destroy(_litMetalMat);
            if (_trailMat != null) Destroy(_trailMat);
        }

        private void HandleWreckageSecondaryBlast(Vector3 pos, float radius)
        {
            SpawnImpactVfx(pos, new Color(1f, 0.52f, 0.10f), radius * 1.15f, 0.50f);
            SpawnImpactVfx(pos, new Color(1f, 0.90f, 0.60f), radius * 0.65f, 0.28f);
        }

        public CombatProjectile SpawnProjectile(
            WeaponDefinitionSO weapon,
            CombatUnit owner,
            Vector3 origin,
            Vector3 direction,
            CombatUnit homingTarget)
        {
            CombatProjectile proj = _projectilePool.Get();
            proj.Launch(weapon, owner, origin, direction, homingTarget, p => _projectilePool.Release(p));

            if (weapon.IsHoming)
            {
                _activeMissiles.Add(proj);
            }

            return proj;
        }

        public void SpawnBeamTracer(Vector3 start, Vector3 end, Color color, float width = 0.14f, float duration = 0.09f)
        {
            PooledBeamTracer beam = _beamPool.Get();
            beam.Play(start, end, color, width, duration, b => _beamPool.Release(b));
        }

        public void SpawnImpactVfx(Vector3 position, Color color, float maxRadius = 1.5f, float duration = 0.28f)
        {
            PooledImpactPulse vfx = _vfxPool.Get();
            vfx.Play(position, color, maxRadius, duration, v => _vfxPool.Release(v));
        }

        private CombatProjectile CreateProjectile()
        {
            var go = new GameObject("PooledProjectile");
            go.transform.SetParent(transform, false);
            var proj = go.AddComponent<CombatProjectile>();
            proj.InitializeVisuals(_unlitSolidMat, _additiveGlowMat, _litMetalMat, _trailMat);
            go.SetActive(false);
            return proj;
        }

        private PooledBeamTracer CreateBeamTracer()
        {
            var go = new GameObject("PooledBeamTracer");
            go.transform.SetParent(transform, false);
            var beam = go.AddComponent<PooledBeamTracer>();
            beam.Initialize(_trailMat);
            go.SetActive(false);
            return beam;
        }

        private PooledImpactPulse CreateImpactPulse()
        {
            var go = new GameObject("PooledImpactVFX");
            go.transform.SetParent(transform, false);
            var pulse = go.AddComponent<PooledImpactPulse>();
            pulse.Initialize();
            go.SetActive(false);
            return pulse;
        }

        private static Material CreateUnlitMaterial(bool transparent, bool additive)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader);
            if (transparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", additive ? 2f : 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            return mat;
        }

        private static Material CreateLitMetalMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { name = "ProjectileMetalMat" };
            mat.SetFloat("_Metallic", 0.78f);
            mat.SetFloat("_Smoothness", 0.62f);
            return mat;
        }
    }

    public class PooledBeamTracer : MonoBehaviour
    {
        private LineRenderer _lr;
        private float _timer;
        private float _duration;
        private Color _baseColor;
        private System.Action<PooledBeamTracer> _onRelease;

        public void Initialize(Material mat)
        {
            _lr = gameObject.AddComponent<LineRenderer>();
            _lr.sharedMaterial = mat;
            _lr.positionCount = 2;
            _lr.useWorldSpace = true;
            _lr.shadowCastingMode = ShadowCastingMode.Off;
            _lr.receiveShadows = false;
        }

        public void Play(Vector3 start, Vector3 end, Color color, float width, float duration, System.Action<PooledBeamTracer> onRelease)
        {
            _baseColor = color;
            _duration = Mathf.Max(0.03f, duration);
            _timer = _duration;
            _onRelease = onRelease;

            _lr.startWidth = width;
            _lr.endWidth = width * 0.5f;
            _lr.SetPosition(0, start);
            _lr.SetPosition(1, end);
            _lr.startColor = color;
            _lr.endColor = color;
        }

        private void Update()
        {
            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _onRelease?.Invoke(this);
                return;
            }

            float alpha = Mathf.Clamp01(_timer / _duration);
            Color c = new Color(_baseColor.r, _baseColor.g, _baseColor.b, alpha);
            _lr.startColor = c;
            _lr.endColor = c;
        }
    }

    public class PooledImpactPulse : MonoBehaviour
    {
        private Renderer _renderer;
        private Material _mat;
        private float _timer;
        private float _duration;
        private float _maxRadius;
        private Color _color;
        private System.Action<PooledImpactPulse> _onRelease;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        public void Initialize()
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.transform.SetParent(transform, false);
            if (sphere.TryGetComponent(out Collider c)) Destroy(c);

            _renderer = sphere.GetComponent<Renderer>();
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _mat = new Material(shader);
            _mat.SetFloat("_Surface", 1f);
            _mat.SetFloat("_Blend", 2f); // Additive glow
            _mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            _mat.SetFloat("_DstBlend", (float)BlendMode.One);
            _mat.SetFloat("_ZWrite", 0f);
            _mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _mat.renderQueue = (int)RenderQueue.Transparent;
            _renderer.sharedMaterial = _mat;
        }

        private void OnDestroy()
        {
            if (_mat != null) Destroy(_mat);
        }

        public void Play(Vector3 pos, Color color, float maxRadius, float duration, System.Action<PooledImpactPulse> onRelease)
        {
            transform.position = pos;
            _color = color;
            _maxRadius = maxRadius;
            _duration = Mathf.Max(0.08f, duration);
            _timer = _duration;
            _onRelease = onRelease;
            transform.localScale = Vector3.one * (maxRadius * 0.25f);
        }

        private void Update()
        {
            _timer -= Time.deltaTime;
            if (_timer <= 0f)
            {
                _onRelease?.Invoke(this);
                return;
            }

            float progress = 1f - (_timer / _duration);
            float scale = Mathf.Lerp(_maxRadius * 0.25f, _maxRadius, progress);
            transform.localScale = Vector3.one * scale;

            Color c = new Color(_color.r, _color.g, _color.b, (1f - progress) * 0.85f);
            _mat.SetColor(BaseColorId, c);
            _mat.SetColor(ColorId, c);
        }
    }
}