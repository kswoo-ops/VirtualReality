using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

namespace FloorPlanVR
{
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(XRGrabInteractable))]
    public sealed class FurnitureFloorSnapper : MonoBehaviour, IXRGrabTransformer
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
        private float currentYaw;
        private float turned; // added by the turn button while held
        private static readonly HashSet<FurnitureFloorSnapper> held = new HashSet<FurnitureFloorSnapper>();

        public static bool AnyHeld => held.Count > 0;

        // The information HUD reads the piece currently held without changing its grab transformer.
        public static GameObject HeldFurniture
        {
            get
            {
                foreach (FurnitureFloorSnapper piece in held)
                    if (piece != null && piece.grabInteractable != null && piece.grabInteractable.isSelected)
                        return piece.gameObject;
                return null;
            }
        }

        // Holding: the toolkit asks for the target pose, and all snapping happens on that pose before it is applied.
        // Moving the object afterwards instead would fight the toolkit every frame, which looks like fluttering.
        private const float FollowTime = 0.10f;
        private Pose heldPose, heldGoal;
        private bool heldNearFloor;
        private readonly FurnitureWallGuard guard = new FurnitureWallGuard();
        private IReadOnlyList<EditableWall> walls;

        // Reused every frame while a piece is held, so holding creates no garbage.
        private static readonly RaycastHit[] floorHits = new RaycastHit[32];
        private static readonly List<Renderer> renderers = new List<Renderer>();
        private static readonly List<Collider> colliders = new List<Collider>();
        private readonly Dictionary<Transform, bool> floorObjects = new Dictionary<Transform, bool>(); // reading a name creates a string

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
            rb.interpolation = RigidbodyInterpolation.None; // it would pull a held piece back toward older positions
            rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

            grabInteractable.movementType = defaultMovementType;
            grabInteractable.throwOnDetach = false;
            // Keep the piece where it was touched instead of pulling its center to the hand.
            grabInteractable.useDynamicAttach = true;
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
            currentYaw = transform.eulerAngles.y;

            // The general transformer follows the hand, then this component corrects the result.
            var follow = GetComponent<XRGeneralGrabTransformer>();
            if (follow == null)
                follow = gameObject.AddComponent<XRGeneralGrabTransformer>();
            grabInteractable.AddSingleGrabTransformer(follow);
            grabInteractable.AddSingleGrabTransformer(this);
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

            held.Remove(this);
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
            AdjustHeldScale(scaleStep);
        }

        private void OnScaleDownPerformed(InputAction.CallbackContext context)
        {
            AdjustHeldScale(-scaleStep);
        }

        private void AdjustHeldScale(float delta)
        {
            if (grabInteractable == null || !grabInteractable.isSelected)
                return; // every piece hears the buttons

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
            {
                SnapBottomToY(floorY, bottomY);
                heldPose.position.y = transform.position.y;
            }

            UpdatePlacementGhost(floorY);
        }

        private void OnGrabbed(SelectEnterEventArgs args)
        {
            held.Add(this);
            turned = 0f;
            currentYaw = transform.eulerAngles.y;
            floorObjects.Clear();
            if (keepUprightWhileGrabbed)
                transform.rotation = Quaternion.Euler(0f, currentYaw, 0f);
            heldPose = new Pose(transform.position, transform.rotation);
            heldNearFloor = (GetLowestBoundY() - ResolveFloorHeight()) <= snapDistanceFromFloor;
            guard.Prepare(walls, transform);
            heldGoal = heldPose;

            if (showPlacementGhost)
            {
                EnsureGhost();
                UpdatePlacementGhost(ResolveFloorHeight());
            }
        }

        bool IXRGrabTransformer.canProcess => isActiveAndEnabled;
        void IXRGrabTransformer.OnLink(XRGrabInteractable grab) { }
        void IXRGrabTransformer.OnGrab(XRGrabInteractable grab) { }
        void IXRGrabTransformer.OnGrabCountChanged(XRGrabInteractable grab, Pose targetPose, Vector3 localScale) { }
        void IXRGrabTransformer.OnUnlink(XRGrabInteractable grab) { }

        void IXRGrabTransformer.Process(XRGrabInteractable grab, XRInteractionUpdateOrder.UpdatePhase updatePhase,
            ref Pose targetPose, ref Vector3 localScale)
        {
            localScale = transform.localScale; // the scale buttons change it directly
            if (updatePhase == XRInteractionUpdateOrder.UpdatePhase.Dynamic)
            {
                Pose goal = heldGoal = SnappedPose(targetPose);
                // Ease toward the goal. This hides hand tremor and turns every snap into a short glide.
                float share = 1f - Mathf.Exp(-Time.deltaTime / FollowTime);
                heldPose = Reachable(heldPose, new Pose(Vector3.Lerp(heldPose.position, goal.position, share),
                    Quaternion.Slerp(heldPose.rotation, goal.rotation, share)));
            }
            targetPose = heldPose; // the same pose again just before rendering
        }

        // The straight line to the goal can cut through the end of a wall, and a turning piece needs more room.
        // Without that room it keeps its direction, then its height, and at last it stays where it is.
        private Pose Reachable(Pose from, Pose to)
        {
            Vector2 start = FurnitureWallGuard.Flat(from.position), end = FurnitureWallGuard.Flat(to.position), place = start;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Quaternion rotation = attempt == 0 ? to.rotation : from.rotation;
                float y = attempt < 2 ? to.position.y : from.position.y;
                if (guard.TrySweep(start, end, rotation.eulerAngles.y, Top(y), out place))
                    return new Pose(new Vector3(place.x, y, place.y), rotation);
            }
            // A piece that was already stuck in a wall may move, otherwise it could never get out.
            return guard.Touches(start, from.rotation.eulerAngles.y, Top(from.position.y))
                ? new Pose(new Vector3(place.x, from.position.y, place.y), from.rotation) : from;
        }

        private float Top(float y) => y + (TryGetComponent(out BoxCollider box) ? box.size.y * transform.lossyScale.y : 0f);

        // Where the piece belongs for this hand pose: upright, never inside or behind a wall,
        // flush against a wall that is near, and on the floor when low enough.
        private Pose SnappedPose(Pose hand)
        {
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;

            Vector3 forward = Vector3.ProjectOnPlane(hand.rotation * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude > 0.01f)
                currentYaw = Quaternion.LookRotation(forward).eulerAngles.y + turned;

            float yaw = currentYaw;
            Vector2 wanted = FurnitureWallGuard.Flat(hand.position), place = wanted;
            if (guard.Usable)
            {
                guard.ReadSize(transform);
                float top = Top(heldPose.position.y);
                place = guard.Sweep(FurnitureWallGuard.Flat(heldPose.position), wanted, heldPose.rotation.eulerAngles.y, top);
                Vector2 loose = place;
                if (snapToWallWhenNear)
                    place = guard.PushOut(guard.Attach(place, wanted, currentYaw, ref yaw, snapDistanceFromWall * 0.6f, snapDistanceFromWall), yaw, top);
                if (!guard.Fits(loose, place, yaw, top))
                {
                    guard.Detach(); // no room to stand against that wall
                    place = loose;
                    yaw = currentYaw;
                }
                currentYaw = yaw;
            }

            // The checks below measure the real object, so it stands at the candidate pose for a moment.
            transform.SetPositionAndRotation(new Vector3(place.x, hand.position.y, place.y),
                keepUprightWhileGrabbed ? Quaternion.Euler(0f, yaw, 0f) : hand.rotation);
            float floorY = ResolveFloorHeight();
            float bottomY = GetLowestBoundY();
            // Once down, it takes a clearly higher hand to lift it again. Without this it would flip at the limit.
            heldNearFloor = bottomY - floorY <= snapDistanceFromFloor + (heldNearFloor ? 0.15f : 0f);
            if (heldNearFloor)
                SnapBottomToY(floorY, bottomY);

            var goal = new Pose(transform.position, transform.rotation);
            transform.SetPositionAndRotation(position, rotation);
            return goal;
        }

        private void OnReleased(SelectExitEventArgs args)
        {
            held.Remove(this);
            // Finish the glide: a piece that was on its way to a wall ends flush against it.
            Pose end = Reachable(heldPose, new Pose(new Vector3(heldGoal.position.x, heldPose.position.y, heldGoal.position.z), heldGoal.rotation));
            transform.SetPositionAndRotation(new Vector3(end.position.x, transform.position.y, end.position.z), end.rotation);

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

            SetGhostActive(false);
        }

        private void LateUpdate()
        {
            if (grabInteractable == null || !grabInteractable.isSelected)
            {
                SetGhostActive(false);
                RestWhenLanded();
                return;
            }

            if (ControllerInput.Turn.WasPressedThisFrame())
                turned = Mathf.Repeat(turned + 90f, 360f);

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
            }

            UpdatePlacementGhost(ResolveFloorHeight());
        }

        // A piece that was let go in the air falls. On the floor it is fixed again, so nothing can push it around.
        private void RestWhenLanded()
        {
            if (rb == null || rb.isKinematic || rb.linearVelocity.sqrMagnitude > 0.01f)
                return;
            float bottomY = GetLowestBoundY();
            float floorY = ResolveFloorHeight();
            if (Mathf.Abs(bottomY - floorY) > 0.02f)
                return;
            SnapBottomToY(floorY, bottomY);
            rb.useGravity = false;
            rb.isKinematic = true;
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
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, floorHits, raycastMaxDistance, floorMask, QueryTriggerInteraction.Ignore);

            float bestFloorY = fallbackFloorY;
            float highestHitY = float.NegativeInfinity;

            for (int i = 0; i < count; i++)
            {
                Transform hitTransform = floorHits[i].transform;
                if (hitTransform == transform || hitTransform.IsChildOf(transform))
                    continue;
                if (hitTransform.GetComponentInParent<XRGrabInteractable>() != null)
                    continue;

                if (!floorObjects.TryGetValue(hitTransform, out bool isFloor))
                    floorObjects[hitTransform] = isFloor = hitTransform.name.Contains("Floor");
                if (isFloor && floorHits[i].point.y > highestHitY)
                {
                    highestHitY = floorHits[i].point.y;
                    bestFloorY = floorHits[i].point.y;
                }
            }

            return highestHitY > float.NegativeInfinity ? bestFloorY : fallbackFloorY;
        }

        private float GetLowestBoundY()
        {
            bool hasBounds = false;
            float minY = float.PositiveInfinity;

            GetComponentsInChildren(renderers);
            for (int i = 0; i < renderers.Count; i++)
            {
                if (!renderers[i].enabled)
                    continue;
                minY = Mathf.Min(minY, renderers[i].bounds.min.y);
                hasBounds = true;
            }

            if (!hasBounds)
            {
                GetComponentsInChildren(colliders);
                for (int i = 0; i < colliders.Count; i++)
                {
                    if (!colliders[i].enabled)
                        continue;
                    minY = Mathf.Min(minY, colliders[i].bounds.min.y);
                    hasBounds = true;
                }
            }

            return hasBounds ? minY : transform.position.y;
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

            // Setting _Surface alone is only for the Inspector. These settings make it see-through.
            if (mat.HasProperty("_SrcBlend"))
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend"))
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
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

        private void UpdatePlacementGhost(float floorY)
        {
            if (!showPlacementGhost || ghostObject == null)
                return;

            Transform srcRoot = transform;
            Transform dstRoot = ghostObject.transform;

            // The ghost marks the spot on the floor below a lifted piece. Drawn inside the piece itself it would only flicker.
            Vector3 predictedPos = new Vector3(heldGoal.position.x, srcRoot.position.y, heldGoal.position.z);
            float drop = GetLowestBoundY() - floorY;
            SetGhostActive(drop > 0.03f);
            if (drop <= 0.03f)
                return;
            SyncGhostColor();
            predictedPos.y -= drop;

            dstRoot.SetPositionAndRotation(predictedPos, heldGoal.rotation);
            dstRoot.localScale = Vector3.one;

            Matrix4x4 ghostRootMatrix = Matrix4x4.TRS(predictedPos, heldGoal.rotation, Vector3.one);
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
