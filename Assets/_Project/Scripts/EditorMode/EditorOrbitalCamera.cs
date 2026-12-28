using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using VoxelStarship.UI;

namespace VoxelStarship.EditorMode
{
    [RequireComponent(typeof(Camera))]
    public class EditorOrbitalCamera : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private ShipGrid shipGrid;

        [Header("Orbit & Zoom")]
        [SerializeField] private float orbitSensitivity = 0.25f;
        [SerializeField] private float panSensitivity = 0.002f;
        [SerializeField] private float keyboardPanSpeed = 16f;
        [SerializeField] private float zoomSensitivity = 0.12f;
        [SerializeField] private float minDistance = 3f;
        [SerializeField] private float maxDistance = 280f;
        [SerializeField] private float minPitch = -85f;
        [SerializeField] private float maxPitch = 85f;

        [Header("Smoothing")]
        [SerializeField] private float smoothSpeed = 14f;

        private Vector3 _targetPivot = Vector3.zero;
        private Vector3 _currentPivot = Vector3.zero;
        private float _targetYaw = 35f;
        private float _currentYaw = 35f;
        private float _targetPitch = 25f;
        private float _currentPitch = 25f;
        private float _targetDistance = 14f;
        private float _currentDistance = 14f;

        private bool _isPointerDragging;

        private void Start()
        {
            SnapToTargets();
        }

        private void LateUpdate()
        {
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            if (mouse == null || keyboard == null) return;

            Vector2 mousePos = mouse.position.ReadValue();
            bool overUI = (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                          || ShipEditorHUD.IsPointerOverUI(mousePos);

            bool rmbPressed = mouse.rightButton.wasPressedThisFrame;
            bool mmbPressed = mouse.middleButton.wasPressedThisFrame;

            if ((rmbPressed || mmbPressed) && !overUI)
            {
                _isPointerDragging = true;
            }

            bool dragHeld = mouse.rightButton.isPressed || mouse.middleButton.isPressed;
            if (!dragHeld)
            {
                _isPointerDragging = false;
            }

            if (_isPointerDragging && dragHeld)
            {
                Vector2 delta = mouse.delta.ReadValue();
                bool shiftHeld = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;

                if (shiftHeld)
                {
                    float scale = _currentDistance * panSensitivity;
                    _targetPivot -= transform.right * (delta.x * scale);
                    _targetPivot -= transform.up * (delta.y * scale);
                }
                else
                {
                    _targetYaw += delta.x * orbitSensitivity;
                    _targetPitch = Mathf.Clamp(_targetPitch - delta.y * orbitSensitivity, minPitch, maxPitch);
                }
            }

            float dt = Time.unscaledDeltaTime;
            if (!ShipEditorHUD.IsAnyTextFieldFocused)
            {
                Vector3 moveInput = Vector3.zero;
                if (keyboard.wKey.isPressed) moveInput.z += 1f;
                if (keyboard.sKey.isPressed) moveInput.z -= 1f;
                if (keyboard.dKey.isPressed) moveInput.x += 1f;
                if (keyboard.aKey.isPressed) moveInput.x -= 1f;
                if (keyboard.eKey.isPressed) moveInput.y += 1f;
                if (keyboard.qKey.isPressed) moveInput.y -= 1f;

                if (moveInput.sqrMagnitude > 0.001f)
                {
                    Vector3 forwardFlat = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                    if (forwardFlat.sqrMagnitude < 0.001f) forwardFlat = Vector3.forward;
                    Vector3 rightFlat = transform.right;

                    Vector3 worldMove = forwardFlat * moveInput.z + rightFlat * moveInput.x + Vector3.up * moveInput.y;
                    float speedScale = Mathf.Lerp(0.6f, 6.0f, Mathf.InverseLerp(minDistance, maxDistance, _currentDistance));
                    _targetPivot += worldMove * (keyboardPanSpeed * speedScale * dt);
                }

                if (keyboard.fKey.wasPressedThisFrame)
                {
                    FocusOnShip();
                }
            }

            if (!overUI)
            {
                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    float zoomFactor = 1f - Mathf.Sign(scrollY) * zoomSensitivity;
                    _targetDistance = Mathf.Clamp(_targetDistance * zoomFactor, minDistance, maxDistance);
                }
            }

            float t = 1f - Mathf.Exp(-smoothSpeed * dt);
            _currentPivot = Vector3.Lerp(_currentPivot, _targetPivot, t);
            _currentYaw = Mathf.Lerp(_currentYaw, _targetYaw, t);
            _currentPitch = Mathf.Lerp(_currentPitch, _targetPitch, t);
            _currentDistance = Mathf.Lerp(_currentDistance, _targetDistance, t);

            ApplyCameraTransform();
        }

        public void FocusOnShip()
        {
            _targetPivot = shipGrid != null ? shipGrid.CalculateCenterOfMass() : Vector3.zero;
        }

        private void SnapToTargets()
        {
            _currentPivot = _targetPivot;
            _currentYaw = _targetYaw;
            _currentPitch = _targetPitch;
            _currentDistance = _targetDistance;
            ApplyCameraTransform();
        }

        private void ApplyCameraTransform()
        {
            Quaternion rot = Quaternion.Euler(_currentPitch, _currentYaw, 0f);
            transform.rotation = rot;
            transform.position = _currentPivot - (rot * Vector3.forward * _currentDistance);
        }
    }
}