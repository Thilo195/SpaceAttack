using System;
using UnityEngine;

namespace VoxelStarship.Compiler
{
    public enum VolatileClusterType
    {
        Reactor,
        AmmoDepot
    }

    [RequireComponent(typeof(BoxCollider))]
    public class CriticalComponentHitbox : MonoBehaviour
    {
        [Header("Cluster Identity")]
        public VolatileClusterType ClusterType;
        public int BlockCount;

        [Header("Health & Explosion")]
        public float MaxHP = 150f;
        public float CurrentHP = 150f;
        public float ExplosionHullDamage = 250f;
        public float ChainReactionDamage = 180f;
        public float ExplosionRadius = 4f;

        [Header("Runtime State")]
        [SerializeField] private bool isDestroyed;

        private ShipStats _ownerShip;
        private BoxCollider _boxCollider;

        public bool IsDestroyed => isDestroyed;
        public ShipStats OwnerShip => _ownerShip;

        public event Action<CriticalComponentHitbox> OnClusterDetonated;

        public void Initialize(
            ShipStats owner,
            VolatileClusterType type,
            int blockCount,
            float maxHp,
            float explosionHullDamage,
            float chainDamage,
            float explosionRadius,
            Vector3 localSize)
        {
            _ownerShip = owner;
            ClusterType = type;
            BlockCount = blockCount;
            MaxHP = Mathf.Max(1f, maxHp);
            CurrentHP = MaxHP;
            ExplosionHullDamage = explosionHullDamage;
            ChainReactionDamage = chainDamage;
            ExplosionRadius = explosionRadius;
            isDestroyed = false;

            _boxCollider = GetComponent<BoxCollider>();
            _boxCollider.size = localSize;
            _boxCollider.center = Vector3.zero;
            // Trigger collider so it never blocks ship physics, while internal penetration raycasts hit it with QueryTriggerInteraction.Collide
            _boxCollider.isTrigger = true;
        }

        public void ApplyInternalDamage(float damage)
        {
            if (isDestroyed || damage <= 0f) return;

            CurrentHP = Mathf.Max(0f, CurrentHP - damage);
            if (CurrentHP <= 0f)
            {
                Detonate();
            }
        }

        public void Detonate()
        {
            if (isDestroyed) return;
            isDestroyed = true;
            CurrentHP = 0f;

            Debug.Log($"[CriticalHitbox] {ClusterType} cluster on '{(_ownerShip != null ? _ownerShip.ShipName : "Unknown")}' DETONATED! ({ExplosionHullDamage:0} hull dmg, radius {ExplosionRadius:0.0}m)");

            OnClusterDetonated?.Invoke(this);

            if (_ownerShip != null)
            {
                _ownerShip.ApplyHullDamage(ExplosionHullDamage);

                // Apply notable physical collateral AoE blast to surrounding hull/systems on the ship!
                var voxelGrid = _ownerShip.GetComponent<ShipVoxelDamageGrid>();
                if (voxelGrid != null)
                {
                    float collateralDmg = ClusterType == VolatileClusterType.Reactor
                        ? 950f * Mathf.Max(1f, Mathf.Pow(BlockCount, 0.42f))
                        : 380f * Mathf.Max(1f, Mathf.Sqrt(BlockCount));
                    voxelGrid.ApplyInternalBlast(transform.position, ExplosionRadius, collateralDmg, _ownerShip);
                }
            }

            // Chain reaction check against neighboring volatile clusters on the same ship
            Collider[] nearby = Physics.OverlapSphere(
                transform.position,
                ExplosionRadius,
                ~0,
                QueryTriggerInteraction.Collide
            );

            for (int i = 0; i < nearby.Length; i++)
            {
                if (nearby[i] == _boxCollider) continue;

                var neighbor = nearby[i].GetComponent<CriticalComponentHitbox>();
                if (neighbor != null && !neighbor.IsDestroyed && neighbor.OwnerShip == _ownerShip)
                {
                    float dist = Vector3.Distance(transform.position, neighbor.transform.position);
                    float falloff = Mathf.Clamp01(1f - (dist / Mathf.Max(0.1f, ExplosionRadius)));
                    float dmg = ChainReactionDamage * Mathf.Lerp(0.4f, 1f, falloff);
                    neighbor.ApplyInternalDamage(dmg);
                }
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = ClusterType == VolatileClusterType.Reactor
                ? new Color(1f, 0.45f, 0.05f, 0.45f)
                : new Color(1f, 0.15f, 0.25f, 0.45f);

            Matrix4x4 prev = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            var bc = GetComponent<BoxCollider>();
            if (bc != null)
            {
                Gizmos.DrawCube(bc.center, bc.size);
                Gizmos.DrawWireCube(bc.center, bc.size);
            }
            Gizmos.matrix = prev;

            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.2f);
            Gizmos.DrawWireSphere(transform.position, ExplosionRadius);
        }
    }
}