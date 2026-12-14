using UnityEngine;

namespace FloorPlanVR
{
    internal sealed class FloorPlanWalkthrough : MonoBehaviour
    {
        private const float WalkSpeed = 2.5f;
        private CharacterController body;
        private Camera eye;
        private Camera overview;
        private GameObject ceiling;
        private Vector3 spawn;
        private float pitch;
        private float yaw;
        private float fallSpeed;
        private bool capturedPointer;

        internal void Initialize(Camera overview, GameObject ceiling, Vector3 spawn, float roomHeight)
        {
            this.overview = overview;
            this.ceiling = ceiling;
            this.spawn = spawn;
            transform.position = spawn;

            float bodyHeight = Mathf.Min(1.8f, roomHeight - 0.1f);
            body = gameObject.AddComponent<CharacterController>();
            body.height = bodyHeight;
            body.radius = 0.24f;
            body.center = Vector3.up * (bodyHeight * 0.5f);
            body.stepOffset = 0.15f;
            body.minMoveDistance = 0f;

            eye = new GameObject("Eye Level Camera").AddComponent<Camera>();
            eye.transform.SetParent(transform, false);
            eye.transform.localPosition = Vector3.up * Mathf.Min(1.63f, bodyHeight - 0.12f);
            eye.fieldOfView = 65f;
            eye.nearClipPlane = 0.05f;
            eye.clearFlags = overview.clearFlags;
            eye.backgroundColor = overview.backgroundColor;
            SetOverview(false);
        }

        private void Update()
        {
            if (eye == null)
                return;
            if (Input.GetKeyDown(KeyCode.Tab))
                SetOverview(!overview.enabled);
            if (overview.enabled)
                return;

            if (Input.GetKeyDown(KeyCode.Escape))
                ReleasePointer();
            else if (Input.GetMouseButtonDown(0))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                capturedPointer = true;
            }

            Vector3 movement = Vector3.zero;
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                yaw += 2.5f * Input.GetAxisRaw("Mouse X");
                pitch = Mathf.Clamp(pitch - 2.5f * Input.GetAxisRaw("Mouse Y"), -80f, 80f);
                transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                eye.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);

                var input = new Vector3(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
                movement = transform.TransformDirection(Vector3.ClampMagnitude(input, 1f)) * WalkSpeed;
            }
            fallSpeed = body.isGrounded ? -1f : fallSpeed - 12f * Time.deltaTime;
            movement.y = fallSpeed;
            body.Move(movement * Time.deltaTime);

            if (transform.position.y < spawn.y - 2f)
            {
                body.enabled = false;
                transform.position = spawn;
                body.enabled = true;
                fallSpeed = 0f;
            }
        }

        private void SetOverview(bool active)
        {
            overview.enabled = active;
            eye.enabled = !active;
            ceiling.SetActive(!active);
            if (active)
                ReleasePointer();
        }

        private void OnDisable() => ReleasePointer();

        private void ReleasePointer()
        {
            if (!capturedPointer)
                return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            capturedPointer = false;
        }
    }
}
