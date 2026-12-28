using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VoxelStarship.Core;

namespace VoxelStarship.Combat
{
    [RequireComponent(typeof(CombatUnit))]
    public class UnitVisualFeedback : MonoBehaviour
    {
        [Header("Ring Colors")]
        [SerializeField] private Color selectedColor = new Color(0.20f, 0.95f, 0.65f, 0.92f);
        [SerializeField] private Color allyIdleColor = new Color(0.25f, 0.65f, 1f, 0.25f);
        [SerializeField] private Color enemyColor = new Color(1f, 0.25f, 0.25f, 0.45f);
        [SerializeField] private Color moveOrderColor = new Color(0.25f, 0.90f, 1f, 0.85f);
        [SerializeField] private Color attackOrderColor = new Color(1f, 0.42f, 0.18f, 0.90f);
        [SerializeField] private Color facingArrowColor = new Color(0.25f, 1f, 0.55f, 0.92f);

        private const int RingSegments = 36;
        private const int RangeRingSegments = 72;
        private const int MaxWeaponRangeRings = 5;

        private CombatUnit _unit;
        private Material _lineMat;

        private LineRenderer _selectionRing;
        private LineRenderer _orderLine;
        private LineRenderer _orderDropLine;
        private LineRenderer _destinationRing;
        private LineRenderer _attackTargetLine;
        private LineRenderer _facingArrowLine;

        // Lazily created deduplicated weapon range rings (at most 1 per weapon archetype)
        private LineRenderer[] _weaponRangeRings;
        private readonly List<(WeaponArchetype archetype, float range)> _cachedArchetypeRanges = new(4);
        private int _cachedTurretCount = -1;

        private void Awake()
        {
            _unit = GetComponent<CombatUnit>();
            _lineMat = new Material(Shader.Find("Sprites/Default"));

            _selectionRing = CreateLine("SelectionRing", 0.14f, loop: true);
            _orderLine = CreateLine("MoveOrderLine", 0.10f, loop: false);
            _orderDropLine = CreateLine("MoveOrderAltitudeDrop", 0.07f, loop: false);
            _destinationRing = CreateLine("MoveOrderWaypoint", 0.10f, loop: true);
            _attackTargetLine = CreateLine("AttackTargetLine", 0.09f, loop: false);
            _facingArrowLine = CreateLine("AttackFacingArrow", 0.12f, loop: false);

            _orderLine.positionCount = 2;
            _orderDropLine.positionCount = 2;
            _attackTargetLine.positionCount = 2;
            _facingArrowLine.positionCount = 5;
            _selectionRing.positionCount = RingSegments;
            _destinationRing.positionCount = RingSegments;

            SetOrderVisualsEnabled(false);
        }

        private void OnDestroy()
        {
            if (_lineMat != null)
            {
                if (Application.isPlaying) Destroy(_lineMat);
                else DestroyImmediate(_lineMat);
            }
        }

        private void LateUpdate()
        {
            if (_unit == null || !_unit.IsAlive)
            {
                _selectionRing.enabled = false;
                SetOrderVisualsEnabled(false);
                SetWeaponRangeRingsEnabled(false);
                return;
            }

            UpdateSelectionRing();
            UpdateMoveOrderVisuals();
            UpdateWeaponRangeRings();
        }

        private void UpdateWeaponRangeRings()
        {
            bool show = RTSFleetController.ShowWeaponRanges && _unit.IsPlayerUnit && _unit.IsSelected;
            if (!show)
            {
                SetWeaponRangeRingsEnabled(false);
                return;
            }

            RefreshCachedWeaponRangesIfNeeded();
            if (_cachedArchetypeRanges.Count == 0)
            {
                SetWeaponRangeRingsEnabled(false);
                return;
            }

            EnsureWeaponRangeRingPool();

            int selCount = Mathf.Max(1, RTSFleetController.SelectedUnitCount);
            // Single ship selected: show up to 1 ring per distinct weapon class (Artillery/Ion/Missile/Flak).
            // Multi-ship selection: show ONLY the ship's outer max-range ring with softened alpha to avoid visual clutter.
            int ringsToShow = selCount == 1 ? _cachedArchetypeRanges.Count : 1;
            float alphaScale = selCount == 1 ? 1f : Mathf.Clamp(1.1f / Mathf.Sqrt(selCount), 0.25f, 0.72f);

            Vector3 center = new Vector3(transform.position.x, transform.position.y - 0.25f, transform.position.z);

            for (int i = 0; i < _weaponRangeRings.Length; i++)
            {
                LineRenderer lr = _weaponRangeRings[i];
                if (i < ringsToShow)
                {
                    var (archetype, range) = _cachedArchetypeRanges[i];
                    Color c = GetArchetypeRangeColor(archetype);
                    c.a *= alphaScale;

                    float width = Mathf.Clamp(range * 0.0045f, 0.14f, 0.55f);
                    lr.enabled = true;
                    lr.startWidth = width;
                    lr.endWidth = width;
                    lr.startColor = c;
                    lr.endColor = c;
                    WriteHorizontalCircle(lr, center, range);
                }
                else
                {
                    lr.enabled = false;
                }
            }
        }

        private void RefreshCachedWeaponRangesIfNeeded()
        {
            int count = _unit.TurretControllers.Count;
            if (count == _cachedTurretCount && count > 0) return;
            _cachedTurretCount = count;
            _cachedArchetypeRanges.Clear();

            var maxByArchetype = new Dictionary<WeaponArchetype, float>(4);
            for (int i = 0; i < count; i++)
            {
                TurretController tc = _unit.TurretControllers[i];
                if (tc == null || tc.Weapon == null) continue;

                // Skip unpowered/offline turrets
                var mount = tc.GetComponent<VoxelStarship.Compiler.TurretMount>();
                if (mount != null && mount.PowerEfficiency <= 0.01f) continue;

                WeaponArchetype arch = tc.Weapon.Archetype;
                float r = tc.Weapon.Range;
                if (!maxByArchetype.TryGetValue(arch, out float existing) || r > existing)
                {
                    maxByArchetype[arch] = r;
                }
            }

            foreach (var kvp in maxByArchetype)
            {
                _cachedArchetypeRanges.Add((kvp.Key, kvp.Value));
            }

            // Sort descending by range so index 0 is ALWAYS the ship's longest weapon range
            _cachedArchetypeRanges.Sort((a, b) => b.range.CompareTo(a.range));
        }

        private void EnsureWeaponRangeRingPool()
        {
            if (_weaponRangeRings != null) return;
            _weaponRangeRings = new LineRenderer[MaxWeaponRangeRings];
            for (int i = 0; i < MaxWeaponRangeRings; i++)
            {
                LineRenderer lr = CreateLine($"WeaponRangeRing_{i}", 0.2f, loop: true);
                lr.positionCount = RangeRingSegments;
                lr.enabled = false;
                _weaponRangeRings[i] = lr;
            }
        }

        private void SetWeaponRangeRingsEnabled(bool visible)
        {
            if (_weaponRangeRings == null) return;
            for (int i = 0; i < _weaponRangeRings.Length; i++)
            {
                if (_weaponRangeRings[i] != null) _weaponRangeRings[i].enabled = visible;
            }
        }

        public static Color GetArchetypeRangeColor(WeaponArchetype archetype) => archetype switch
        {
            WeaponArchetype.HeavyArtillery => new Color(0.98f, 0.58f, 0.22f, 0.42f),
            WeaponArchetype.IonEmpCannon => new Color(0.16f, 0.86f, 1.00f, 0.40f),
            WeaponArchetype.MissileTorpedo => new Color(0.96f, 0.36f, 0.36f, 0.38f),
            WeaponArchetype.FlakPointDefense => new Color(0.55f, 0.92f, 0.24f, 0.34f),
            WeaponArchetype.LaserCannon => new Color(0.32f, 0.74f, 1.00f, 0.40f),
            _ => new Color(0.85f, 0.90f, 1.0f, 0.35f)
        };

        private void UpdateSelectionRing()
        {
            _selectionRing.enabled = true;

            float radius = Mathf.Max(2f, _unit.Stats.BoundingRadius * 1.25f);
            Color ringColor = _unit.IsPlayerUnit
                ? (_unit.IsSelected ? selectedColor : allyIdleColor)
                : enemyColor;

            float width = _unit.IsSelected ? 0.18f : 0.09f;
            _selectionRing.startWidth = width;
            _selectionRing.endWidth = width;
            _selectionRing.startColor = ringColor;
            _selectionRing.endColor = ringColor;

            // Keep ring flat in world XZ plane slightly below ship center
            Vector3 center = transform.position + Vector3.down * 0.2f;
            WriteHorizontalCircle(_selectionRing, center, radius);
        }

        private void UpdateMoveOrderVisuals()
        {
            bool hasAttack = _unit.IsPlayerUnit && _unit.IsSelected && _unit.HasActiveAttackOrder;
            bool isDirectAttack = hasAttack && _unit.AttackOrder.Mode == AttackOrderMode.DirectEngage;
            bool isTacticalAttack = hasAttack && _unit.AttackOrder.Mode == AttackOrderMode.TacticalStandoff;
            bool hasMove = _unit.IsPlayerUnit && _unit.IsSelected && _unit.Motor != null && _unit.Motor.HasMoveOrder;

            if (!hasMove && !hasAttack)
            {
                SetOrderVisualsEnabled(false);
                return;
            }

            // Simple Direct Attack: show crisp red focus-fire line straight from ship to enemy (even when stationary!)
            if (isDirectAttack)
            {
                _orderLine.enabled = hasMove;
                _destinationRing.enabled = false;
                _orderDropLine.enabled = false;
                _facingArrowLine.enabled = false;

                if (hasMove)
                {
                    Color approachCol = new Color(1f, 0.32f, 0.18f, 0.55f);
                    _orderLine.startColor = approachCol;
                    _orderLine.endColor = approachCol;
                    _orderLine.SetPosition(0, transform.position);
                    _orderLine.SetPosition(1, _unit.Motor.MoveDestination);
                }

                _attackTargetLine.enabled = true;
                _attackTargetLine.startColor = new Color(1f, 0.25f, 0.20f, 0.85f);
                _attackTargetLine.endColor = new Color(1f, 0.15f, 0.15f, 0.95f);
                _attackTargetLine.SetPosition(0, transform.position);
                _attackTargetLine.SetPosition(1, _unit.AttackOrder.Target.transform.position);
                return;
            }

            // Move order or Tactical Standoff order
            SetOrderVisualsEnabled(hasMove);
            if (!hasMove) return;

            Color lineCol = isTacticalAttack ? attackOrderColor : moveOrderColor;
            Vector3 start = transform.position;
            Vector3 dest = _unit.Motor.MoveDestination;
            Vector3 planeProj = new Vector3(dest.x, 0f, dest.z);

            _orderLine.startColor = lineCol;
            _orderLine.endColor = lineCol;
            _orderLine.SetPosition(0, start);
            _orderLine.SetPosition(1, dest);

            _destinationRing.startColor = lineCol;
            _destinationRing.endColor = lineCol;
            WriteHorizontalCircle(_destinationRing, dest, isTacticalAttack ? 1.8f : 1.35f);

            // Show vertical stem when destination is above or below Y=0 tactical plane
            bool hasAltitude = Mathf.Abs(dest.y) > 0.35f;
            _orderDropLine.enabled = hasAltitude;
            if (hasAltitude)
            {
                Color stemCol = new Color(lineCol.r, lineCol.g, lineCol.b, 0.45f);
                _orderDropLine.startColor = stemCol;
                _orderDropLine.endColor = stemCol;
                _orderDropLine.SetPosition(0, dest);
                _orderDropLine.SetPosition(1, planeProj);
            }

            // Show target lock line & facing arrow for active tactical standoff attack orders
            _attackTargetLine.enabled = isTacticalAttack;
            _facingArrowLine.enabled = isTacticalAttack;
            if (isTacticalAttack)
            {
                Vector3 enemyPos = _unit.AttackOrder.Target.transform.position;
                _attackTargetLine.startColor = new Color(1f, 0.25f, 0.20f, 0.85f);
                _attackTargetLine.endColor = new Color(1f, 0.15f, 0.15f, 0.95f);
                _attackTargetLine.SetPosition(0, dest);
                _attackTargetLine.SetPosition(1, enemyPos);

                Vector3 facing = _unit.Motor.HasFormationHeading ? _unit.Motor.FormationHeading.normalized : transform.forward;
                Vector3 right = Vector3.Cross(Vector3.up, facing).normalized;
                float arrowLen = Mathf.Max(2.5f, _unit.Stats.BoundingRadius * 0.95f);
                Vector3 tip = dest + facing * arrowLen;
                Vector3 leftWing = tip - facing * (arrowLen * 0.35f) - right * (arrowLen * 0.30f);
                Vector3 rightWing = tip - facing * (arrowLen * 0.35f) + right * (arrowLen * 0.30f);

                _facingArrowLine.startColor = facingArrowColor;
                _facingArrowLine.endColor = facingArrowColor;
                _facingArrowLine.SetPosition(0, dest);
                _facingArrowLine.SetPosition(1, tip);
                _facingArrowLine.SetPosition(2, leftWing);
                _facingArrowLine.SetPosition(3, tip);
                _facingArrowLine.SetPosition(4, rightWing);
            }
        }

        private void SetOrderVisualsEnabled(bool visible)
        {
            if (_orderLine != null) _orderLine.enabled = visible;
            if (_orderDropLine != null) _orderDropLine.enabled = visible;
            if (_destinationRing != null) _destinationRing.enabled = visible;
            if (_attackTargetLine != null) _attackTargetLine.enabled = visible;
            if (_facingArrowLine != null) _facingArrowLine.enabled = visible;
        }

        private static void WriteHorizontalCircle(LineRenderer lr, Vector3 center, float radius)
        {
            int segs = lr.positionCount;
            float step = (Mathf.PI * 2f) / segs;
            for (int i = 0; i < segs; i++)
            {
                float a = i * step;
                lr.SetPosition(i, center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
        }

        private LineRenderer CreateLine(string objName, float width, bool loop)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = _lineMat;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.loop = loop;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }
    }
}