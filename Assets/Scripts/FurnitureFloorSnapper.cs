using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace FloorPlanVR
{
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(XRGrabInteractable))]
    public sealed class FurnitureFloorSnapper : MonoBehaviour
    {
        [Header("Floor & Gravity")]
        [SerializeField] private float fallbackFloorY = 0f;
        [SerializeField] private float snapDistanceFromFloor = 0.65f;
        [SerializeField] private float raycastStartHeight = 1.5f;
        [SerializeField] private float raycastMaxDistance = 5f;
        [SerializeField] private LayerMask floorMask = ~0;
        [SerializeField] private bool keepUprightWhileGrabbed = true;

        [Header("Wall Snap")]
        [SerializeField] private bool snapToWallWhenNear = true;
        [SerializeField] private float snapDistanceFromWall = 0.25f;

        [Header("Scale Controls (B: Grow / A: Shrink)")]
        [SerializeField] private InputActionProperty scaleUpAction;   // B button (Right Secondary)
        [SerializeField] private InputActionProperty scaleDownAction; // A button (Right Primary)
        [SerializeField] private bool enableKeyboardFallback = true;
        [SerializeField] private float scaleStep = 0.05f;
        [SerializeField] private float minScale = 0.1f;
        [SerializeField] private float maxScale = 5f;

        [Header("Placement Ghost Preview")]
        [SerializeField] private bool showPlacementGhost = true;
        [SerializeField] private Color ghostColor = new Color(0.35f, 0.80f, 1.0f, 0.35f);

        private sealed class GhostPartBinding
        {
            public Transform GhostPart;
            public Transform SourceMeshTransform;
        }

        private Rigidbody rb;
        private XRGrabInteractable grabInteractable;
        private XRBaseInteractable.MovementType originalMovementType;
        private float currentYaw;
        private IReadOnlyList<EditableWall> walls;

        private GameObject ghostObject;
        private readonly List<Material> ghostMaterials = new List<Material>();
        private readonly List<GhostPartBinding> ghostParts = new List<GhostPartBinding>();

        public void SetFloorHeight(float floorY)
        {
            fallbackFloorY = floorY;
        }

        public void SetReferenceWalls(IReadOnlyList<EditableWall> referenceWalls)
        {
            walls = referenceWalls;
        }

        public void ConfigureGrabDefaults(float mass, XRBaseInteractable.MovementType defaultMovementType)
        {
            if (rb == null)
                rb = GetComponent<Rigidbody>();
            if (grabInteractable == null)
                grabInteractable = GetComponent<XRGrabInteractable>();

            rb.mass = Mathf.Max(0.1f, mass);
            rb.useGravity = true;
            rb.isKinematic = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            originalMovementType = defaultMovementType;
            grabInteractable.movementType = defaultMovementType;
        }

        public void ConfigureSnapSettings(
            float floorSnapDistance,
            bool keepUpright,
            bool wallSnapEnabled,
            float wallSnapDistance,
            bool showGhost,
            Color previewGhostColor)
        {
            snapDistanceFromFloor = floorSnapDistance;
            keepUprightWhileGrabbed = keepUpright;
            snapToWallWhenNear = wallSnapEnabled;
            snapDistanceFromWall = wallSnapDistance;
            showPlacementGhost = showGhost;
            ghostColor = previewGhostColor;
            SyncGhostColor();
        }

        public void ConfigureScaleActions(InputActionProperty growAction, InputActionProperty shrinkAction, float step)
        {
            UnregisterScaleActions();
            scaleUpAction = growAction;
            scaleDownAction = shrinkAction;
            scaleStep = Mathf.Max(0.001f, step);
            if (isActiveAndEnabled)
                RegisterScaleActions();
        }

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            grabInteractable = GetComponent<XRGrabInteractable>();
            originalMovementType = grabInteractable != null
                ? grabInteractable.movementType
                : XRBaseInteractable.MovementType.VelocityTracking;
            currentYaw = transform.eulerAngles.y;
        }

        private void OnEnable()
        {
            if (grabInteractable != null)
            {
                grabInteractable.selectEntered.AddListener(OnGrabbed);
                grabInteractable.selectExited.AddListener(OnReleased);
            }

            RegisterScaleActions();
        }

        private void OnDisable()
        {
            if (grabInteractable != null)
            {
                grabInteractable.selectEntered.RemoveListener(OnGrabbed);
                grabInteractable.selectExited.RemoveListener(OnReleased);
            }

            UnregisterScaleActions();
            SetGhostActive(false);
        }

        private void OnDestroy()
        {
            DestroyGhost();
        }

        private void RegisterScaleActions()
        {
            if (scaleUpAction.action != null)
            {
                scaleUpAction.action.Enable();
                scaleUpAction.action.performed += OnScaleUpPerformed;
            }

            if (scaleDownAction.action != null)
            {
                scaleDownAction.action.Enable();
                scaleDownAction.action.performed += OnScaleDownPerformed;
            }
        }

        private void UnregisterScaleActions()
        {
            if (scaleUpAction.action != null)
                scaleUpAction.action.performed -= OnScaleUpPerformed;

            if (scaleDownAction.action != null)
                scaleDownAction.action.performed -= OnScaleDownPerformed;
        }

        private void OnScaleUpPerformed(InputAction.CallbackContext context)
        {
            Debug.Log($"[FurnitureFloorSnapper] scaleUpAction performed on {gameObject.name}, isSelected={grabInteractable?.isSelected}", this);
            AdjustHeldScale(scaleStep);
        }

        private void OnScaleDownPerformed(InputAction.CallbackContext context)
        {
            Debug.Log($"[FurnitureFloorSnapper] scaleDownAction performed on {gameObject.name}, isSelected={grabInteractable?.isSelected}", this);
            AdjustHeldScale(-scaleStep);
        }

        private void AdjustHeldScale(float delta)
        {
            if (grabInteractable == null || !grabInteractable.isSelected)
            {
                Debug.Log($"[FurnitureFloorSnapper] AdjustHeldScale skipped (isSelected={grabInteractable?.isSelected}) on {gameObject.name}", this);
                return;
            }

            Vector3 before = transform.localScale;
            Vector3 s = before;
            float clampedMin = Mathf.Max(0.01f, minScale);
            float clampedMax = Mathf.Max(clampedMin, maxScale);

            s.x = Mathf.Clamp(s.x + delta, clampedMin, clampedMax);
            s.y = Mathf.Clamp(s.y + delta, clampedMin, clampedMax);
            s.z = Mathf.Clamp(s.z + delta, clampedMin, clampedMax);
            transform.localScale = s;
            Physics.SyncTransforms();

            Debug.Log($"[FurnitureFloorSnapper] {gameObject.name} scale: {before} -> {transform.localScale}", this);

            float floorY = ResolveFloorHeight();
            float bottomY = GetLowestBoundY();
            bool nearFloor = (bottomY - floorY) <= snapDistanceFromFloor;
            if (nearFloor)
                SnapBottomToY(floorY, bottomY);

            UpdatePlacementGhost(floorY, nearFloor);
        }

        private void OnGrabbed(SelectEnterEventArgs args)
        {
            if (grabInteractable != null)
                originalMovementType = grabInteractable.movementType;

            currentYaw = transform.eulerAngles.y;
            if (keepUprightWhileGrabbed)
                transform.rotation = Quaternion.Euler(0f, currentYaw, 0f);

            if (snapToWallWhenNear)
                SnapToNearbyWallIfNear();

            float floorY = ResolveFloorHeight();
            float bottomY = GetLowestBoundY();
            bool nearFloor = (bottomY - floorY) <= snapDistanceFromFloor;
            UpdateGrabPhysics(nearFloor);

            if (showPlacementGhost)
            {
                EnsureGhost();
                UpdatePlacementGhost(floorY, nearFloor);
            }
        }

        private void OnReleased(SelectExitEventArgs args)
        {
            if (keepUprightWhileGrabbed)
                transform.rotation = Quaternion.Euler(0f, currentYaw, 0f);

            if (snapToWallWhenNear)
                SnapToNearbyWallIfNear();

            float floorY = ResolveFloorHeight();
            float bottomY = GetLowestBoundY();
            bool nearFloor = (bottomY - floorY) <= snapDistanceFromFloor;

            if (nearFloor)
            {
                SnapBottomToY(floorY, bottomY);
                rb.useGravity = false;
                rb.isKinematic = true;
            }
            else
            {
                rb.isKinematic = false;
                rb.useGravity = true;
            }

            if (grabInteractable != null)
                grabInteractable.movementType = originalMovementType;

            SetGhostActive(false);
        }

        private void LateUpdate()
        {
            if (grabInteractable == null || !grabInteractable.isSelected)
            {
                SetGhostActive(false);
                return;
            }

            if (enableKeyboardFallback)
            {
                Keyboard kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.nKey.wasPressedThisFrame)
                    {
                        Debug.Log($"[FurnitureFloorSnapper] Keyboard N pressed on {gameObject.name}", this);
                        AdjustHeldScale(scaleStep);
                    }
                    if (kb.bKey.wasPressedThisFrame)
                    {
                        Debug.Log($"[FurnitureFloorSnapper] Keyboard B pressed on {gameObject.name}", this);
                        AdjustHeldScale(-scaleStep);
                    }
                }
                else
                {
                    Debug.LogWarning("[FurnitureFloorSnapper] Keyboard.current is null", this);
                }
            }

            currentYaw = transform.eulerAngles.y;
            if (keepUprightWhileGrabbed)
                transform.rotation = Quaternion.Euler(0f, currentYaw, 0f);

            if (snapToWallWhenNear)
                SnapToNearbyWallIfNear();

            float floorY = ResolveFloorHeight();
            float bottomY = GetLowestBoundY();
            bool nearFloor = (bottomY - floorY) <= snapDistanceFromFloor;

            UpdateGrabPhysics(nearFloor);

            if (nearFloor)
                SnapBottomToY(floorY, bottomY);

            UpdatePlacementGhost(floorY, nearFloor);
        }

        private void UpdateGrabPhysics(bool nearFloor)
        {
            if (nearFloor)
            {
                rb.useGravity = false;
                rb.isKinematic = true;
                if (grabInteractable != null)
                    grabInteractable.movementType = XRBaseInteractable.MovementType.Instantaneous;
            }
            else
            {
                rb.isKinematic = false;
                rb.useGravity = true;
                if (grabInteractable != null)
                    grabInteractable.movementType = originalMovementType;
            }
        }

        private void SnapToNearbyWallIfNear()
        {
            if (walls == null || walls.Count == 0)
                return;

            if (!TryGetHorizontalBounds(out Bounds itemBounds))
                return;

            float bestGap = float.MaxValue;
            Bounds bestWallBounds = default;
            bool foundWall = false;

            for (int i = 0; i < walls.Count; i++)
            {
                EditableWall wall = walls[i];
                if (wall == null)
                    continue;

                var wallRenderer = wall.GetComponent<Renderer>();
                if (wallRenderer == null)
                    continue;

                Bounds wb = wallRenderer.bounds;

                bool overlapsX = itemBounds.max.x >= wb.min.x - snapDistanceFromWall &&
                                 itemBounds.min.x <= wb.max.x + snapDistanceFromWall;
                bool overlapsZ = itemBounds.max.z >= wb.min.z - snapDistanceFromWall &&
                                 itemBounds.min.z <= wb.max.z + snapDistanceFromWall;
                if (!overlapsX || !overlapsZ)
                    continue;

                float dx = Mathf.Max(0f, Mathf.Max(wb.min.x - itemBounds.max.x, itemBounds.min.x - wb.max.x));
                float dz = Mathf.Max(0f, Mathf.Max(wb.min.z - itemBounds.max.z, itemBounds.min.z - wb.max.z));
                float gap = Mathf.Max(dx, dz);

                if (gap <= snapDistanceFromWall && gap < bestGap)
                {
                    bestGap = gap;
                    bestWallBounds = wb;
                    foundWall = true;
                }
            }

            if (!foundWall)
                return;

            float snappedYaw = Mathf.Round(transform.eulerAngles.y / 90f) * 90f;
            currentYaw = snappedYaw;
            transform.rotation = Quaternion.Euler(0f, snappedYaw, 0f);
            Physics.SyncTransforms();

            if (!TryGetHorizontalBounds(out itemBounds))
                return;

            float wallSizeX = bestWallBounds.size.x;
            float wallSizeZ = bestWallBounds.size.z;
            Vector3 pos = transform.position;
            const float epsilon = 0.002f;

            if (wallSizeX <= wallSizeZ)
            {
                float distToLeftFace = Mathf.Abs(itemBounds.max.x - bestWallBounds.min.x);
                float distToRightFace = Mathf.Abs(bestWallBounds.max.x - itemBounds.min.x);
                if (distToLeftFace <= distToRightFace)
                    pos.x += (bestWallBounds.min.x - epsilon) - itemBounds.max.x;
                else
                    pos.x += (bestWallBounds.max.x + epsilon) - itemBounds.min.x;
            }
            else
            {
                float distToFrontFace = Mathf.Abs(itemBounds.max.z - bestWallBounds.min.z);
                float distToBackFace = Mathf.Abs(bestWallBounds.max.z - itemBounds.min.z);
                if (distToFrontFace <= distToBackFace)
                    pos.z += (bestWallBounds.min.z - epsilon) - itemBounds.max.z;
                else
                    pos.z += (bestWallBounds.max.z + epsilon) - itemBounds.min.z;
            }

            transform.position = pos;
            Physics.SyncTransforms();
        }

        private void SnapBottomToY(float floorY, float bottomY)
        {
            float deltaY = floorY - bottomY;
            Vector3 pos = transform.position;
            pos.y += deltaY;
            transform.position = pos;
            Physics.SyncTransforms();
        }

        private float ResolveFloorHeight()
        {
            Vector3 origin = new Vector3(transform.position.x, transform.position.y + raycastStartHeight, transform.position.z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, raycastMaxDistance, floorMask, QueryTriggerInteraction.Ignore);

            float bestFloorY = fallbackFloorY;
            float highestHitY = float.NegativeInfinity;

            for (int i = 0; i < hits.Length; i++)
            {
                Transform hitTransform = hits[i].transform;
                if (hitTransform == transform || hitTransform.IsChildOf(transform))
                    continue;
                if (hitTransform.GetComponentInParent<XRGrabInteractable>() != null)
                    continue;

                if (hitTransform.name.Contains("Floor") && hits[i].point.y > highestHitY)
                {
                    highestHitY = hits[i].point.y;
                    bestFloorY = hits[i].point.y;
                }
            }

            return highestHitY > float.NegativeInfinity ? bestFloorY : fallbackFloorY;
        }

        private float GetLowestBoundY()
        {
            bool hasBounds = false;
            float minY = float.PositiveInfinity;

            Renderer[] renderers = GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!renderers[i].enabled)
                    continue;
                minY = Mathf.Min(minY, renderers[i].bounds.min.y);
                hasBounds = true;
            }

            if (!hasBounds)
            {
                Collider[] colliders = GetComponentsInChildren<Collider>();
                for (int i = 0; i < colliders.Length; i++)
                {
                    if (!colliders[i].enabled)
                        continue;
                    minY = Mathf.Min(minY, colliders[i].bounds.min.y);
                    hasBounds = true;
                }
            }

            return hasBounds ? minY : transform.position.y;
        }

        private bool TryGetHorizontalBounds(out Bounds result)
        {
            result = default;
            bool initialized = false;

            Renderer[] renderers = GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                if (!renderers[i].enabled)
                    continue;
                if (!initialized)
                {
                    result = renderers[i].bounds;
                    initialized = true;
                }
                else
                {
                    result.Encapsulate(renderers[i].bounds);
                }
            }

            if (initialized)
                return true;

            Collider[] colliders = GetComponentsInChildren<Collider>();
            for (int i = 0; i < colliders.Length; i++)
            {
                if (!colliders[i].enabled)
                    continue;
                if (!initialized)
                {
                    result = colliders[i].bounds;
                    initialized = true;
                }
                else
                {
                    result.Encapsulate(colliders[i].bounds);
                }
            }

            return initialized;
        }

        private void EnsureGhost()
        {
            if (ghostObject != null)
            {
                SyncGhostColor();
                SetGhostActive(true);
                return;
            }

            var ghostRoot = new GameObject($"{gameObject.name}_PlacementGhost");
            ghostRoot.transform.SetParent(null, true);
            ghostParts.Clear();
            ghostMaterials.Clear();

            MeshFilter[] meshFilters = GetComponentsInChildren<MeshFilter>();
            for (int i = 0; i < meshFilters.Length; i++)
            {
                MeshFilter mf = meshFilters[i];
                if (mf == null || mf.sharedMesh == null)
                    continue;

                var part = new GameObject(mf.gameObject.name);
                part.transform.SetParent(ghostRoot.transform, true);

                var ghostMf = part.AddComponent<MeshFilter>();
                ghostMf.sharedMesh = mf.sharedMesh;

                var ghostMr = part.AddComponent<MeshRenderer>();
                ghostMr.shadowCastingMode = ShadowCastingMode.Off;
                ghostMr.receiveShadows = false;

                var srcRenderer = mf.GetComponent<Renderer>();
                int matCount = (srcRenderer != null && srcRenderer.sharedMaterials.Length > 0)
                    ? srcRenderer.sharedMaterials.Length
                    : 1;

                var mats = new Material[matCount];
                for (int m = 0; m < matCount; m++)
                {
                    Material mat = CreateTransparentGhostMaterial();
                    mats[m] = mat;
                    ghostMaterials.Add(mat);
                }
                ghostMr.sharedMaterials = mats;

                ghostParts.Add(new GhostPartBinding
                {
                    GhostPart = part.transform,
                    SourceMeshTransform = mf.transform
                });
            }

            ghostObject = ghostRoot;
            SetGhostActive(true);
        }

        private Material CreateTransparentGhostMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            var mat = new Material(shader);

            if (mat.HasProperty("_Surface"))
                mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend"))
                mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_ZWrite"))
                mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", ghostColor);
            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", ghostColor);

            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }

        private void SyncGhostColor()
        {
            for (int i = 0; i < ghostMaterials.Count; i++)
            {
                Material mat = ghostMaterials[i];
                if (mat == null)
                    continue;
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", ghostColor);
                if (mat.HasProperty("_Color"))
                    mat.SetColor("_Color", ghostColor);
            }
        }

        private void UpdatePlacementGhost(float floorY, bool nearFloor)
        {
            if (!showPlacementGhost || ghostObject == null)
                return;

            SyncGhostColor();
            SetGhostActive(true);

            Transform srcRoot = transform;
            Transform dstRoot = ghostObject.transform;

            Vector3 predictedPos = srcRoot.position;
            if (nearFloor)
            {
                float bottomY = GetLowestBoundY();
                predictedPos.y += (floorY - bottomY);
            }

            dstRoot.SetPositionAndRotation(predictedPos, srcRoot.rotation);
            dstRoot.localScale = Vector3.one;

            Matrix4x4 ghostRootMatrix = Matrix4x4.TRS(predictedPos, srcRoot.rotation, Vector3.one);
            for (int i = 0; i < ghostParts.Count; i++)
            {
                GhostPartBinding binding = ghostParts[i];
                if (binding.GhostPart == null || binding.SourceMeshTransform == null)
                    continue;

                Matrix4x4 localToSrcRoot = srcRoot.worldToLocalMatrix * binding.SourceMeshTransform.localToWorldMatrix;
                Matrix4x4 targetWorldMatrix = ghostRootMatrix * localToSrcRoot;

                binding.GhostPart.position = targetWorldMatrix.GetColumn(3);
                binding.GhostPart.rotation = targetWorldMatrix.rotation;
                binding.GhostPart.localScale = targetWorldMatrix.lossyScale;
            }
        }

        private void SetGhostActive(bool active)
        {
            if (ghostObject != null && ghostObject.activeSelf != active)
                ghostObject.SetActive(active);
        }

        private void DestroyGhost()
        {
            for (int i = 0; i < ghostMaterials.Count; i++)
            {
                if (ghostMaterials[i] != null)
                    Destroy(ghostMaterials[i]);
            }
            ghostMaterials.Clear();
            ghostParts.Clear();

            if (ghostObject != null)
            {
                Destroy(ghostObject);
                ghostObject = null;
            }
        }
    }
}