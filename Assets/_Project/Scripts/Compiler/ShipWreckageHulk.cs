using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace VoxelStarship.Compiler
{
    /// <summary>
    /// Standalone physically tumbling 3D wreckage hulk created when a ship is sheared in two,
    /// loses a wing/nose section, or breaks apart upon destruction.
    /// Carries the exact extracted baked hull geometry, scorched vertex colors, materials,
    /// and any detached turrets/engines, drifting and tumbling realistically through space
    /// with breach sparks before gradually burning out.
    /// </summary>
    public class ShipWreckageHulk : MonoBehaviour
    {
        public static event Action<Vector3, float> OnWreckageBlastVfx;

        private Mesh _ownedMesh;
        private Material _ownedSparkMat;
        private Vector3 _velocity;
        private Vector3 _angularVelocityDeg;
        private float _age;
        private float _lifetime = 22f;
        private float _fadeDuration = 3.5f;
        private Vector3 _initialScale = Vector3.one;

        private bool _pendingSecondaryCookOff;
        private float _secondaryCookOffDelay;
        private float _secondaryCookOffRadius;

        public static ShipWreckageHulk SpawnFromBlocks(
            Transform sourceShipTransform,
            Mesh sourceBakedMesh,
            Material[] sourceMaterials,
            Vector3[] liveVertices,
            Color32[] liveVertexColors,
            List<RuntimeBlockState> severedBlocks,
            Vector3 inheritedVelocity,
            Vector3 breachOriginWorld,
            float lifetimeSeconds = 22f)
        {
            if (sourceShipTransform == null || sourceBakedMesh == null || liveVertices == null || severedBlocks == null || severedBlocks.Count == 0)
                return null;

            int srcVertCount = liveVertices.Length;
            var includedVert = new bool[srcVertCount];
            int includedCount = 0;

            Vector3 localCenterSum = Vector3.zero;
            int volatileCount = 0;

            for (int i = 0; i < severedBlocks.Count; i++)
            {
                RuntimeBlockState b = severedBlocks[i];
                if (b == null) continue;
                localCenterSum += b.LocalCenterPos;
                if (b.IsVolatileBlock) volatileCount++;

                if (b.BakedVertexStart >= 0 && b.BakedVertexCount > 0)
                {
                    int end = Mathf.Min(srcVertCount, b.BakedVertexStart + b.BakedVertexCount);
                    for (int v = b.BakedVertexStart; v < end; v++)
                    {
                        if (!includedVert[v])
                        {
                            includedVert[v] = true;
                            includedCount++;
                        }
                    }
                }
            }

            Vector3 chunkLocalCenter = localCenterSum / severedBlocks.Count;
            Vector3 chunkWorldPos = sourceShipTransform.TransformPoint(chunkLocalCenter);
            Quaternion chunkWorldRot = sourceShipTransform.rotation;

            // Build compact mesh containing ONLY the severed chunk's triangles
            Mesh hulkMesh = null;
            Material[] hulkMaterials = null;

            if (includedCount >= 3)
            {
                Vector3[] srcNormals = sourceBakedMesh.normals;
                Vector2[] srcUvs = sourceBakedMesh.uv;
                Vector4[] srcTangents = sourceBakedMesh.tangents;
                bool hasNormals = srcNormals != null && srcNormals.Length == srcVertCount;
                bool hasUvs = srcUvs != null && srcUvs.Length == srcVertCount;
                bool hasTangents = srcTangents != null && srcTangents.Length == srcVertCount;
                bool hasColors = liveVertexColors != null && liveVertexColors.Length == srcVertCount;

                Vector3 breachLocal = sourceShipTransform.InverseTransformPoint(breachOriginWorld);

                var oldToNew = new int[srcVertCount];
                for (int i = 0; i < srcVertCount; i++) oldToNew[i] = -1;

                var newVerts = new List<Vector3>(includedCount);
                var newNormals = hasNormals ? new List<Vector3>(includedCount) : null;
                var newUvs = hasUvs ? new List<Vector2>(includedCount) : null;
                var newTangents = hasTangents ? new List<Vector4>(includedCount) : null;
                var newColors = new List<Color32>(includedCount);

                for (int v = 0; v < srcVertCount; v++)
                {
                    if (!includedVert[v]) continue;
                    oldToNew[v] = newVerts.Count;

                    Vector3 srcV = liveVertices[v];
                    newVerts.Add(srcV - chunkLocalCenter);

                    if (hasNormals) newNormals.Add(srcNormals[v]);
                    if (hasUvs) newUvs.Add(srcUvs[v]);
                    if (hasTangents) newTangents.Add(srcTangents[v]);

                    // Darken/char vertices slightly, especially near the sheared fracture edge
                    Color32 baseC = hasColors ? liveVertexColors[v] : new Color32(160, 160, 160, 255);
                    float distToBreach = Vector3.Distance(srcV, breachLocal);
                    float charFactor = Mathf.Lerp(0.32f, 0.80f, Mathf.Clamp01(distToBreach / 4.0f));
                    newColors.Add(new Color32(
                        (byte)(baseC.r * charFactor),
                        (byte)(baseC.g * charFactor * 0.92f),
                        (byte)(baseC.b * charFactor * 0.86f),
                        255
                    ));
                }

                int subMeshCount = sourceBakedMesh.subMeshCount;
                var subMeshTris = new List<int[]>(subMeshCount);
                var usedMats = new List<Material>(subMeshCount);

                for (int sm = 0; sm < subMeshCount; sm++)
                {
                    int[] srcTris = sourceBakedMesh.GetTriangles(sm);
                    var dstTris = new List<int>(srcTris.Length / 4);

                    for (int t = 0; t < srcTris.Length; t += 3)
                    {
                        int i0 = srcTris[t];
                        int i1 = srcTris[t + 1];
                        int i2 = srcTris[t + 2];

                        if (i0 < srcVertCount && i1 < srcVertCount && i2 < srcVertCount
                            && oldToNew[i0] >= 0 && oldToNew[i1] >= 0 && oldToNew[i2] >= 0)
                        {
                            dstTris.Add(oldToNew[i0]);
                            dstTris.Add(oldToNew[i1]);
                            dstTris.Add(oldToNew[i2]);
                        }
                    }

                    if (dstTris.Count >= 3)
                    {
                        subMeshTris.Add(dstTris.ToArray());
                        Material mat = (sourceMaterials != null && sm < sourceMaterials.Length) ? sourceMaterials[sm] : null;
                        usedMats.Add(mat);
                    }
                }

                if (subMeshTris.Count > 0)
                {
                    hulkMesh = new Mesh
                    {
                        name = $"WreckageHulk_{sourceShipTransform.name}_{severedBlocks.Count}b",
                        indexFormat = newVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                    };
                    hulkMesh.SetVertices(newVerts);
                    if (hasNormals) hulkMesh.SetNormals(newNormals);
                    if (hasUvs) hulkMesh.SetUVs(0, newUvs);
                    if (hasTangents) hulkMesh.SetTangents(newTangents);
                    hulkMesh.SetColors(newColors);
                    hulkMesh.subMeshCount = subMeshTris.Count;
                    for (int sm = 0; sm < subMeshTris.Count; sm++)
                    {
                        hulkMesh.SetTriangles(subMeshTris[sm], sm);
                    }
                    hulkMesh.RecalculateBounds();
                    hulkMaterials = usedMats.ToArray();
                }
            }

            // Create standalone wreckage hulk GameObject
            var hulkGo = new GameObject($"Wreckage_{sourceShipTransform.name}_{severedBlocks.Count}blocks");
            hulkGo.transform.SetPositionAndRotation(chunkWorldPos, chunkWorldRot);
            hulkGo.transform.localScale = sourceShipTransform.lossyScale;

            var hulk = hulkGo.AddComponent<ShipWreckageHulk>();
            hulk._ownedMesh = hulkMesh;
            hulk._initialScale = hulkGo.transform.localScale;
            hulk._lifetime = Mathf.Clamp(lifetimeSeconds + UnityEngine.Random.Range(-2.5f, 3.5f), 10f, 32f);

            if (hulkMesh != null)
            {
                var mf = hulkGo.AddComponent<MeshFilter>();
                mf.sharedMesh = hulkMesh;
                var mr = hulkGo.AddComponent<MeshRenderer>();
                mr.sharedMaterials = hulkMaterials;
            }

            // Reparent surviving turrets & engines attached to the severed chunk so they tumble away with the wreck!
            for (int i = 0; i < severedBlocks.Count; i++)
            {
                RuntimeBlockState b = severedBlocks[i];
                if (b == null) continue;

                if (b.LinkedTurret != null)
                {
                    b.LinkedTurret.PowerEfficiency = 0f;
                    // Disable any combat firing scripts (e.g. TurretController) without referencing Combat namespace
                    foreach (MonoBehaviour mb in b.LinkedTurret.GetComponents<MonoBehaviour>())
                    {
                        if (mb != null && mb != b.LinkedTurret)
                            mb.enabled = false;
                    }
                    b.LinkedTurret.transform.SetParent(hulkGo.transform, worldPositionStays: true);
                    b.LinkedTurret = null; // Prevent parent's PhysicallyDestroyBlock from hiding it
                }

                if (b.LinkedEngine != null)
                {
                    b.LinkedEngine.EffectiveOutputMultiplier = 0f;
                    b.LinkedEngine.SetThrottle(0f);
                    b.LinkedEngine.transform.SetParent(hulkGo.transform, worldPositionStays: true);
                    b.LinkedEngine = null;
                }
            }

            // Compute realistic separation drift & 3D angular tumble scaled inversely with chunk mass/size
            float sizeScale = Mathf.Sqrt(Mathf.Max(1f, severedBlocks.Count));
            Vector3 away = chunkWorldPos - breachOriginWorld;
            if (away.sqrMagnitude < 0.04f)
                away = UnityEngine.Random.onUnitSphere;
            else
                away.Normalize();

            Vector3 lateralJitter = UnityEngine.Random.onUnitSphere * 0.35f;
            float sepSpeed = Mathf.Lerp(2.2f, 7.2f, 1f / sizeScale) * UnityEngine.Random.Range(0.85f, 1.25f);
            hulk._velocity = inheritedVelocity * 0.72f + (away + lateralJitter).normalized * sepSpeed;

            // Tumble axis biased perpendicular to separation vector so wings/halves peel away realistically
            Vector3 tumbleAxis = Vector3.Cross(away, UnityEngine.Random.onUnitSphere);
            if (tumbleAxis.sqrMagnitude < 0.01f) tumbleAxis = UnityEngine.Random.onUnitSphere;
            tumbleAxis.Normalize();
            float spinDegPerSec = Mathf.Lerp(8f, 42f, 1f / sizeScale) * UnityEngine.Random.Range(0.75f, 1.3f);
            hulk._angularVelocityDeg = tumbleAxis * spinDegPerSec;

            // Attach shearing spark/ember particle emitter near the fracture edge
            Vector3 breachSideLocal = hulkGo.transform.InverseTransformPoint(
                Vector3.Lerp(chunkWorldPos, breachOriginWorld, 0.45f)
            );
            hulk.AttachBreachSparks(breachSideLocal, Mathf.Clamp(sizeScale * 0.45f, 0.5f, 3.5f));

            // Schedule a dramatic secondary cook-off flash if the detached section carried reactors/ammo!
            if (volatileCount > 0)
            {
                hulk._pendingSecondaryCookOff = true;
                hulk._secondaryCookOffDelay = UnityEngine.Random.Range(0.65f, 2.2f);
                hulk._secondaryCookOffRadius = Mathf.Clamp(2.5f + volatileCount * 0.9f, 2.5f, 7.5f);
            }

            return hulk;
        }

        private void AttachBreachSparks(Vector3 localPos, float radius)
        {
            var psGo = new GameObject("BreachSparks");
            psGo.transform.SetParent(transform, false);
            psGo.transform.localPosition = localPos;

            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 8.5f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 2.1f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 3.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.48f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 96;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.72f, 0.22f, 0.95f),
                new Color(1f, 0.28f, 0.08f, 0.85f)
            );

            var emission = ps.emission;
            emission.rateOverTime = Mathf.Clamp(8f + radius * 5f, 8f, 26f);

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius;

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] {
                    new GradientColorKey(new Color(1f, 0.85f, 0.35f), 0f),
                    new GradientColorKey(new Color(1f, 0.32f, 0.08f), 0.45f),
                    new GradientColorKey(new Color(0.22f, 0.18f, 0.16f), 1f)
                },
                new[] {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.65f, 0.5f),
                    new GradientAlphaKey(0f, 1f)
                }
            );
            colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

            var renderer = psGo.GetComponent<ParticleSystemRenderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            _ownedSparkMat = new Material(shader) { name = "WreckageSparkMat" };
            _ownedSparkMat.SetFloat("_Surface", 1f);
            _ownedSparkMat.SetFloat("_Blend", 2f);
            _ownedSparkMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            _ownedSparkMat.SetFloat("_DstBlend", (float)BlendMode.One);
            _ownedSparkMat.SetFloat("_ZWrite", 0f);
            _ownedSparkMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _ownedSparkMat.renderQueue = (int)RenderQueue.Transparent;
            _ownedSparkMat.SetColor("_BaseColor", Color.white);
            renderer.sharedMaterial = _ownedSparkMat;

            ps.Play();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _age += dt;

            // Very gentle space drag so wreckage decelerates subtly rather than rocketing to infinity
            _velocity *= Mathf.Exp(-0.08f * dt);
            transform.position += _velocity * dt;
            transform.Rotate(_angularVelocityDeg * dt, Space.World);

            if (_pendingSecondaryCookOff && _age >= _secondaryCookOffDelay)
            {
                _pendingSecondaryCookOff = false;
                OnWreckageBlastVfx?.Invoke(transform.position, _secondaryCookOffRadius);
                // Secondary cook-off kicks the tumbling spin slightly
                _angularVelocityDeg += UnityEngine.Random.onUnitSphere * 18f;
            }

            float fadeStart = _lifetime - _fadeDuration;
            if (_age >= fadeStart)
            {
                float t = Mathf.Clamp01((_age - fadeStart) / Mathf.Max(0.1f, _fadeDuration));
                float scaleFactor = Mathf.SmoothStep(1f, 0.01f, t * t);
                transform.localScale = _initialScale * scaleFactor;
            }

            if (_age >= _lifetime)
            {
                Destroy(gameObject);
            }
        }

        private void OnDestroy()
        {
            if (_ownedMesh != null) Destroy(_ownedMesh);
            if (_ownedSparkMat != null) Destroy(_ownedSparkMat);
        }
    }
}
