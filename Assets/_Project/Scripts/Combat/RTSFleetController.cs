using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using VoxelStarship.UI;

namespace VoxelStarship.Combat
{

    public enum FleetFormation
    {
        Line = 0,
        Spearhead = 1,
        Box = 2
    }
    public class RTSFleetController : MonoBehaviour
    {
        [SerializeField] private FleetFormation activeFormation = FleetFormation.Spearhead;
        public FleetFormation ActiveFormation => activeFormation;

        public void SetFormation(FleetFormation formation) => activeFormation = formation;
        public void CycleFormation() => activeFormation = (FleetFormation)(((int)activeFormation + 1) % 3);
        [Header("References")]
        [SerializeField] private Camera rtsCamera;
        [SerializeField] private RTSCameraController cameraController;

        [Header("Selection Settings")]
        [SerializeField] private float marqueeDragThresholdPx = 8f;
        [SerializeField] private float screenClickFallbackRadiusPx = 28f;

        [Header("3D Move Order Settings")]
        [SerializeField] private float altitudeDragSensitivity = 0.25f;
        [SerializeField] private float minAltitudeY = -60f;
        [SerializeField] private float maxAltitudeY = 60f;
        [SerializeField] private float formationSpacingMultiplier = 2.6f;

        private readonly List<CombatUnit> _selectedUnits = new();
        private readonly Dictionary<int, List<CombatUnit>> _controlGroups = new();

        // Marquee drag state
        private bool _isLeftMouseDown;
        private Vector2 _leftDownScreenPos;
        private bool _isMarqueeDragging;

        // 3D Altitude Move Order drag state (Shift + Right-Drag)
        private bool _isAltitudeDragging;
        private Vector3 _altitudeBasePlanePos;
        private float _altitudeAnchorMouseY;
        private float _currentAltitudeY;

        // Interactive 3D Tactical Attack Order drag state (RMB Hold/Drag on Enemy)
        private bool _isAttackDragging;
        private bool _attackHasDragged;
        private CombatUnit _attackTarget;
        private Vector2 _attackDragStartScreenPos;
        private Vector3 _attackHorizontalOffset;
        private float _attackVerticalOffset;
        private float _attackFacingOffsetDeg;
        private bool _wasShiftHeldInAttackDrag;
        private float _attackShiftAnchorMouseY;
        private float _attackShiftBaseVerticalOffset;

        // Double-tap control group focus tracking
        private int _lastGroupPressed = -1;
        private float _lastGroupPressTime;

        // Live 3D Altitude Preview Line & Ring
        private Material _previewMat;
        private LineRenderer _altPillarLine;
        private LineRenderer _altTopRing;
        private LineRenderer _altBaseRing;

        // Live 3D Tactical Attack Preview Visuals
        private LineRenderer _attackVectorLine;
        private LineRenderer _attackRangeRing;
        private LineRenderer _attackElevStem;
        private readonly List<LineRenderer> _attackGhostArrows = new();

        public IReadOnlyList<CombatUnit> SelectedUnits => _selectedUnits;
        public bool IsMarqueeActive => _isMarqueeDragging;
        public Rect MarqueeScreenRect { get; private set; }
        public static bool ShowWeaponRanges { get; set; }
        public static int SelectedUnitCount { get; private set; }

        public bool IsAttackDragging => _isAttackDragging && _attackTarget != null && _attackTarget.IsAlive;
        public CombatUnit AttackDragTarget => _attackTarget;
        public float AttackDragDistance => new Vector3(_attackHorizontalOffset.x, _attackVerticalOffset, _attackHorizontalOffset.z).magnitude;
        public float AttackDragVerticalOffset => _attackVerticalOffset;
        public float AttackDragFacingOffsetDeg => _attackFacingOffsetDeg;
        public float AttackDragRelativeBearingDeg
        {
            get
            {
                if (_attackTarget == null) return 0f;
                Quaternion enemyRot = _attackTarget.Motor != null ? _attackTarget.Motor.HeadingRotation : _attackTarget.transform.rotation;
                Vector3 localOff = Quaternion.Inverse(enemyRot) * _attackHorizontalOffset;
                return Mathf.Atan2(localOff.x, localOff.z) * Mathf.Rad2Deg;
            }
        }

        private void Awake()
        {
            if (rtsCamera == null) rtsCamera = Camera.main;
            if (cameraController == null) cameraController = FindAnyObjectByType<RTSCameraController>();

            for (int i = 1; i <= 9; i++) _controlGroups[i] = new List<CombatUnit>();
            BuildAltitudePreviewVisuals();
        }

        private void OnDestroy()
        {
            if (_previewMat != null) Destroy(_previewMat);
        }

        private void Update()
        {
            PruneDeadSelections();
            SelectedUnitCount = _selectedUnits.Count;

            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (mouse == null || keyboard == null || rtsCamera == null) return;

            HandleControlGroupsAndHotkeys(keyboard);

            Vector2 mousePos = mouse.position.ReadValue();
            bool overUI = (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
              || CombatHUD.IsPointerOverUI(mousePos)
              || SkirmishHUD.IsPointerOverUI(mousePos);

            HandleSelectionInput(mouse, keyboard, mousePos, overUI);
            HandleMoveOrderInput(mouse, keyboard, mousePos, overUI);
        }

        private void HandleSelectionInput(Mouse mouse, Keyboard keyboard, Vector2 mousePos, bool overUI)
        {
            bool altHeld = keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed;
            bool shiftHeld = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;

            if (keyboard.vKey.wasPressedThisFrame)
            {
                CycleFormation();
            }

            if (mouse.leftButton.wasPressedThisFrame && !overUI && !altHeld)
            {
                _isLeftMouseDown = true;
                _leftDownScreenPos = mousePos;
                _isMarqueeDragging = false;
            }

            if (_isLeftMouseDown && mouse.leftButton.isPressed)
            {
                if (!_isMarqueeDragging && Vector2.Distance(_leftDownScreenPos, mousePos) >= marqueeDragThresholdPx)
                {
                    _isMarqueeDragging = true;
                }

                if (_isMarqueeDragging)
                {
                    MarqueeScreenRect = BuildScreenRect(_leftDownScreenPos, mousePos);
                }
            }

            if (_isLeftMouseDown && mouse.leftButton.wasReleasedThisFrame)
            {
                if (_isMarqueeDragging)
                {
                    SelectUnitsInMarquee(MarqueeScreenRect, shiftHeld);
                }
                else if (!overUI)
                {
                    SelectUnitAtPoint(mousePos, shiftHeld);
                }

                _isLeftMouseDown = false;
                _isMarqueeDragging = false;
            }
        }

        private void HandleMoveOrderInput(Mouse mouse, Keyboard keyboard, Vector2 mousePos, bool overUI)
        {
            bool shiftHeld = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;

            if (mouse.rightButton.wasPressedThisFrame && !overUI && _selectedUnits.Count > 0)
            {
                // Right-click (tap or hold-drag) on an enemy ship -> Interactive Tactical Attack Positioning
                if (!shiftHeld && TryFindEnemyUnderCursor(mousePos, out CombatUnit enemyTarget))
                {
                    BeginAttackDrag(enemyTarget, mousePos);
                    return;
                }

                if (TryRaycastTacticalPlane(mousePos, 0f, out Vector3 planePoint))
                {
                    if (shiftHeld)
                    {
                        _isAltitudeDragging = true;
                        _altitudeBasePlanePos = planePoint;
                        _altitudeAnchorMouseY = mousePos.y;
                        _currentAltitudeY = 0f;
                        UpdateAltitudePreview(true);
                    }
                    else
                    {
                        IssueFormationMoveOrder(planePoint);
                    }
                }
            }

            if (_isAttackDragging)
            {
                UpdateAttackDrag(mouse, keyboard, mousePos, shiftHeld);
                return;
            }

            if (_isAltitudeDragging)
            {
                if (mouse.rightButton.isPressed)
                {
                    float deltaY = (mousePos.y - _altitudeAnchorMouseY) * altitudeDragSensitivity;
                    _currentAltitudeY = Mathf.Clamp(deltaY, minAltitudeY, maxAltitudeY);
                    UpdateAltitudePreview(true);
                }
                else
                {
                    Vector3 final3DDest = new Vector3(_altitudeBasePlanePos.x, _currentAltitudeY, _altitudeBasePlanePos.z);
                    IssueFormationMoveOrder(final3DDest);
                    _isAltitudeDragging = false;
                    UpdateAltitudePreview(false);
                }
            }
        }

        private void BeginAttackDrag(CombatUnit enemyTarget, Vector2 mousePos)
        {
            _isAttackDragging = true;
            _attackHasDragged = false;
            _attackTarget = enemyTarget;
            _attackDragStartScreenPos = mousePos;
            _attackFacingOffsetDeg = 0f;
            _wasShiftHeldInAttackDrag = false;

            // Default standoff along the current bearing from enemy toward our selected fleet
            TryGetSelectionCenter(out Vector3 fleetCenter);
            Vector3 fromEnemy = fleetCenter - enemyTarget.transform.position;
            Vector3 flatDir = Vector3.ProjectOnPlane(fromEnemy, Vector3.up);
            if (flatDir.sqrMagnitude < 0.01f) flatDir = -enemyTarget.transform.forward;
            flatDir.Normalize();

            float avgRange = 0f;
            for (int i = 0; i < _selectedUnits.Count; i++)
                avgRange += Mathf.Max(20f, _selectedUnits[i].PreferredCombatRange);
            avgRange = _selectedUnits.Count > 0 ? avgRange / _selectedUnits.Count : 45f;

            _attackHorizontalOffset = flatDir * avgRange;
            _attackVerticalOffset = 0f;
            // Don't show the orbital standoff preview until the player actually drags/rotates;
            // a quick RMB tap commits a Simple Direct Attack (turn & fire in place).
            UpdateAttackPreview(false);
        }

        private void UpdateAttackDrag(Mouse mouse, Keyboard keyboard, Vector2 mousePos, bool shiftHeld)
        {
            if (_attackTarget == null || !_attackTarget.IsAlive || _selectedUnits.Count == 0)
            {
                CancelAttackDrag();
                return;
            }

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                CancelAttackDrag();
                return;
            }

            if (mouse.rightButton.isPressed)
            {
                if (!_attackHasDragged && Vector2.Distance(_attackDragStartScreenPos, mousePos) >= 10f)
                {
                    _attackHasDragged = true;
                }

                // Rotate ship's 360-degree firing/broadside angle with Scroll Wheel or Q/E
                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    _attackFacingOffsetDeg = Mathf.Repeat(_attackFacingOffsetDeg + Mathf.Sign(scrollY) * 15f, 360f);
                    _attackHasDragged = true;
                }
                if (keyboard.qKey.isPressed)
                {
                    _attackFacingOffsetDeg = Mathf.Repeat(_attackFacingOffsetDeg - 135f * Time.deltaTime, 360f);
                    _attackHasDragged = true;
                }
                if (keyboard.eKey.isPressed)
                {
                    _attackFacingOffsetDeg = Mathf.Repeat(_attackFacingOffsetDeg + 135f * Time.deltaTime, 360f);
                    _attackHasDragged = true;
                }

                Vector3 enemyPos = _attackTarget.transform.position;

                if (shiftHeld)
                {
                    // Shift + Drag pulls the attack line vertically above or below the enemy ship (3D top/bottom attack!)
                    if (!_wasShiftHeldInAttackDrag)
                    {
                        _wasShiftHeldInAttackDrag = true;
                        _attackShiftAnchorMouseY = mousePos.y;
                        _attackShiftBaseVerticalOffset = _attackVerticalOffset;
                    }
                    float deltaY = (mousePos.y - _attackShiftAnchorMouseY) * altitudeDragSensitivity * 1.4f;
                    _attackVerticalOffset = Mathf.Clamp(_attackShiftBaseVerticalOffset + deltaY, -90f, 90f);
                    _attackHasDragged = true;
                }
                else
                {
                    _wasShiftHeldInAttackDrag = false;
                    if (_attackHasDragged && TryRaycastTacticalPlane(mousePos, enemyPos.y + _attackVerticalOffset, out Vector3 planeHit))
                    {
                        Vector3 rawXZ = new Vector3(planeHit.x - enemyPos.x, 0f, planeHit.z - enemyPos.z);
                        float maxDist = 220f;
                        float minDist = Mathf.Abs(_attackVerticalOffset) > 10f ? 0f : 10f; // Allow directly overhead if elevated!
                        float dist = rawXZ.magnitude;
                        if (dist > maxDist)
                            rawXZ = rawXZ.normalized * maxDist;
                        else if (dist < minDist && dist > 0.001f)
                            rawXZ = rawXZ.normalized * minDist;

                        _attackHorizontalOffset = rawXZ;
                    }
                }

                UpdateAttackPreview(_attackHasDragged);
            }
            else
            {
                if (_attackHasDragged)
                {
                    // RMB Drag / Rotate -> Tactical Standoff (lock distance, relative orbit angle & 360-deg facing)
                    CommitTacticalAttackOrder();
                }
                else
                {
                    // Quick RMB Click -> Simple Direct Attack (turn front & guns to enemy, stay in place if in range)
                    CommitDirectAttackOrder();
                }
                _isAttackDragging = false;
                UpdateAttackPreview(false);
            }
        }

        private void CommitDirectAttackOrder()
        {
            if (_attackTarget == null || !_attackTarget.IsAlive || _selectedUnits.Count == 0)
                return;

            for (int i = 0; i < _selectedUnits.Count; i++)
            {
                _selectedUnits[i].IssueAttackTargetOrder(_attackTarget);
            }
        }

        private void CancelAttackDrag()
        {
            _isAttackDragging = false;
            _attackTarget = null;
            UpdateAttackPreview(false);
        }

        private void CommitTacticalAttackOrder()
        {
            if (_attackTarget == null || !_attackTarget.IsAlive || _selectedUnits.Count == 0)
                return;

            Quaternion enemyRot = _attackTarget.Motor != null ? _attackTarget.Motor.HeadingRotation : _attackTarget.transform.rotation;
            Quaternion invEnemyRot = Quaternion.Inverse(enemyRot);

            Vector3 worldOffset = new Vector3(_attackHorizontalOffset.x, _attackVerticalOffset, _attackHorizontalOffset.z);
            Vector3 targetLocalOffset = invEnemyRot * worldOffset;

            int count = _selectedUnits.Count;
            if (count == 1)
            {
                _selectedUnits[0].IssueTacticalAttackOrder(_attackTarget, targetLocalOffset, _attackFacingOffsetDeg, Vector3.zero);
                return;
            }

            // Multi-ship tactical attack: fan ships into a formation line perpendicular to the attack vector
            Vector3 attackAxisFlat = Vector3.ProjectOnPlane(worldOffset, Vector3.up);
            if (attackAxisFlat.sqrMagnitude < 0.01f) attackAxisFlat = Vector3.ProjectOnPlane(enemyRot * Vector3.forward, Vector3.up);
            if (attackAxisFlat.sqrMagnitude < 0.01f) attackAxisFlat = Vector3.forward;
            Vector3 lateralRight = Vector3.Cross(Vector3.up, attackAxisFlat.normalized).normalized;

            float maxRadius = 2.5f;
            for (int i = 0; i < count; i++)
            {
                if (_selectedUnits[i].Stats != null)
                    maxRadius = Mathf.Max(maxRadius, _selectedUnits[i].Stats.BoundingRadius);
            }
            float spacing = Mathf.Max(9f, maxRadius * formationSpacingMultiplier);

            for (int i = 0; i < count; i++)
            {
                float xOff = (i - (count - 1) * 0.5f) * spacing;
                Vector3 worldSlotOffset = lateralRight * xOff;
                Vector3 localSlotOffset = invEnemyRot * worldSlotOffset;
                _selectedUnits[i].IssueTacticalAttackOrder(_attackTarget, targetLocalOffset, _attackFacingOffsetDeg, localSlotOffset);
            }
        }

        private bool TryFindEnemyUnderCursor(Vector2 screenPos, out CombatUnit enemy)
        {
            enemy = null;
            Ray ray = rtsCamera.ScreenPointToRay(screenPos);

            if (Physics.Raycast(ray, out RaycastHit hit, 1200f, ~0, QueryTriggerInteraction.Ignore))
            {
                CombatUnit candidate = hit.collider.GetComponentInParent<CombatUnit>();
                if (candidate != null && !candidate.IsPlayerUnit && candidate.IsAlive)
                {
                    enemy = candidate;
                    return true;
                }
            }

            // Screen-space proximity fallback for smaller enemy vessels
            float bestDist = screenClickFallbackRadiusPx;
            for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
            {
                CombatUnit u = CombatUnit.AllUnits[i];
                if (u.IsPlayerUnit || !u.IsAlive) continue;

                Vector3 sp = rtsCamera.WorldToScreenPoint(u.transform.position);
                if (sp.z < 0f) continue;

                float d = Vector2.Distance(new Vector2(sp.x, sp.y), screenPos);
                if (d < bestDist)
                {
                    bestDist = d;
                    enemy = u;
                }
            }

            return enemy != null;
        }

        private void HandleControlGroupsAndHotkeys(Keyboard keyboard)
        {
            bool assignGroup = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed
                   || keyboard.leftCommandKey.isPressed || keyboard.rightCommandKey.isPressed
                   || keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;

            // Stop / Hold hotkey (H)
            if (keyboard.hKey.wasPressedThisFrame)
            {
                StopSelectedUnits();
            }

            // Weapon Range Circles toggle hotkey (R)
            if (keyboard.rKey.wasPressedThisFrame)
            {
                ShowWeaponRanges = !ShowWeaponRanges;
            }

            Key[] keys =
            {
                Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
                Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9
            };

            for (int i = 0; i < keys.Length; i++)
            {
                if (!keyboard[keys[i]].wasPressedThisFrame) continue;

                int groupNum = i + 1;
                if (assignGroup)
                {
                    AssignControlGroup(groupNum);
                }
                else
                {
                    SelectControlGroup(groupNum);
                    bool doubleTap = _lastGroupPressed == groupNum && (Time.unscaledTime - _lastGroupPressTime) < 0.35f;
                    if (doubleTap && cameraController != null)
                    {
                        cameraController.FocusOnSelection();
                    }
                    _lastGroupPressed = groupNum;
                    _lastGroupPressTime = Time.unscaledTime;
                }
            }
        }

        private void SelectUnitAtPoint(Vector2 screenPos, bool additiveShift)
        {
            CombatUnit hitUnit = null;
            Ray ray = rtsCamera.ScreenPointToRay(screenPos);

            if (Physics.Raycast(ray, out RaycastHit hit, 1000f, ~0, QueryTriggerInteraction.Ignore))
            {
                CombatUnit candidate = hit.collider.GetComponentInParent<CombatUnit>();
                if (candidate != null && candidate.IsPlayerUnit && candidate.IsAlive)
                {
                    hitUnit = candidate;
                }
            }

            // Screen-space proximity fallback (helps select small fighters when zoomed out)
            if (hitUnit == null)
            {
                float bestDist = screenClickFallbackRadiusPx;
                for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
                {
                    CombatUnit u = CombatUnit.AllUnits[i];
                    if (!u.IsPlayerUnit || !u.IsAlive) continue;

                    Vector3 sp = rtsCamera.WorldToScreenPoint(u.transform.position);
                    if (sp.z < 0f) continue;

                    float d = Vector2.Distance(new Vector2(sp.x, sp.y), screenPos);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        hitUnit = u;
                    }
                }
            }

            if (!additiveShift)
            {
                ClearSelection();
                if (hitUnit != null) AddToSelection(hitUnit);
            }
            else if (hitUnit != null)
            {
                if (hitUnit.IsSelected) RemoveFromSelection(hitUnit);
                else AddToSelection(hitUnit);
            }
        }

        private void SelectUnitsInMarquee(Rect screenRect, bool additiveShift)
        {
            if (!additiveShift) ClearSelection();

            for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
            {
                CombatUnit u = CombatUnit.AllUnits[i];
                if (!u.IsPlayerUnit || !u.IsAlive) continue;

                Vector3 sp = rtsCamera.WorldToScreenPoint(u.transform.position);
                if (sp.z < 0f) continue;

                if (screenRect.Contains(new Vector2(sp.x, sp.y)))
                {
                    AddToSelection(u);
                }
            }
        }

        public void IssueFormationMoveOrder(Vector3 targetCenter)
        {
            int count = _selectedUnits.Count;
            if (count == 0) return;

            TryGetSelectionCenter(out Vector3 fleetCenter);
            Vector3 moveDir = targetCenter - fleetCenter;
            moveDir.y = 0f;
            Vector3 forward = moveDir.sqrMagnitude > 0.25f
                ? moveDir.normalized
                : Vector3.ProjectOnPlane(_selectedUnits[0].transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

            if (count == 1)
            {
                _selectedUnits[0].IssueMoveOrder(targetCenter, forward);
                if (_selectedUnits[0].TryGetComponent<StanceAutopilot>(out var ap))
                    ap.NotifyManualMoveOrder();
                return;
            }

            float maxRadius = 2.5f;
            for (int i = 0; i < count; i++)
            {
                if (_selectedUnits[i].Stats != null)
                    maxRadius = Mathf.Max(maxRadius, _selectedUnits[i].Stats.BoundingRadius);

            }
            float spacing = Mathf.Max(8f, maxRadius * formationSpacingMultiplier);

            for (int i = 0; i < count; i++)
            {
                float xOffset = 0f;
                float zOffset = 0f;

                switch (activeFormation)
                {
                    case FleetFormation.Line:
                        // Side-by-side firing wall facing forward
                        xOffset = (i - (count - 1) * 0.5f) * spacing;
                        zOffset = 0f;
                        break;

                    case FleetFormation.Spearhead:
                        // V-wedge: index 0 at the tip, alternating right/left wings trailing back
                        if (i == 0)
                        {
                            xOffset = 0f;
                            zOffset = 0f;
                        }
                        else
                        {
                            int rank = (i + 1) / 2;
                            float side = (i % 2 == 1) ? 1f : -1f;
                            xOffset = side * rank * spacing * 0.85f;
                            zOffset = -rank * spacing * 0.80f;
                        }
                        break;

                    case FleetFormation.Box:
                        int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
                        int rows = Mathf.CeilToInt(count / (float)cols);
                        int col = i % cols;
                        int row = i / cols;
                        xOffset = (col - (cols - 1) * 0.5f) * spacing;
                        zOffset = -(row - (rows - 1) * 0.5f) * spacing;
                        break;
                }

                Vector3 slotPos = targetCenter + right * xOffset + forward * zOffset;
                _selectedUnits[i].IssueMoveOrder(slotPos, forward);
                if (_selectedUnits[i].TryGetComponent<StanceAutopilot>(out var ap))
                    ap.NotifyManualMoveOrder();
            }
        }

        public void SetSelectedStance(CombatStance stance)
        {
            for (int i = 0; i < _selectedUnits.Count; i++)
            {
                _selectedUnits[i].SetStance(stance);
            }
        }

        public void StopSelectedUnits()
        {
            for (int i = 0; i < _selectedUnits.Count; i++)
            {
                _selectedUnits[i].StopMovement();
            }
        }

        public void AssignControlGroup(int groupNumber)
        {
            if (!_controlGroups.TryGetValue(groupNumber, out List<CombatUnit> list)) return;
            list.Clear();
            list.AddRange(_selectedUnits);
        }

        public void SelectControlGroup(int groupNumber)
        {
            if (!_controlGroups.TryGetValue(groupNumber, out List<CombatUnit> list)) return;
            list.RemoveAll(u => u == null || !u.IsAlive);
            if (list.Count == 0) return;

            ClearSelection();
            for (int i = 0; i < list.Count; i++) AddToSelection(list[i]);
        }

        public int GetControlGroupCount(int groupNumber)
        {
            if (!_controlGroups.TryGetValue(groupNumber, out List<CombatUnit> list)) return 0;
            list.RemoveAll(u => u == null || !u.IsAlive);
            return list.Count;
        }

        public bool TryGetSelectionCenter(out Vector3 center)
        {
            center = Vector3.zero;
            int count = 0;
            for (int i = 0; i < _selectedUnits.Count; i++)
            {
                if (_selectedUnits[i] != null && _selectedUnits[i].IsAlive)
                {
                    center += _selectedUnits[i].transform.position;
                    count++;
                }
            }

            if (count == 0) return false;
            center /= count;
            return true;
        }

        public void ClearSelection()
        {
            for (int i = 0; i < _selectedUnits.Count; i++)
            {
                if (_selectedUnits[i] != null) _selectedUnits[i].SetSelected(false);
            }
            _selectedUnits.Clear();
        }

        public void AddToSelection(CombatUnit unit)
        {
            if (unit == null || !unit.IsAlive || _selectedUnits.Contains(unit)) return;
            _selectedUnits.Add(unit);
            unit.SetSelected(true);
        }

        public void RemoveFromSelection(CombatUnit unit)
        {
            if (unit == null) return;
            if (_selectedUnits.Remove(unit)) unit.SetSelected(false);
        }

        private void PruneDeadSelections()
        {
            for (int i = _selectedUnits.Count - 1; i >= 0; i--)
            {
                if (_selectedUnits[i] == null || !_selectedUnits[i].IsAlive)
                {
                    if (_selectedUnits[i] != null) _selectedUnits[i].SetSelected(false);
                    _selectedUnits.RemoveAt(i);
                }
            }
        }

        private bool TryRaycastTacticalPlane(Vector2 screenPos, float planeY, out Vector3 worldHit)
        {
            Ray ray = rtsCamera.ScreenPointToRay(screenPos);
            Plane tacticalPlane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
            if (tacticalPlane.Raycast(ray, out float enter) && enter > 0f && enter < 2000f)
            {
                worldHit = ray.GetPoint(enter);
                return true;
            }
            worldHit = Vector3.zero;
            return false;
        }

        private static Rect BuildScreenRect(Vector2 a, Vector2 b)
        {
            float xMin = Mathf.Min(a.x, b.x);
            float yMin = Mathf.Min(a.y, b.y);
            return new Rect(xMin, yMin, Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
        }

        private void BuildAltitudePreviewVisuals()
        {
            _previewMat = new Material(Shader.Find("Sprites/Default"));

            _altPillarLine = CreatePreviewLine("AltitudePillar", 0.14f, loop: false);
            _altPillarLine.positionCount = 2;

            _altTopRing = CreatePreviewLine("AltitudeTopRing", 0.14f, loop: true);
            _altTopRing.positionCount = 28;

            _altBaseRing = CreatePreviewLine("AltitudeBaseRing", 0.10f, loop: true);
            _altBaseRing.positionCount = 28;

            _attackVectorLine = CreatePreviewLine("AttackVectorLine", 0.18f, loop: false);
            _attackVectorLine.positionCount = 2;

            _attackRangeRing = CreatePreviewLine("AttackRangeRing", 0.10f, loop: true);
            _attackRangeRing.positionCount = 48;

            _attackElevStem = CreatePreviewLine("AttackElevStem", 0.12f, loop: false);
            _attackElevStem.positionCount = 2;

            UpdateAltitudePreview(false);
            UpdateAttackPreview(false);
        }

        private void UpdateAttackPreview(bool visible)
        {
            bool show = visible && _attackTarget != null && _attackTarget.IsAlive && _selectedUnits.Count > 0;
            if (_attackVectorLine != null) _attackVectorLine.enabled = show;
            if (_attackRangeRing != null) _attackRangeRing.enabled = show;
            if (_attackElevStem != null) _attackElevStem.enabled = false;

            for (int i = 0; i < _attackGhostArrows.Count; i++)
            {
                if (_attackGhostArrows[i] != null) _attackGhostArrows[i].enabled = false;
            }

            if (!show) return;

            Vector3 enemyPos = _attackTarget.transform.position;
            Vector3 worldOffset = new Vector3(_attackHorizontalOffset.x, _attackVerticalOffset, _attackHorizontalOffset.z);
            Vector3 anchorPos = enemyPos + worldOffset;
            Vector3 basePlanePos = new Vector3(anchorPos.x, enemyPos.y, anchorPos.z);

            // 1. Glowing attack line from enemy ship to standoff position
            Color attackCol = new Color(1f, 0.32f, 0.18f, 0.95f);
            _attackVectorLine.startColor = new Color(1f, 0.18f, 0.15f, 0.95f);
            _attackVectorLine.endColor = new Color(1f, 0.65f, 0.18f, 0.95f);
            _attackVectorLine.SetPosition(0, enemyPos);
            _attackVectorLine.SetPosition(1, anchorPos);

            // 2. Range circle around enemy at horizontal standoff distance
            float horizDist = _attackHorizontalOffset.magnitude;
            _attackRangeRing.enabled = horizDist > 2f;
            if (horizDist > 2f)
            {
                Color ringCol = new Color(1f, 0.42f, 0.18f, 0.35f);
                _attackRangeRing.startColor = ringCol;
                _attackRangeRing.endColor = ringCol;
                WriteCircle(_attackRangeRing, enemyPos, horizDist);
            }

            // 3. Vertical elevation stem when attacking from above/below
            if (Mathf.Abs(_attackVerticalOffset) > 0.5f)
            {
                _attackElevStem.enabled = true;
                Color stemCol = _attackVerticalOffset > 0f
                    ? new Color(0.25f, 0.95f, 1f, 0.75f)
                    : new Color(1f, 0.6f, 0.2f, 0.75f);
                _attackElevStem.startColor = stemCol;
                _attackElevStem.endColor = stemCol;
                _attackElevStem.SetPosition(0, basePlanePos);
                _attackElevStem.SetPosition(1, anchorPos);
            }

            // 4. Draw 360-degree Ship Orientation Ghost Arrow(s) for every selected ship in formation
            int count = _selectedUnits.Count;
            while (_attackGhostArrows.Count < count)
            {
                var lr = CreatePreviewLine($"AttackGhostArrow_{_attackGhostArrows.Count}", 0.18f, loop: false);
                lr.positionCount = 7;
                _attackGhostArrows.Add(lr);
            }

            Quaternion enemyRot = _attackTarget.Motor != null ? _attackTarget.Motor.HeadingRotation : _attackTarget.transform.rotation;
            Vector3 attackAxisFlat = Vector3.ProjectOnPlane(worldOffset, Vector3.up);
            if (attackAxisFlat.sqrMagnitude < 0.01f) attackAxisFlat = Vector3.ProjectOnPlane(enemyRot * Vector3.forward, Vector3.up);
            if (attackAxisFlat.sqrMagnitude < 0.01f) attackAxisFlat = Vector3.forward;
            Vector3 lateralRight = Vector3.Cross(Vector3.up, attackAxisFlat.normalized).normalized;

            float maxRadius = 2.5f;
            for (int i = 0; i < count; i++)
            {
                if (_selectedUnits[i].Stats != null)
                    maxRadius = Mathf.Max(maxRadius, _selectedUnits[i].Stats.BoundingRadius);
            }
            float spacing = Mathf.Max(9f, maxRadius * formationSpacingMultiplier);

            Color ghostCol = new Color(0.20f, 1.0f, 0.62f, 0.95f);

            for (int i = 0; i < count; i++)
            {
                float xOff = count > 1 ? (i - (count - 1) * 0.5f) * spacing : 0f;
                Vector3 slotPos = anchorPos + lateralRight * xOff;

                Vector3 toEnemyFlat = Vector3.ProjectOnPlane(enemyPos - slotPos, Vector3.up);
                if (toEnemyFlat.sqrMagnitude < 0.01f)
                {
                    toEnemyFlat = Vector3.ProjectOnPlane(enemyRot * Vector3.forward, Vector3.up);
                    if (toEnemyFlat.sqrMagnitude < 0.01f) toEnemyFlat = Vector3.forward;
                }

                Vector3 shipFacing = Quaternion.AngleAxis(_attackFacingOffsetDeg, Vector3.up) * toEnemyFlat.normalized;
                Vector3 shipRight = Vector3.Cross(Vector3.up, shipFacing).normalized;
                float r = _selectedUnits[i].Stats != null ? Mathf.Max(2.8f, _selectedUnits[i].Stats.BoundingRadius * 1.15f) : 3.2f;

                // Ship chevron silhouette pointing cleanly along shipFacing (bow tip + wide wings + stern tail)
                Vector3 bow = slotPos + shipFacing * (r * 1.25f);
                Vector3 portWing = slotPos - shipFacing * (r * 0.45f) - shipRight * (r * 0.72f);
                Vector3 stbdWing = slotPos - shipFacing * (r * 0.45f) + shipRight * (r * 0.72f);
                Vector3 stern = slotPos - shipFacing * (r * 0.85f);

                LineRenderer lr = _attackGhostArrows[i];
                lr.enabled = true;
                lr.startColor = ghostCol;
                lr.endColor = ghostCol;
                lr.SetPosition(0, stern);
                lr.SetPosition(1, bow);
                lr.SetPosition(2, portWing);
                lr.SetPosition(3, stern);
                lr.SetPosition(4, stbdWing);
                lr.SetPosition(5, bow);
                lr.SetPosition(6, slotPos);
            }
        }

        private void UpdateAltitudePreview(bool visible)
        {
            _altPillarLine.enabled = visible;
            _altTopRing.enabled = visible;
            _altBaseRing.enabled = visible;
            if (!visible) return;

            Vector3 basePos = _altitudeBasePlanePos;
            Vector3 topPos = new Vector3(basePos.x, _currentAltitudeY, basePos.z);

            Color pillarCol = _currentAltitudeY >= 0f
                ? new Color(0.25f, 0.95f, 1f, 0.9f)
                : new Color(1f, 0.6f, 0.2f, 0.9f);

            _altPillarLine.startColor = pillarCol;
            _altPillarLine.endColor = pillarCol;
            _altPillarLine.SetPosition(0, basePos);
            _altPillarLine.SetPosition(1, topPos);

            _altTopRing.startColor = pillarCol;
            _altTopRing.endColor = pillarCol;
            WriteCircle(_altTopRing, topPos, 2.2f);

            Color baseCol = new Color(pillarCol.r, pillarCol.g, pillarCol.b, 0.35f);
            _altBaseRing.startColor = baseCol;
            _altBaseRing.endColor = baseCol;
            WriteCircle(_altBaseRing, basePos, 2.2f);
        }

        private static void WriteCircle(LineRenderer lr, Vector3 center, float radius)
        {
            int count = lr.positionCount;
            float step = (Mathf.PI * 2f) / count;
            for (int i = 0; i < count; i++)
            {
                float a = i * step;
                lr.SetPosition(i, center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
        }

        private LineRenderer CreatePreviewLine(string objName, float width, bool loop)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = _previewMat;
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