using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using VoxelStarship.UI;

namespace VoxelStarship.Combat
{
    [RequireComponent(typeof(Camera))]
    public class RTSCameraController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private RTSFleetController fleetController;

        [Header("Pan & Edge Scroll")]
        [SerializeField] private float panSpeed = 48f;
        [SerializeField] private float verticalPanSpeed = 28f;
        [SerializeField] private bool enableEdgeScroll = false;
        [SerializeField] private float edgeScrollMarginPx = 16f;
        [SerializeField] private float arenaHalfLimit = 350f;

        [Header("Orbit & Zoom")]
        [SerializeField] private float orbitSensitivity = 0.25f;
        [SerializeField] private float zoomSensitivity = 0.14f;
        [SerializeField] private float minDistance = 12f;
        [SerializeField] private float maxDistance = 260f;
        [SerializeField] private float minPitch = 10f;
        [SerializeField] private float maxPitch = 82f;

        [Header("Smoothing")]
        [SerializeField] private float smoothSpeed = 12f;

        private Vector3 _targetPivot = Vector3.zero;
        private Vector3 _currentPivot = Vector3.zero;
        private float _targetYaw = 0f;
        private float _currentYaw = 0f;
        private float _targetPitch = 42f;
        private float _currentPitch = 42f;
        private float _targetDistance = 65f;
        private float _currentDistance = 65f;

        private bool _isOrbiting;

        private void Start()
        {
            if (fleetController == null) fleetController = FindAnyObjectByType<RTSFleetController>();
            SnapToTargets();
        }

        private void LateUpdate()
        {
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (mouse == null || keyboard == null) return;

            Vector2 mousePos = mouse.position.ReadValue();
            bool overUI = (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                          || CombatHUD.IsPointerOverUI(mousePos);

            // 1. Orbit / Pitch via Middle-Mouse Drag (or Alt + Left-Drag)
            bool altHeld = keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed;
            bool orbitStart = mouse.middleButton.wasPressedThisFrame || (altHeld && mouse.leftButton.wasPressedThisFrame);
            bool orbitHeld = mouse.middleButton.isPressed || (altHeld && mouse.leftButton.isPressed);

            if (orbitStart && !overUI) _isOrbiting = true;
            if (!orbitHeld) _isOrbiting = false;

            if (_isOrbiting)
            {
                Vector2 delta = mouse.delta.ReadValue();
                _targetYaw += delta.x * orbitSensitivity;
                _targetPitch = Mathf.Clamp(_targetPitch - delta.y * orbitSensitivity, minPitch, maxPitch);
            }

            // 2. WASD + Optional Screen-Edge Pan
            Vector2 panInput = Vector2.zero;
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) panInput.y += 1f;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) panInput.y -= 1f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) panInput.x += 1f;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) panInput.x -= 1f;

            if (enableEdgeScroll && !overUI && Application.isFocused)
            {
                if (mousePos.x >= 0 && mousePos.x <= edgeScrollMarginPx) panInput.x -= 1f;
                else if (mousePos.x <= Screen.width && mousePos.x >= Screen.width - edgeScrollMarginPx) panInput.x += 1f;

                if (mousePos.y >= 0 && mousePos.y <= edgeScrollMarginPx) panInput.y -= 1f;
                else if (mousePos.y <= Screen.height && mousePos.y >= Screen.height - edgeScrollMarginPx) panInput.y += 1f;
            }

            float zoomScale = Mathf.Lerp(0.45f, 2.4f, Mathf.InverseLerp(minDistance, maxDistance, _currentDistance));

            if (panInput.sqrMagnitude > 0.001f)
            {
                panInput = Vector2.ClampMagnitude(panInput, 1f);
                Vector3 fwdFlat = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                if (fwdFlat.sqrMagnitude < 0.001f) fwdFlat = Vector3.forward;
                Vector3 rightFlat = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;

                _targetPivot += (fwdFlat * panInput.y + rightFlat * panInput.x) * (panSpeed * zoomScale * Time.deltaTime);
            }

            bool attackDragging = fleetController != null && fleetController.IsAttackDragging;

            // Optional Q/E altitude focus pan (yields to 360-deg ship rotation during attack drag)
            if (!attackDragging)
            {
                float vertInput = 0f;
                if (keyboard.eKey.isPressed) vertInput += 1f;
                if (keyboard.qKey.isPressed) vertInput -= 1f;
                if (Mathf.Abs(vertInput) > 0.01f)
                {
                    _targetPivot.y = Mathf.Clamp(_targetPivot.y + vertInput * verticalPanSpeed * Time.deltaTime, -80f, 80f);
                }
            }

            _targetPivot.x = Mathf.Clamp(_targetPivot.x, -arenaHalfLimit, arenaHalfLimit);
            _targetPivot.z = Mathf.Clamp(_targetPivot.z, -arenaHalfLimit, arenaHalfLimit);

            // 3. Scroll Zoom (yields to 360-deg ship rotation during attack drag)
            if (!overUI && !attackDragging)
            {
                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    float factor = 1f - Mathf.Sign(scrollY) * zoomSensitivity;
                    _targetDistance = Mathf.Clamp(_targetDistance * factor, minDistance, maxDistance);
                }
            }

            // 4. Focus Selected Fleet (F)
            if (keyboard.fKey.wasPressedThisFrame)
            {
                FocusOnSelection();
            }

            // 5. Smooth Damping
            float t = 1f - Mathf.Exp(-smoothSpeed * Time.deltaTime);
            _currentPivot = Vector3.Lerp(_currentPivot, _targetPivot, t);
            _currentYaw = Mathf.Lerp(_currentYaw, _targetYaw, t);
            _currentPitch = Mathf.Lerp(_currentPitch, _targetPitch, t);
            _currentDistance = Mathf.Lerp(_currentDistance, _targetDistance, t);

            ApplyTransform();
        }

        public void FocusOnPosition(Vector3 worldPos)
        {
            _targetPivot = worldPos;
        }

        public void FocusOnSelection()
        {
            if (fleetController != null && fleetController.TryGetSelectionCenter(out Vector3 center))
            {
                _targetPivot = center;
                return;
            }

            // Fallback to average of all alive player ships
            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int i = 0; i < CombatUnit.AllUnits.Count; i++)
            {
                if (CombatUnit.AllUnits[i].IsPlayerUnit && CombatUnit.AllUnits[i].IsAlive)
                {
                    sum += CombatUnit.AllUnits[i].transform.position;
                    count++;
                }
            }

            _targetPivot = count > 0 ? sum / count : Vector3.zero;
        }

        private void SnapToTargets()
        {
            _currentPivot = _targetPivot;
            _currentYaw = _targetYaw;
            _currentPitch = _targetPitch;
            _currentDistance = _targetDistance;
            ApplyTransform();
        }

        private void ApplyTransform()
        {
            Quaternion rot = Quaternion.Euler(_currentPitch, _currentYaw, 0f);
            transform.rotation = rot;
            transform.position = _currentPivot - (rot * Vector3.forward * _currentDistance);
        }
    }
}