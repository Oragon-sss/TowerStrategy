using UnityEngine;
using UnityEngine.InputSystem;

namespace TowerStrategy.CameraControl
{
    // Strategic camera orbiting a point on the ground.
    // Right mouse drag or Q/E rotates, wheel zooms, WASD or middle mouse drag pans within a radius.
    public class OrbitCamera : MonoBehaviour
    {
        [SerializeField] Vector3 pivot = Vector3.zero;
        [SerializeField] float yaw = 35f;
        [SerializeField] float pitch = 20f;
        [SerializeField] float distance = 100f;

        [Header("Limits")]
        [SerializeField] float minPitch = 8f;
        [SerializeField] float maxPitch = 80f;
        [SerializeField] float minDistance = 20f;
        [SerializeField] float maxDistance = 180f;
        [SerializeField] float panRadius = 70f;

        [Header("Speeds")]
        [SerializeField] float mouseRotateSpeed = 0.2f;
        [SerializeField] float keyRotateSpeed = 90f;
        [SerializeField] float zoomStep = 0.12f;
        [SerializeField] float keyPanSpeed = 45f;
        [SerializeField] float mousePanSpeed = 0.0015f;
        [SerializeField] float smoothing = 12f;

        float targetYaw;
        float targetPitch;
        float targetDistance;
        Vector3 targetPivot;
        Vector2 lastCursor;
        bool hasCursor;

        void Awake() => SetView(yaw, pitch, distance, pivot);

        // Jumps to a view immediately, without smoothing.
        public void SetView(float newYaw, float newPitch, float newDistance, Vector3 newPivot)
        {
            yaw = targetYaw = newYaw;
            pitch = targetPitch = Mathf.Clamp(newPitch, minPitch, maxPitch);
            distance = targetDistance = Mathf.Clamp(newDistance, minDistance, maxDistance);
            pivot = targetPivot = newPivot;
            Apply();
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
            Vector3 forward = heading * Vector3.forward;
            Vector3 right = heading * Vector3.right;

            var mouse = Mouse.current;
            if (mouse != null)
            {
                // Drag amount from how far the cursor moved, not from mouse.delta: the raw delta stays zero in some
                // setups (remote desktop, pen tablets, some editor windows) while the cursor itself moves fine.
                Vector2 cursor = mouse.position.ReadValue();
                Vector2 delta = hasCursor ? cursor - lastCursor : Vector2.zero;
                lastCursor = cursor;
                hasCursor = true;
                if (mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame)
                    delta = Vector2.zero;
                if (mouse.rightButton.isPressed)
                {
                    targetYaw += delta.x * mouseRotateSpeed;
                    targetPitch -= delta.y * mouseRotateSpeed;
                }
                if (mouse.middleButton.isPressed)
                    targetPivot -= (right * delta.x + forward * delta.y) * (distance * mousePanSpeed);

                float scroll = mouse.scroll.ReadValue().y;
                if (scroll != 0f)
                    targetDistance *= 1f - Mathf.Sign(scroll) * zoomStep;
            }

            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.qKey.isPressed) targetYaw += keyRotateSpeed * dt;
                if (keyboard.eKey.isPressed) targetYaw -= keyRotateSpeed * dt;

                Vector2 move = Vector2.zero;
                if (keyboard.wKey.isPressed) move.y += 1f;
                if (keyboard.sKey.isPressed) move.y -= 1f;
                if (keyboard.dKey.isPressed) move.x += 1f;
                if (keyboard.aKey.isPressed) move.x -= 1f;
                targetPivot += (right * move.x + forward * move.y) * (keyPanSpeed * dt * distance / 95f);
            }

            targetPitch = Mathf.Clamp(targetPitch, minPitch, maxPitch);
            targetDistance = Mathf.Clamp(targetDistance, minDistance, maxDistance);
            targetPivot.y = 0f;
            targetPivot = Vector3.ClampMagnitude(targetPivot, panRadius);

            float k = 1f - Mathf.Exp(-smoothing * dt);
            yaw = Mathf.Lerp(yaw, targetYaw, k);
            pitch = Mathf.Lerp(pitch, targetPitch, k);
            distance = Mathf.Lerp(distance, targetDistance, k);
            pivot = Vector3.Lerp(pivot, targetPivot, k);
            Apply();
        }

        void Apply()
        {
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.SetPositionAndRotation(pivot + rotation * new Vector3(0f, 0f, -distance), rotation);
        }
    }
}
