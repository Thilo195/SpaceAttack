using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using VoxelStarship.Core;
using VoxelStarship.UI;

namespace VoxelStarship.EditorMode
{
    public enum EditorToolMode
    {
        Place,
        Paint,
        Delete,
        Cable,
        Inspect,
        Select
    }

    public struct CopiedBlockEntry
    {
        public BlockDefinitionSO Definition;
        public Vector3Int LocalOffset;
        public Int3 Rotation;
        public Color Color;
        public bool IsMirrored;
    }

    public class ShipEditorController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera editorCamera;
        [SerializeField] private ShipGrid shipGrid;
        [SerializeField] private GhostPreviewController ghostPreview;
        [SerializeField] private ShipValidator shipValidator;
        [SerializeField] private EditorValidationVisualizer validationVisualizer;
        [SerializeField] private PowerOverlayVisualizer powerOverlay;

        [Header("Placement Settings")]
        [SerializeField] private LayerMask placementRaycastMask = ~0;
        [SerializeField] private float maxRaycastDistance = 600f;
        [SerializeField] private Color activeBlockColor = new Color(0.29f, 0.33f, 0.41f, 1f);
        [SerializeField] private CableTier activeCableTier = CableTier.Tier1_Copper;
        [SerializeField] private float rightClickDeleteDragThresholdPx = 6f;
        [SerializeField] private float holdPlaceInitialDelay = 0.22f;
        [SerializeField] private float holdPlaceRepeatInterval = 0.14f;

        [Header("Starter Block")]
        [SerializeField] private bool placeStarterCockpitOnStart = true;

        private int _selectedBlockIndex;
        private BlockDefinitionSO _selectedBlock;
        private Int3 _currentRotation = Int3.Zero;
        private bool _currentMirrored;
        private EditorToolMode _toolMode = EditorToolMode.Place;
        private SymmetryConfig _symmetryConfig;
        private bool _armorXRayActive;
        private Material _armorXRayGhostMat;
        private Coroutine _activeLoadCoroutine;

        public bool IsLoadingBlueprint { get; private set; }
        public float BlueprintLoadProgress { get; private set; }
        public string BlueprintLoadStatus { get; private set; }

        // Current hover state
        private bool _hasTarget;
        private Vector3Int _targetOrigin;
        private bool _isPrimaryValid;
        private readonly List<MirroredPlacement> _currentMirrors = new(7);
        private bool _isMirrorValid;
        private PlacedBlockInstance _hoveredBlock;
        private bool _hasHoveredCell;
        private Vector3Int _hoveredCell;
        private bool _isDraggingCable;
        private Vector3Int _lastDraggedCableCell;
        private bool _isHoldingPlace;
        private float _nextHoldPlaceTime;

        // Satisfactory-style Hologram Lock & 3D Nudge
        private bool _isHologramLocked;
        private Vector3Int _lockedOrigin;

        // Right-click & Middle-click tap vs drag tracking
        private Vector2 _rightMouseDownPos;
        private bool _rightMouseDownValid;
        private Vector2 _middleMouseDownPos;
        private bool _middleMouseDownValid;

        // Multi-Block Selection (Click & 2-Corner Box Select) + Copy/Paste Clipboard
        private readonly HashSet<PlacedBlockInstance> _selectedBlocks = new();
        private readonly List<CopiedBlockEntry> _copiedBlocks = new();
        private Vector3Int _copiedBoundsSize = Vector3Int.one;
        private bool _boxSelectArmed;
        private bool _hasBoxCorner1;
        private Vector3Int _boxCorner1;
        private bool _isPastingClipboard;
        private Int3 _pasteRotation = Int3.Zero;
        private Vector3Int _pasteOrigin;
        private bool _isPasteValid;
        private readonly List<GhostPreviewController.PasteGhostItem> _pastePreviewItems = new(64);
        private static readonly Color SelectionHighlightColor = new Color(0.28f, 0.92f, 1.0f, 1.0f);

        private bool CanLockHologramMode =>
            _toolMode == EditorToolMode.Place
            || (_toolMode == EditorToolMode.Select && _isPastingClipboard && _copiedBlocks.Count > 0);

        private static readonly Vector3Int[] CardinalDirs =
        {
            Vector3Int.right, Vector3Int.left,
            Vector3Int.up, Vector3Int.down,
            Vector3Int.forward, Vector3Int.back
        };

        public EditorCommandHistory History { get; } = new EditorCommandHistory(100);
        public LocalBlueprintRepository Repository { get; private set; }
        public string CurrentLoadedBlueprintId { get; private set; }
        public string CurrentLoadedBlueprintName { get; private set; }

        public BlockDefinitionSO SelectedBlock => _selectedBlock;
        public Int3 CurrentRotation => _currentRotation;
        public EditorToolMode ToolMode => _toolMode;
        public SymmetryMode CurrentSymmetry => _symmetryConfig.XMode;
        public SymmetryMode CurrentSymmetryY => _symmetryConfig.YMode;
        public SymmetryConfig CurrentSymmetryConfig => _symmetryConfig;
        public bool IsArmorXRayActive => _armorXRayActive;
        public Color ActiveBlockColor => activeBlockColor;
        public CableTier ActiveCableTier => activeCableTier;
        public bool IsPowerViewActive => powerOverlay != null && powerOverlay.IsActive;
        public PlacedBlockInstance HoveredBlock => _hoveredBlock;
        public bool HasHoveredCell => _hasHoveredCell;
        public Vector3Int HoveredCell => _hoveredCell;
        public int SelectedBlockCount => _selectedBlocks.Count;
        public int CopiedBlockCount => _copiedBlocks.Count;
        public bool IsBoxSelectArmed => _boxSelectArmed;
        public bool HasBoxCorner1 => _hasBoxCorner1;
        public bool IsPastingClipboard => _isPastingClipboard;
        public bool IsHologramLocked => _isHologramLocked;
        public Vector3Int LockedOrigin => _lockedOrigin;

        private void Awake()
        {
            Repository = new LocalBlueprintRepository();
        }

        private void Start()
        {
            if (Time.timeScale <= 0f) Time.timeScale = 1f;
            if (editorCamera == null) editorCamera = Camera.main;
            if (shipGrid == null) shipGrid = FindAnyObjectByType<ShipGrid>();
            if (ghostPreview == null) ghostPreview = FindAnyObjectByType<GhostPreviewController>();
            if (shipValidator == null) shipValidator = FindAnyObjectByType<ShipValidator>();
            if (validationVisualizer == null) validationVisualizer = FindAnyObjectByType<EditorValidationVisualizer>();
            if (powerOverlay == null)
            {
                powerOverlay = FindAnyObjectByType<PowerOverlayVisualizer>()
                               ?? gameObject.AddComponent<PowerOverlayVisualizer>();
            }

            if (shipGrid == null || shipGrid.Catalog == null || shipGrid.Catalog.AllBlocks.Count == 0)
            {
                Debug.LogError("[ShipEditorController] Assign a BlockCatalogSO with at least one BlockDefinitionSO on ShipGrid.");
                return;
            }

            if (placeStarterCockpitOnStart && shipGrid.BlockCount == 0)
            {
                TryPlaceStarterCockpit();
            }

            SelectBlockByIndex(0);
            validationVisualizer?.UpdateMirrorPlanes(_symmetryConfig);
            if (shipGrid != null) shipGrid.OnGridChanged += HandleGridChangedForArmorXRay;
        }

        private void OnDestroy()
        {
            if (shipGrid != null) shipGrid.OnGridChanged -= HandleGridChangedForArmorXRay;
            if (_armorXRayGhostMat != null) Destroy(_armorXRayGhostMat);
        }

        private void HandleGridChangedForArmorXRay()
        {
            if (_armorXRayActive) ApplyArmorXRayState();
        }

        private void Update()
        {
            if (IsLoadingBlueprint) return;

            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (mouse == null || keyboard == null || _selectedBlock == null) return;

            if (!ShipEditorHUD.IsAnyTextFieldFocused)
            {
                HandleHotkeys(keyboard);
            }

            Vector2 mousePos = mouse.position.ReadValue();
            bool overUI = (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                          || ShipEditorHUD.IsPointerOverUI(mousePos);

            if (overUI)
            {
                _isHoldingPlace = false;
                if (!_isHologramLocked)
                {
                    ghostPreview.Hide();
                    ghostPreview.HidePastePreview();
                }
                ghostPreview.HideInspectOutline();
                validationVisualizer?.HideTurretLOS();
                powerOverlay?.HideHoverCursor();
                return;
            }

            UpdateRaycastTarget(mousePos);
            HandleMouseActions(mouse, keyboard);
        }

        private void HandleHotkeys(Keyboard keyboard)
        {
            bool ctrl = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed
                        || keyboard.leftCommandKey.isPressed || keyboard.rightCommandKey.isPressed;
            bool shift = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;

            // Undo / Redo
            if (ctrl && keyboard.zKey.wasPressedThisFrame)
            {
                if (shift) Redo();
                else Undo();
                return;
            }
            if (ctrl && keyboard.yKey.wasPressedThisFrame)
            {
                Redo();
                return;
            }

            // Copy / Paste Multi-Block Selection (Ctrl+C / Ctrl+V)
            if (ctrl && keyboard.cKey.wasPressedThisFrame && _selectedBlocks.Count > 0)
            {
                CopySelectedBlocks();
                return;
            }
            if (ctrl && keyboard.vKey.wasPressedThisFrame && _copiedBlocks.Count > 0)
            {
                StartPasteClipboard();
                return;
            }

            // Delete Selected Blocks (Delete key)
            if (_toolMode == EditorToolMode.Select && _selectedBlocks.Count > 0 && keyboard.deleteKey.wasPressedThisFrame)
            {
                DeleteSelectedBlocks();
                return;
            }

            // Rotation: R (Y), T (X), G (Z), Shift reverses
            float dir = shift ? -90f : 90f;
            if (keyboard.rKey.wasPressedThisFrame)
            {
                if (_isPastingClipboard) _pasteRotation = GridMath.Rotate90(_pasteRotation, Vector3.up, dir);
                else _currentRotation = GridMath.Rotate90(_currentRotation, Vector3.up, dir);
            }
            if (keyboard.tKey.wasPressedThisFrame)
            {
                if (_isPastingClipboard) _pasteRotation = GridMath.Rotate90(_pasteRotation, Vector3.right, dir);
                else _currentRotation = GridMath.Rotate90(_currentRotation, Vector3.right, dir);
            }
            if (keyboard.gKey.wasPressedThisFrame)
            {
                if (_isPastingClipboard) _pasteRotation = GridMath.Rotate90(_pasteRotation, Vector3.forward, dir);
                else _currentRotation = GridMath.Rotate90(_currentRotation, Vector3.forward, dir);
            }

            // Hologram Lock toggle (L) & Satisfactory-style 3D Nudging when locked (works in BOTH Place and Select->Paste modes!)
            if (CanLockHologramMode && keyboard.lKey.wasPressedThisFrame)
            {
                ToggleHologramLock();
                return;
            }

            if (_isHologramLocked && CanLockHologramMode)
            {
                int step = ctrl ? 2 : 1;
                Vector3Int nudge = Vector3Int.zero;

                Vector3Int camFwd = GetCameraCardinalForward();
                Vector3Int camRight = GetCameraCardinalRight(camFwd);

                if (shift)
                {
                    if (keyboard.upArrowKey.wasPressedThisFrame) nudge += Vector3Int.up * step;
                    if (keyboard.downArrowKey.wasPressedThisFrame) nudge += Vector3Int.down * step;
                }
                else
                {
                    if (keyboard.upArrowKey.wasPressedThisFrame) nudge += camFwd * step;
                    if (keyboard.downArrowKey.wasPressedThisFrame) nudge -= camFwd * step;
                }

                if (keyboard.rightArrowKey.wasPressedThisFrame) nudge += camRight * step;
                if (keyboard.leftArrowKey.wasPressedThisFrame) nudge -= camRight * step;
                if (keyboard.pageUpKey.wasPressedThisFrame) nudge += Vector3Int.up * step;
                if (keyboard.pageDownKey.wasPressedThisFrame) nudge += Vector3Int.down * step;

                if (nudge != Vector3Int.zero)
                {
                    NudgeLockedHologram(nudge);
                }

                if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)
                {
                    if (_toolMode == EditorToolMode.Select && _isPastingClipboard)
                    {
                        if (ExecutePasteClipboard())
                        {
                            _isHologramLocked = false;
                        }
                    }
                    else if (ExecutePlaceAction())
                    {
                        _isHologramLocked = false;
                    }
                    return;
                }
            }

            // Tool Modes
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                if (_isHologramLocked)
                {
                    _isHologramLocked = false;
                    return;
                }
                if (_isPastingClipboard || _hasBoxCorner1 || _boxSelectArmed)
                {
                    _isPastingClipboard = false;
                    _hasBoxCorner1 = false;
                    _boxSelectArmed = false;
                    ghostPreview?.HideSelectionBox();
                    ghostPreview?.HidePastePreview();
                    return;
                }
                ClearSelection();
                SetToolMode(EditorToolMode.Inspect);
                return;
            }
            if (keyboard.bKey.wasPressedThisFrame)
                SetToolMode(_toolMode == EditorToolMode.Select ? EditorToolMode.Place : EditorToolMode.Select);
            if (keyboard.xKey.wasPressedThisFrame)
                SetToolMode(_toolMode == EditorToolMode.Delete ? EditorToolMode.Place : EditorToolMode.Delete);
            if (keyboard.pKey.wasPressedThisFrame)
                SetToolMode(_toolMode == EditorToolMode.Paint ? EditorToolMode.Place : EditorToolMode.Paint);
            if (keyboard.cKey.wasPressedThisFrame)
                SetToolMode(_toolMode == EditorToolMode.Cable ? EditorToolMode.Place : EditorToolMode.Cable);

            // Power / Cable X-Ray View Toggle (V)
            if (keyboard.vKey.wasPressedThisFrame)
                TogglePowerView();

            // Armor Cutaway / Interior X-Ray Toggle (H)
            if (keyboard.hKey.wasPressedThisFrame)
                ToggleArmorXRay();

            // Symmetry Toggle (M for X, Shift+M for Y)
            if (keyboard.mKey.wasPressedThisFrame)
            {
                if (shift) CycleSymmetryYMode();
                else CycleSymmetryMode();
            }

            // Flight Forward Direction Guide (N)
            if (keyboard.nKey.wasPressedThisFrame)
                CycleForwardDirection();

            // Block Selection (1-9, [ / ])
            int count = shipGrid.Catalog.AllBlocks.Count;
            if (keyboard.leftBracketKey.wasPressedThisFrame)
                SelectBlockByIndex((_selectedBlockIndex - 1 + count) % count);
            if (keyboard.rightBracketKey.wasPressedThisFrame)
                SelectBlockByIndex((_selectedBlockIndex + 1) % count);

            Key[] numKeys =
            {
                Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
                Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9
            };
            for (int i = 0; i < numKeys.Length && i < count; i++)
            {
                if (keyboard[numKeys[i]].wasPressedThisFrame)
                {
                    SelectBlockByIndex(i);
                    SetToolMode(EditorToolMode.Place);
                }
            }
        }

        private void UpdateRaycastTarget(Vector2 mouseScreenPos)
        {
            Ray ray = editorCamera.ScreenPointToRay(mouseScreenPos);
            _hoveredBlock = null;
            _hasHoveredCell = false;
            _hasTarget = false;

            if (CanLockHologramMode && _isHologramLocked)
            {
                _targetOrigin = _lockedOrigin;
                _hasTarget = true;
            }
            else if (Physics.Raycast(ray, out RaycastHit hit, maxRaycastDistance, placementRaycastMask, QueryTriggerInteraction.Ignore))
            {
                var blockRef = hit.collider.GetComponentInParent<PlacedBlockColliderRef>();
                if (blockRef != null && blockRef.Instance != null)
                {
                    _hoveredBlock = blockRef.Instance;

                    Vector3 insidePoint = hit.point - hit.normal * (shipGrid.GridScale * 0.05f);
                    Vector3Int hitCell = _hoveredBlock.FindClosestOccupiedCell(insidePoint, shipGrid.GridScale);
                    _hoveredCell = hitCell;
                    _hasHoveredCell = true;

                    Vector3Int cardinalNormal = GridMath.ToCardinalNormal(hit.normal);
                    bool hitAngledSlopeFace = _hoveredBlock.Definition != null
                                              && _hoveredBlock.Definition.Category == BlockCategory.Slope
                                              && !ShipGrid.IsNonMassiveSlope(_selectedBlock)
                                              && Mathf.Max(Mathf.Abs(hit.normal.x), Mathf.Abs(hit.normal.y), Mathf.Abs(hit.normal.z)) < 0.92f;
                    Vector3Int adjacentCell = hitAngledSlopeFace ? hitCell : (hitCell + cardinalNormal);

                    _targetOrigin = GridMath.CalculateFlushOrigin(
                        adjacentCell,
                        cardinalNormal,
                        _selectedBlock.Dimensions,
                        _currentRotation,
                        _selectedBlock.FootprintShape
                    );
                    _hasTarget = true;
                }
            }

            if (!_hasTarget)
            {
                Plane originPlane = new Plane(Vector3.up, new Vector3(0f, -0.5f * shipGrid.GridScale, 0f));
                if (originPlane.Raycast(ray, out float enter) && enter <= maxRaycastDistance)
                {
                    Vector3 hitPoint = ray.GetPoint(enter);
                    Vector3Int gridCell = GridMath.WorldToGrid(new Vector3(hitPoint.x, 0f, hitPoint.z), shipGrid.GridScale);

                    _targetOrigin = GridMath.CalculateFlushOrigin(
                        gridCell,
                        Vector3Int.up,
                        _selectedBlock.Dimensions,
                        _currentRotation,
                        _selectedBlock.FootprintShape
                    );
                    _hasTarget = true;
                }
            }

            // Update Turret LOS Visualizer when hovering a Weapon or placing a Weapon
            UpdateTurretLosVisual();

            // Update Cable Hover Cursor when in Cable routing mode, or Inspect Highlight when empty-handed
            if (_toolMode == EditorToolMode.Cable && _hasHoveredCell && shipGrid.CanHaveCableAt(_hoveredCell))
            {
                List<Vector3Int> mirrorCells = SymmetryHelper.GetAllMirroredCells(_hoveredCell, _symmetryConfig);
                bool hasMirror = mirrorCells.Count > 0 && shipGrid.CanHaveCableAt(mirrorCells[0]);
                Vector3Int mirrorCell = hasMirror ? mirrorCells[0] : _hoveredCell;
                Color cursorTint = activeCableTier == CableTier.None
                    ? new Color(1f, 0.25f, 0.22f, 1f)
                    : CableTierInfo.GetColor(activeCableTier);
                powerOverlay?.ShowHoverCursor(_hoveredCell, hasMirror, mirrorCell, cursorTint);
            }
            else
            {
                powerOverlay?.HideHoverCursor();
            }

            if (_toolMode == EditorToolMode.Inspect && _hoveredBlock != null)
            {
                ghostPreview.ShowInspectOutline(_hoveredBlock.Data.Position, _hoveredBlock.Definition.Dimensions, _hoveredBlock.Data.Rotation, shipGrid.GridScale);
            }
            else
            {
                ghostPreview.HideInspectOutline();
            }

            if (_toolMode == EditorToolMode.Select)
            {
                ghostPreview.Hide();
                UpdateSelectAndPastePreview();
                return;
            }
            else
            {
                ghostPreview.HideSelectionBox();
                ghostPreview.HidePastePreview();
            }

            if (_toolMode != EditorToolMode.Place || !_hasTarget)
            {
                ghostPreview.Hide();
                _isPrimaryValid = false;
                _isMirrorValid = false;
                _currentMirrors.Clear();
                return;
            }

            _isPrimaryValid = shipGrid.CanPlace(_selectedBlock, _targetOrigin, _currentRotation);
            _currentMirrors.Clear();
            _currentMirrors.AddRange(SymmetryHelper.ComputeAllMirrors(_selectedBlock, _targetOrigin, _currentRotation, _symmetryConfig, _currentMirrored));

            if (_currentMirrors.Count > 0)
            {
                _isMirrorValid = true;
                for (int i = 0; i < _currentMirrors.Count; i++)
                {
                    MirroredPlacement m = _currentMirrors[i];
                    if (m.OverlapsPrimary || !shipGrid.CanPlace(m.Definition, m.Origin, m.Rotation))
                    {
                        _isMirrorValid = false;
                        break;
                    }
                }

                bool allValid = _isPrimaryValid && _isMirrorValid;
                ghostPreview.UpdateTransform(_targetOrigin, _currentRotation, shipGrid.GridScale, allValid, _isHologramLocked);
                ghostPreview.UpdateMirroredTransforms(_currentMirrors, shipGrid.GridScale, allValid, _isHologramLocked);
            }
            else
            {
                _isMirrorValid = true;
                ghostPreview.UpdateTransform(_targetOrigin, _currentRotation, shipGrid.GridScale, _isPrimaryValid, _isHologramLocked);
                ghostPreview.HideMirrored();
            }
        }

        private void UpdateTurretLosVisual()
        {
            if (validationVisualizer == null) return;

            if (_hoveredBlock != null && _hoveredBlock.Definition.Category == BlockCategory.Weapon)
            {
                validationVisualizer.ShowTurretLOS(_hoveredBlock.Data.Position, _hoveredBlock.Data.Rotation, _hoveredBlock, _hoveredBlock.Definition);
            }
            else if (_toolMode == EditorToolMode.Place && _hasTarget && _selectedBlock.Category == BlockCategory.Weapon)
            {
                validationVisualizer.ShowTurretLOS(_targetOrigin, _currentRotation, null, _selectedBlock);
            }
            else
            {
                validationVisualizer.HideTurretLOS();
            }
        }

        private void HandleMouseActions(Mouse mouse, Keyboard keyboard)
        {
            if (mouse.leftButton.wasPressedThisFrame)
            {
                switch (_toolMode)
                {
                    case EditorToolMode.Place:
                        if (_isHologramLocked)
                        {
                            if (ExecutePlaceAction())
                            {
                                _isHologramLocked = false;
                            }
                        }
                        else
                        {
                            ExecutePlaceAction();
                            _isHoldingPlace = true;
                            _nextHoldPlaceTime = Time.unscaledTime + holdPlaceInitialDelay;
                        }
                        break;

                    case EditorToolMode.Delete:
                        if (_hoveredBlock != null) ExecuteDeleteAction(_hoveredBlock);
                        break;

                    case EditorToolMode.Paint:
                        if (_hoveredBlock != null)
                        {
                            bool floodPaint = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
                            ExecutePaintAction(_hoveredBlock, floodPaint);
                        }
                        break;

                    case EditorToolMode.Cable:
                        if (_hasHoveredCell)
                        {
                            _isDraggingCable = true;
                            _lastDraggedCableCell = _hoveredCell;
                            ExecuteCableAction(_hoveredCell, activeCableTier);
                        }
                        break;

                    case EditorToolMode.Select:
                        HandleSelectModeClick(keyboard);
                        break;
                }
            }

            // Continuous hold-to-place (Minecraft-style repeat placement while holding LMB)
            if (_toolMode == EditorToolMode.Place && _isHoldingPlace)
            {
                if (mouse.leftButton.isPressed)
                {
                    if (Time.unscaledTime >= _nextHoldPlaceTime && ExecutePlaceAction())
                    {
                        _nextHoldPlaceTime = Time.unscaledTime + holdPlaceRepeatInterval;
                    }
                }
                else
                {
                    _isHoldingPlace = false;
                }
            }
            else if (!mouse.leftButton.isPressed)
            {
                _isHoldingPlace = false;
            }

            // Continuous click-and-drag cable routing across adjacent armor/hull blocks
            if (_toolMode == EditorToolMode.Cable && _isDraggingCable)
            {
                if (mouse.leftButton.isPressed)
                {
                    if (_hasHoveredCell && _hoveredCell != _lastDraggedCableCell)
                    {
                        _lastDraggedCableCell = _hoveredCell;
                        ExecuteCableAction(_hoveredCell, activeCableTier);
                    }
                }
                else
                {
                    _isDraggingCable = false;
                }
            }
            else if (!mouse.leftButton.isPressed)
            {
                _isDraggingCable = false;
            }

            // Right-Click tap deletes hovered block (or removes cable when in Cable mode)
            if (mouse.rightButton.wasPressedThisFrame)
            {
                _rightMouseDownPos = mouse.position.ReadValue();
                _rightMouseDownValid = true;
            }
            else if (mouse.rightButton.wasReleasedThisFrame && _rightMouseDownValid)
            {
                _rightMouseDownValid = false;
                float dragDist = Vector2.Distance(_rightMouseDownPos, mouse.position.ReadValue());
                if (dragDist < rightClickDeleteDragThresholdPx)
                {
                    if (_toolMode == EditorToolMode.Inspect)
                    {
                        // Empty hand inspect mode never deletes blocks on right-click
                    }
                    else if (_toolMode == EditorToolMode.Cable && _hasHoveredCell)
                    {
                        ExecuteCableAction(_hoveredCell, CableTier.None);
                    }
                    else if (_hoveredBlock != null)
                    {
                        ExecuteDeleteAction(_hoveredBlock);
                    }
                }
            }

            // Middle-Click tap in empty-hand Inspect mode copies the hovered block (block + rotation + color) into hand!
            if (mouse.middleButton.wasPressedThisFrame)
            {
                _middleMouseDownPos = mouse.position.ReadValue();
                _middleMouseDownValid = true;
            }
            else if (mouse.middleButton.wasReleasedThisFrame && _middleMouseDownValid)
            {
                _middleMouseDownValid = false;
                float dragDist = Vector2.Distance(_middleMouseDownPos, mouse.position.ReadValue());
                if (dragDist < rightClickDeleteDragThresholdPx && _toolMode == EditorToolMode.Inspect && _hoveredBlock != null)
                {
                    PickBlockFromWorld(_hoveredBlock);
                }
            }
        }

        private void PickBlockFromWorld(PlacedBlockInstance block)
        {
            if (block == null || block.Definition == null || shipGrid == null || shipGrid.Catalog == null) return;
            var all = shipGrid.Catalog.AllBlocks;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] == block.Definition)
                {
                    SelectBlockByIndex(i);
                    break;
                }
            }
            _currentRotation = block.Data.Rotation.NormalizedRotation90();
            _currentMirrored = block.Data.IsMirrored;
            activeBlockColor = block.Data.GetColor();
            ghostPreview.SetBlockDefinition(_selectedBlock, _currentMirrored);
            SetToolMode(EditorToolMode.Place);
        }

        private bool ExecutePlaceAction()
        {
            if (!_hasTarget || !_isPrimaryValid) return false;
            if (_currentMirrors.Count > 0 && !_isMirrorValid) return false;

            var entries = new List<BlockPlacementEntry>(1 + _currentMirrors.Count)
            {
                new BlockPlacementEntry
                {
                    Definition = _selectedBlock,
                    Origin = _targetOrigin,
                    Rotation = _currentRotation.NormalizedRotation90(),
                    Color = activeBlockColor,
                    IsMirrored = _currentMirrored
                }
            };

            for (int i = 0; i < _currentMirrors.Count; i++)
            {
                MirroredPlacement m = _currentMirrors[i];
                if (!m.HasMirror) continue;
                entries.Add(new BlockPlacementEntry
                {
                    Definition = m.Definition,
                    Origin = m.Origin,
                    Rotation = m.Rotation,
                    Color = activeBlockColor,
                    IsMirrored = m.IsMirrored
                });
            }

            History.ExecuteCommand(new PlaceBlocksCommand(shipGrid, entries));
            return true;
        }

        private void ExecuteDeleteAction(PlacedBlockInstance primary)
        {
            var targets = new List<PlacedBlockInstance>(8) { primary };
            targets.AddRange(SymmetryHelper.FindAllMirroredBlocks(shipGrid, primary, _symmetryConfig));
            History.ExecuteCommand(new DeleteBlocksCommand(shipGrid, targets));
        }

        private void ExecutePaintAction(PlacedBlockInstance startBlock, bool floodFill)
        {
            var targets = new HashSet<PlacedBlockInstance>();
            var mirroredList = SymmetryHelper.FindAllMirroredBlocks(shipGrid, startBlock, _symmetryConfig);

            if (!floodFill)
            {
                targets.Add(startBlock);
                for (int i = 0; i < mirroredList.Count; i++) targets.Add(mirroredList[i]);
            }
            else
            {
                CollectFloodPaintTargets(startBlock, targets);
                for (int i = 0; i < mirroredList.Count; i++)
                {
                    if (!targets.Contains(mirroredList[i]))
                        CollectFloodPaintTargets(mirroredList[i], targets);
                }
            }

            var paintEntries = new List<BlockPaintEntry>(targets.Count);
            string targetHex = PlacedBlockData.ToHex(activeBlockColor);

            foreach (PlacedBlockInstance b in targets)
            {
                if (b.Data.ColorHex == targetHex) continue;
                paintEntries.Add(new BlockPaintEntry
                {
                    SampleCell = b.OccupiedCells[0],
                    OldColor = b.Data.GetColor(),
                    NewColor = activeBlockColor
                });
            }

            if (paintEntries.Count > 0)
            {
                History.ExecuteCommand(new PaintBlocksCommand(shipGrid, paintEntries));
            }
        }

        private void CollectFloodPaintTargets(PlacedBlockInstance seed, HashSet<PlacedBlockInstance> results)
        {
            string matchHex = seed.Data.ColorHex;
            var queue = new Queue<PlacedBlockInstance>();

            if (results.Add(seed)) queue.Enqueue(seed);

            while (queue.Count > 0)
            {
                PlacedBlockInstance current = queue.Dequeue();
                foreach (Vector3Int cell in current.OccupiedCells)
                {
                    for (int d = 0; d < CardinalDirs.Length; d++)
                    {
                        if (shipGrid.TryGetBlockAt(cell + CardinalDirs[d], out PlacedBlockInstance neighbor) &&
                            neighbor.Data.ColorHex == matchHex &&
                            results.Add(neighbor))
                        {
                            queue.Enqueue(neighbor);
                        }
                    }
                }
            }
        }

        private void ExecuteCableAction(Vector3Int primaryCell, CableTier targetTier)
        {
            var entries = new List<BlockCableEntry>(2);

            void TryAddCell(Vector3Int cell)
            {
                if (targetTier != CableTier.None && !shipGrid.CanHaveCableAt(cell))
                    return;

                shipGrid.TryGetCableAt(cell, out CableTier oldTier);
                if (oldTier == targetTier) return;

                entries.Add(new BlockCableEntry
                {
                    Cell = cell,
                    OldTier = oldTier,
                    NewTier = targetTier
                });
            }

            TryAddCell(primaryCell);

            if (_symmetryConfig.HasAnyMirror)
            {
                List<Vector3Int> mirrorCells = SymmetryHelper.GetAllMirroredCells(primaryCell, _symmetryConfig);
                for (int i = 0; i < mirrorCells.Count; i++)
                {
                    TryAddCell(mirrorCells[i]);
                }
            }

            if (entries.Count > 0)
            {
                History.ExecuteCommand(new SetCablesCommand(shipGrid, entries));
            }
        }

        // --- Public API for HUD & Hotkeys ---

        public void SelectBlockByIndex(int index)
        {
            var list = shipGrid.Catalog.AllBlocks;
            if (list.Count == 0) return;

            _isHologramLocked = false;
            _selectedBlockIndex = Mathf.Clamp(index, 0, list.Count - 1);
            _selectedBlock = list[_selectedBlockIndex];
            _currentMirrored = false;
            ghostPreview.SetBlockDefinition(_selectedBlock, _currentMirrored);
        }

        public void ToggleHologramLock()
        {
            if (!CanLockHologramMode)
            {
                _isHologramLocked = false;
                return;
            }
            if (_isHologramLocked)
            {
                _isHologramLocked = false;
                return;
            }
            if (_hasTarget)
            {
                _lockedOrigin = _targetOrigin;
                _isHologramLocked = true;
                _isHoldingPlace = false;
            }
            else if (_toolMode == EditorToolMode.Select && _isPastingClipboard)
            {
                _lockedOrigin = _pasteOrigin;
                _targetOrigin = _pasteOrigin;
                _hasTarget = true;
                _isHologramLocked = true;
            }
        }

        public void UnlockHologram()
        {
            _isHologramLocked = false;
        }

        public void NudgeLockedHologram(Vector3Int delta)
        {
            if (!_isHologramLocked) return;
            _lockedOrigin += delta;
            _targetOrigin = _lockedOrigin;
            _hasTarget = true;
        }

        private Vector3Int GetCameraCardinalForward()
        {
            if (editorCamera == null) return Vector3Int.forward;
            Vector3 f = editorCamera.transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 0.001f) return Vector3Int.forward;
            if (Mathf.Abs(f.x) >= Mathf.Abs(f.z))
                return f.x >= 0f ? Vector3Int.right : Vector3Int.left;
            return f.z >= 0f ? Vector3Int.forward : Vector3Int.back;
        }

        private static Vector3Int GetCameraCardinalRight(Vector3Int camFwd)
        {
            // Right = Cross(Up, Forward) in Unity's left-handed coordinate system
            Vector3 r = Vector3.Cross(Vector3.up, (Vector3)camFwd);
            return new Vector3Int(Mathf.RoundToInt(r.x), 0, Mathf.RoundToInt(r.z));
        }

        public void SetToolMode(EditorToolMode mode)
        {
            _toolMode = mode;
            _isHoldingPlace = false;
            _isHologramLocked = false;
            if (mode != EditorToolMode.Select)
            {
                _isPastingClipboard = false;
                _hasBoxCorner1 = false;
                _boxSelectArmed = false;
                ghostPreview?.HideSelectionBox();
                ghostPreview?.HidePastePreview();
            }
            // Automatically enable Power X-Ray view when entering Cable mode so cables inside armor are immediately visible
            if (mode == EditorToolMode.Cable && powerOverlay != null && !powerOverlay.IsActive)
            {
                powerOverlay.SetActive(true);
            }
        }

        // --- Multi-Block Selection (Click & 2-Corner Box) + Copy/Paste ---

        public void ToggleBoxSelectArmed()
        {
            SetToolMode(EditorToolMode.Select);
            _isPastingClipboard = false;
            _isHologramLocked = false;
            _boxSelectArmed = !_boxSelectArmed;
            _hasBoxCorner1 = false;
            ghostPreview?.HidePastePreview();
            if (!_boxSelectArmed) ghostPreview?.HideSelectionBox();
        }

        public void ClearSelection()
        {
            foreach (PlacedBlockInstance b in _selectedBlocks)
            {
                if (b != null) b.SetHighlightOverride(null);
            }
            _selectedBlocks.Clear();
            _hasBoxCorner1 = false;
            _boxSelectArmed = false;
            _isPastingClipboard = false;
            _isHologramLocked = false;
            ghostPreview?.HideSelectionBox();
            ghostPreview?.HidePastePreview();
            shipValidator?.Revalidate();
        }

        public void CopySelectedBlocks()
        {
            if (_selectedBlocks.Count == 0) return;

            Vector3Int minCell = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
            Vector3Int maxCell = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);

            foreach (PlacedBlockInstance b in _selectedBlocks)
            {
                if (b == null) continue;
                for (int c = 0; c < b.OccupiedCells.Length; c++)
                {
                    minCell = Vector3Int.Min(minCell, b.OccupiedCells[c]);
                    maxCell = Vector3Int.Max(maxCell, b.OccupiedCells[c]);
                }
            }

            _copiedBlocks.Clear();
            foreach (PlacedBlockInstance b in _selectedBlocks)
            {
                if (b == null) continue;
                _copiedBlocks.Add(new CopiedBlockEntry
                {
                    Definition = b.Definition,
                    LocalOffset = (Vector3Int)b.Data.Position - minCell,
                    Rotation = b.Data.Rotation.NormalizedRotation90(),
                    Color = b.Data.GetColor(),
                    IsMirrored = b.Data.IsMirrored
                });
            }

            _copiedBoundsSize = maxCell - minCell + Vector3Int.one;
            _pasteRotation = Int3.Zero;
        }

        public void StartPasteClipboard()
        {
            if (_copiedBlocks.Count == 0) return;
            SetToolMode(EditorToolMode.Select);
            _boxSelectArmed = false;
            _hasBoxCorner1 = false;
            _isPastingClipboard = true;
        }

        public void DeleteSelectedBlocks()
        {
            if (_selectedBlocks.Count == 0) return;
            var targets = new List<PlacedBlockInstance>(_selectedBlocks);
            ClearSelection();
            History.ExecuteCommand(new DeleteBlocksCommand(shipGrid, targets));
        }

        private void HandleSelectModeClick(Keyboard keyboard)
        {
            if (_isPastingClipboard)
            {
                if (ExecutePasteClipboard() && _isHologramLocked)
                {
                    _isHologramLocked = false;
                }
                return;
            }

            bool shift = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            bool useBox = _boxSelectArmed || _hasBoxCorner1 || shift;

            if (useBox)
            {
                Vector3Int anchorCell = _hasHoveredCell ? _hoveredCell : _targetOrigin;
                if (!_hasBoxCorner1)
                {
                    _boxCorner1 = anchorCell;
                    _hasBoxCorner1 = true;
                }
                else
                {
                    Vector3Int minC = Vector3Int.Min(_boxCorner1, anchorCell);
                    Vector3Int maxC = Vector3Int.Max(_boxCorner1, anchorCell);
                    BoundsInt box = new BoundsInt(minC, maxC - minC + Vector3Int.one);

                    IReadOnlyList<PlacedBlockInstance> all = shipGrid.AllBlocks;
                    for (int i = 0; i < all.Count; i++)
                    {
                        PlacedBlockInstance b = all[i];
                        if (b == null) continue;
                        for (int c = 0; c < b.OccupiedCells.Length; c++)
                        {
                            if (box.Contains(b.OccupiedCells[c]))
                            {
                                _selectedBlocks.Add(b);
                                b.SetHighlightOverride(SelectionHighlightColor);
                                break;
                            }
                        }
                    }

                    _hasBoxCorner1 = false;
                    _boxSelectArmed = false;
                    ghostPreview?.HideSelectionBox();
                }
                return;
            }

            // Single-click toggle block in/out of multi-selection
            if (_hoveredBlock != null)
            {
                if (_selectedBlocks.Contains(_hoveredBlock))
                {
                    _selectedBlocks.Remove(_hoveredBlock);
                    _hoveredBlock.SetHighlightOverride(null);
                }
                else
                {
                    _selectedBlocks.Add(_hoveredBlock);
                    _hoveredBlock.SetHighlightOverride(SelectionHighlightColor);
                }
            }
        }

        private void UpdateSelectAndPastePreview()
        {
            // Keep selected blocks visibly highlighted
            foreach (PlacedBlockInstance b in _selectedBlocks)
            {
                if (b != null) b.SetHighlightOverride(SelectionHighlightColor);
            }

            if (_hasBoxCorner1)
            {
                ghostPreview.HidePastePreview();
                Vector3Int cur = _hasHoveredCell ? _hoveredCell : _targetOrigin;
                Vector3Int minC = Vector3Int.Min(_boxCorner1, cur);
                Vector3Int maxC = Vector3Int.Max(_boxCorner1, cur);
                ghostPreview.ShowSelectionBox(minC, maxC - minC + Vector3Int.one, shipGrid.GridScale, isValid: true);
                return;
            }

            if (_isPastingClipboard && _copiedBlocks.Count > 0 && _hasTarget)
            {
                _pasteOrigin = _isHologramLocked ? _lockedOrigin : _targetOrigin;
                Quaternion pasteQ = _pasteRotation.ToQuaternion();

                Vector3Int minCell = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
                Vector3Int maxCell = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
                _isPasteValid = true;
                _pastePreviewItems.Clear();
                var seen = new HashSet<(BlockDefinitionSO, Vector3Int, Int3, bool)>();

                for (int i = 0; i < _copiedBlocks.Count; i++)
                {
                    CopiedBlockEntry e = _copiedBlocks[i];
                    ComputeRotatedPastePlacement(e, _pasteOrigin, pasteQ, out Vector3Int placedOrigin, out Int3 placedRot);

                    if (!shipGrid.CanPlace(e.Definition, placedOrigin, placedRot))
                        _isPasteValid = false;

                    if (seen.Add((e.Definition, placedOrigin, placedRot, e.IsMirrored)))
                    {
                        _pastePreviewItems.Add(new GhostPreviewController.PasteGhostItem
                        {
                            Definition = e.Definition,
                            Origin = placedOrigin,
                            Rotation = placedRot,
                            IsMirrored = e.IsMirrored
                        });
                    }

                    if (_symmetryConfig.HasAnyMirror)
                    {
                        var mirrors = SymmetryHelper.ComputeAllMirrors(e.Definition, placedOrigin, placedRot, _symmetryConfig, e.IsMirrored);
                        for (int m = 0; m < mirrors.Count; m++)
                        {
                            MirroredPlacement mp = mirrors[m];
                            if (!mp.HasMirror) continue;
                            if (!shipGrid.CanPlace(mp.Definition, mp.Origin, mp.Rotation))
                                _isPasteValid = false;

                            if (seen.Add((mp.Definition, mp.Origin, mp.Rotation, mp.IsMirrored)))
                            {
                                _pastePreviewItems.Add(new GhostPreviewController.PasteGhostItem
                                {
                                    Definition = mp.Definition,
                                    Origin = mp.Origin,
                                    Rotation = mp.Rotation,
                                    IsMirrored = mp.IsMirrored
                                });
                            }
                        }
                    }

                    Vector3Int[] cells = GridMath.GetOccupiedCellsArray(placedOrigin, e.Definition, placedRot);
                    for (int c = 0; c < cells.Length; c++)
                    {
                        minCell = Vector3Int.Min(minCell, cells[c]);
                        maxCell = Vector3Int.Max(maxCell, cells[c]);
                    }
                }

                ghostPreview.UpdatePastePreview(_pastePreviewItems, shipGrid.GridScale, _isPasteValid, _isHologramLocked);
                if (minCell.x <= maxCell.x)
                {
                    ghostPreview.ShowSelectionBox(minCell, maxCell - minCell + Vector3Int.one, shipGrid.GridScale, _isPasteValid, _isHologramLocked);
                }
                return;
            }

            ghostPreview.HideSelectionBox();
            ghostPreview.HidePastePreview();
        }

        private bool ExecutePasteClipboard()
        {
            if (!_isPastingClipboard || _copiedBlocks.Count == 0 || !_isPasteValid) return false;

            Quaternion pasteQ = _pasteRotation.ToQuaternion();
            var entries = new List<BlockPlacementEntry>(_copiedBlocks.Count * (_symmetryConfig.HasAnyMirror ? 4 : 1));
            var seen = new HashSet<(BlockDefinitionSO, Vector3Int, Int3, bool)>();

            for (int i = 0; i < _copiedBlocks.Count; i++)
            {
                CopiedBlockEntry e = _copiedBlocks[i];
                ComputeRotatedPastePlacement(e, _pasteOrigin, pasteQ, out Vector3Int placedOrigin, out Int3 placedRot);

                if (seen.Add((e.Definition, placedOrigin, placedRot, e.IsMirrored)))
                {
                    entries.Add(new BlockPlacementEntry
                    {
                        Definition = e.Definition,
                        Origin = placedOrigin,
                        Rotation = placedRot,
                        Color = e.Color,
                        IsMirrored = e.IsMirrored
                    });
                }

                if (_symmetryConfig.HasAnyMirror)
                {
                    var mirrors = SymmetryHelper.ComputeAllMirrors(e.Definition, placedOrigin, placedRot, _symmetryConfig, e.IsMirrored);
                    for (int m = 0; m < mirrors.Count; m++)
                    {
                        MirroredPlacement mp = mirrors[m];
                        if (!mp.HasMirror) continue;
                        if (seen.Add((mp.Definition, mp.Origin, mp.Rotation, mp.IsMirrored)))
                        {
                            entries.Add(new BlockPlacementEntry
                            {
                                Definition = mp.Definition,
                                Origin = mp.Origin,
                                Rotation = mp.Rotation,
                                Color = e.Color,
                                IsMirrored = mp.IsMirrored
                            });
                        }
                    }
                }
            }

            if (entries.Count > 0)
            {
                History.ExecuteCommand(new PlaceBlocksCommand(shipGrid, entries));
                return true;
            }
            return false;
        }

        private static void ComputeRotatedPastePlacement(
            CopiedBlockEntry entry,
            Vector3Int pasteOrigin,
            Quaternion pasteQ,
            out Vector3Int placedOrigin,
            out Int3 placedRot)
        {
            Vector3 rotOff = pasteQ * (Vector3)entry.LocalOffset;
            placedOrigin = pasteOrigin + new Vector3Int(
                Mathf.RoundToInt(rotOff.x),
                Mathf.RoundToInt(rotOff.y),
                Mathf.RoundToInt(rotOff.z)
            );

            Quaternion combinedQ = pasteQ * entry.Rotation.ToQuaternion();
            Vector3 euler = combinedQ.eulerAngles;
            placedRot = new Int3(
                Mathf.RoundToInt(euler.x),
                Mathf.RoundToInt(euler.y),
                Mathf.RoundToInt(euler.z)
            ).NormalizedRotation90();
        }

        public void SetActiveColor(Color color) => activeBlockColor = color;
        public void SetActiveCableTier(CableTier tier) => activeCableTier = tier;
        public void TogglePowerView() => powerOverlay?.Toggle();
        public void SetPowerView(bool active) => powerOverlay?.SetActive(active);
        public void CycleForwardDirection() => shipGrid?.CycleForwardYaw();
        public int CurrentForwardYaw => shipGrid != null ? shipGrid.ForwardYaw : 0;

        public void CycleSymmetryMode()
        {
            _symmetryConfig.XMode = (SymmetryMode)(((int)_symmetryConfig.XMode + 1) % 3);
            validationVisualizer?.UpdateMirrorPlanes(_symmetryConfig);
        }

        public void SetSymmetryXMode(SymmetryMode mode)
        {
            _symmetryConfig.XMode = mode;
            validationVisualizer?.UpdateMirrorPlanes(_symmetryConfig);
        }

        public void CycleSymmetryYMode()
        {
            _symmetryConfig.YMode = (SymmetryMode)(((int)_symmetryConfig.YMode + 1) % 3);
            validationVisualizer?.UpdateMirrorPlanes(_symmetryConfig);
        }

        public void SetSymmetryYMode(SymmetryMode mode)
        {
            _symmetryConfig.YMode = mode;
            validationVisualizer?.UpdateMirrorPlanes(_symmetryConfig);
        }

        public void ToggleMirrorY() => CycleSymmetryYMode();

        public void ToggleMirrorZ()
        {
            _symmetryConfig.MirrorZ = !_symmetryConfig.MirrorZ;
            validationVisualizer?.UpdateMirrorPlanes(_symmetryConfig);
        }

        public void ToggleArmorXRay()
        {
            _armorXRayActive = !_armorXRayActive;
            ApplyArmorXRayState();
        }

        private void ApplyArmorXRayState()
        {
            if (shipGrid == null) return;

            if (_armorXRayActive && _armorXRayGhostMat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                _armorXRayGhostMat = new Material(shader) { name = "ArmorCutawayGhostMat" };
                _armorXRayGhostMat.SetFloat("_Surface", 1f);
                _armorXRayGhostMat.SetFloat("_Blend", 0f);
                _armorXRayGhostMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _armorXRayGhostMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _armorXRayGhostMat.SetFloat("_ZWrite", 0f);
                _armorXRayGhostMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _armorXRayGhostMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                _armorXRayGhostMat.SetColor("_BaseColor", Color.white);
            }

            IReadOnlyList<PlacedBlockInstance> all = shipGrid.AllBlocks;
            Color ghostTint = new Color(0.32f, 0.68f, 0.96f, 0.09f);

            for (int i = 0; i < all.Count; i++)
            {
                PlacedBlockInstance b = all[i];
                bool isArmor = b.Definition != null && (b.Definition.Category == BlockCategory.Hull || b.Definition.Category == BlockCategory.Slope);
                if (!isArmor)
                {
                    b.SetCollidersEnabled(true);
                    continue;
                }

                if (_armorXRayActive)
                {
                    b.SetCollidersEnabled(false);
                    b.SetXRayMaterialOverride(_armorXRayGhostMat, ghostTint);
                }
                else
                {
                    b.SetCollidersEnabled(true);
                    b.ClearXRayOverride();
                }
            }
        }

        public void Undo() => History.Undo();
        public void Redo() => History.Redo();

        public async Task<(bool success, string message)> SaveCurrentBlueprintAsync(string shipName)
        {
            if (shipValidator != null && !shipValidator.LatestReport.CanSave)
                return (false, "Cannot save: fix validation errors first.");

            string cleanName = string.IsNullOrWhiteSpace(shipName) ? "Unnamed_Vessel" : shipName.Trim();

            // Check existing blueprints on disk:
            // - Same name as the currently loaded blueprint -> update/overwrite it in place.
            // - Different name from the currently loaded blueprint -> save as a brand-new blueprint (new GUID) so previous ships are preserved!
            // - Name already used by a different saved blueprint -> reject duplicate name.
            List<ShipBlueprint> existing = await Repository.GetPlayerBlueprintsAsync();
            ShipBlueprint loadedEntry = null;
            for (int i = 0; i < existing.Count; i++)
            {
                ShipBlueprint other = existing[i];
                if (other == null) continue;

                if (!string.IsNullOrEmpty(CurrentLoadedBlueprintId) && other.BlueprintId == CurrentLoadedBlueprintId)
                {
                    loadedEntry = other;
                }

                bool sameName = string.Equals(other.ShipName?.Trim(), cleanName, System.StringComparison.OrdinalIgnoreCase);
                if (sameName && other.BlueprintId != CurrentLoadedBlueprintId)
                {
                    return (false, $"Name '{cleanName}' already exists! Use a unique name or delete the existing one.");
                }
            }

            string shipClass = shipValidator != null ? shipValidator.LatestReport.EstimatedShipClass : "Corvette";
            ShipBlueprint bp = shipGrid.ExportBlueprint(cleanName, "Player1", shipClass);

            string loadedName = loadedEntry != null ? loadedEntry.ShipName?.Trim() : CurrentLoadedBlueprintName?.Trim();
            bool sameAsLoadedName = !string.IsNullOrEmpty(CurrentLoadedBlueprintId)
                                    && !string.IsNullOrEmpty(loadedName)
                                    && string.Equals(loadedName, cleanName, System.StringComparison.OrdinalIgnoreCase);

            if (sameAsLoadedName)
            {
                bp.BlueprintId = CurrentLoadedBlueprintId;
            }
            else
            {
                // Ensure a fresh unique ID so saving under a new name creates a new blueprint instead of overwriting the previous one
                bp.BlueprintId = System.Guid.NewGuid().ToString();
                CurrentLoadedBlueprintId = bp.BlueprintId;
            }
            CurrentLoadedBlueprintName = cleanName;

            await Repository.SaveBlueprintAsync(bp);
            return (true, sameAsLoadedName ? $"Updated '{cleanName}'." : $"Saved '{cleanName}' as new blueprint.");
        }

        public async Task<bool> DeleteBlueprintAsync(string blueprintId)
        {
            if (string.IsNullOrWhiteSpace(blueprintId)) return false;

            await Repository.DeleteBlueprintAsync(blueprintId);
            if (CurrentLoadedBlueprintId == blueprintId)
            {
                CurrentLoadedBlueprintId = null;
                CurrentLoadedBlueprintName = null;
            }
            return true;
        }

        public void LoadBlueprint(ShipBlueprint bp, bool allowProgressive = true, System.Action onCompleted = null)
        {
            if (bp == null) return;

            if (_activeLoadCoroutine != null)
            {
                StopCoroutine(_activeLoadCoroutine);
                _activeLoadCoroutine = null;
            }
            shipGrid.CancelProgressiveLoad();
            IsLoadingBlueprint = false;

            History.Clear();
            CurrentLoadedBlueprintId = bp.BlueprintId;
            CurrentLoadedBlueprintName = bp.ShipName?.Trim();

            int blockCount = bp.Blocks != null ? bp.Blocks.Count : 0;
            if (allowProgressive && Application.isPlaying && isActiveAndEnabled && blockCount > 400)
            {
                IsLoadingBlueprint = true;
                BlueprintLoadProgress = 0f;
                BlueprintLoadStatus = $"Loading '{bp.ShipName}'... 0 / {blockCount:N0} blocks (0%)";
                _activeLoadCoroutine = StartCoroutine(shipGrid.LoadBlueprintProgressive(
                    bp,
                    onProgress: (p, done, total) =>
                    {
                        BlueprintLoadProgress = p;
                        BlueprintLoadStatus = $"Loading '{bp.ShipName}'... {done:N0} / {total:N0} blocks ({Mathf.RoundToInt(p * 100f)}%)";
                    },
                    onCompleted: () =>
                    {
                        IsLoadingBlueprint = false;
                        BlueprintLoadProgress = 1f;
                        _activeLoadCoroutine = null;
                        onCompleted?.Invoke();
                    },
                    frameBudgetMs: 8f));
            }
            else
            {
                shipGrid.LoadBlueprint(bp);
                onCompleted?.Invoke();
            }
        }

        public void CopyToClipboard(string shipName, bool asBase64 = true)
        {
            string shipClass = shipValidator != null ? shipValidator.LatestReport.EstimatedShipClass : "Corvette";
            ShipBlueprint bp = shipGrid.ExportBlueprint(shipName, "Player1", shipClass);
            BlueprintSerializer.CopyToClipboard(bp, asBase64);
        }

        public bool TryPasteFromClipboard(out string shipName, out string error)
        {
            shipName = null;
            if (BlueprintSerializer.TryFromClipboardString(GUIUtility.systemCopyBuffer, out ShipBlueprint bp, out error))
            {
                LoadBlueprint(bp);
                shipName = bp.ShipName;
                return true;
            }
            return false;
        }

        public void ResetShip()
        {
            if (_activeLoadCoroutine != null)
            {
                StopCoroutine(_activeLoadCoroutine);
                _activeLoadCoroutine = null;
            }
            shipGrid.CancelProgressiveLoad();
            IsLoadingBlueprint = false;

            History.Clear();
            CurrentLoadedBlueprintId = null;
            CurrentLoadedBlueprintName = null;
            shipGrid.ClearGrid();
            if (placeStarterCockpitOnStart) TryPlaceStarterCockpit();
        }

        private void TryPlaceStarterCockpit()
        {
            var cockpits = shipGrid.Catalog.GetBlocksByCategory(BlockCategory.Cockpit);
            BlockDefinitionSO starter = cockpits.Count > 0 ? cockpits[0] : shipGrid.Catalog.AllBlocks[0];
            shipGrid.TryPlaceBlock(starter, Vector3Int.zero, Int3.Zero, activeBlockColor, out _);
        }
    }
}