using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace PartyQuest
{
    public sealed class QuestPlayer : MonoBehaviour
    {
        public const float StepHeight = 0.35f;
        private CharacterController motor;
        private Transform head;
        private Hand left;
        private Hand right;
        private InputAction headPosition;
        private InputAction headRotation;
        private InputAction move;
        private InputAction turn;
        private InputAction teleport;
        private InputAction mapMenuAction;
        private readonly MapSelectionMenu mapMenu = new MapSelectionMenu();
        private readonly List<InputAction> actions = new List<InputAction>();
        private readonly List<XRInputSubsystem> subsystems = new List<XRInputSubsystem>();
        private float verticalSpeed;
        private float desktopPitch;
        private float originHeight = 1.65f;
        private float virtualLift, physicalEyeHeight = 1.65f;
        private readonly Collider[] heightHits = new Collider[24];
        public float VirtualLift => virtualLift;
        private bool snapReady = true;
        private Vector3 spawnPosition;
        private Quaternion spawnRotation;
        private Grabbable desktopHeld;
        private TextMesh interactionHint;
        private ComfortVignette vignette;
        private float snapPulse;
        private CharacterRig avatar;
        private UnityEngine.AI.NavMeshObstacle avoidance;

        private void Awake()
        {
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
            motor = gameObject.AddComponent<CharacterController>();
            motor.height = 1.7f;
            motor.radius = 0.22f;
            motor.center = new Vector3(0, 0.85f, 0);
            motor.stepOffset = StepHeight;
            avoidance = gameObject.AddComponent<UnityEngine.AI.NavMeshObstacle>();
            avoidance.shape = UnityEngine.AI.NavMeshObstacleShape.Capsule;
            avoidance.center = motor.center; avoidance.radius = motor.radius;
            avoidance.height = motor.height; avoidance.carving = false;

            head = new GameObject("Head").transform;
            head.gameObject.tag = "MainCamera";
            head.SetParent(transform, false);
            head.localPosition = new Vector3(0, 1.65f, 0);
            var camera = head.gameObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.09f;
            camera.farClipPlane = 70f;
            camera.clearFlags = CameraClearFlags.Skybox;
            head.gameObject.AddComponent<AudioListener>();
            vignette = new ComfortVignette(head);
            var hintObject = new GameObject("Interaction hint");
            hintObject.transform.SetParent(head, false);
            hintObject.transform.localPosition = new Vector3(0, -0.25f, 0.9f);
            interactionHint = hintObject.AddComponent<TextMesh>();
            interactionHint.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            interactionHint.GetComponent<MeshRenderer>().sharedMaterial = interactionHint.font.material;
            interactionHint.fontSize = 48;
            interactionHint.characterSize = 0.013f;
            interactionHint.anchor = TextAnchor.MiddleCenter;
            interactionHint.alignment = TextAlignment.Center;
            interactionHint.color = new Color(0.85f, 1f, 0.94f);
            hintObject.SetActive(false);

            headPosition = Action("Head position", "<XRHMD>/centerEyePosition");
            headRotation = Action("Head rotation", "<XRHMD>/centerEyeRotation");
            move = Action("Move", "<XRController>{LeftHand}/primary2DAxis");
            turn = Action("Turn", "<XRController>{RightHand}/primary2DAxis");
            teleport = Action("Teleport", "<XRController>{RightHand}/primaryButton", InputActionType.Button);
            mapMenuAction = Action("Map selection", "<XRController>{LeftHand}/secondaryButton", InputActionType.Button);
            gameObject.AddComponent<SandboxController>();
            left = new Hand(this, "LeftHand");
            right = new Hand(this, "RightHand");
            var library = FindFirstObjectByType<CharacterLibrary>();
            if (library != null)
            {
                avatar = library.Create("playermale", transform, true);
                if (avatar != null) avatar.transform.localScale = Vector3.one * 0.98f;
            }
            foreach (var action in actions) action.Enable();
            SetTrackingOrigin();
            Application.onBeforeRender += BeforeRender;
        }

        private InputAction Action(string name, string binding, InputActionType type = InputActionType.Value)
        {
            var action = new InputAction(name, type, binding);
            actions.Add(action);
            return action;
        }

        private void SetTrackingOrigin()
        {
            subsystems.Clear();
            SubsystemManager.GetSubsystems(subsystems);
            foreach (var subsystem in subsystems)
                if (subsystem.running && subsystem.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor))
                    originHeight = 0f;
        }

        private bool InXR
        {
            get { return UnityEngine.XR.InputDevices.GetDeviceAtXRNode(XRNode.Head).isValid; }
        }

        private void UpdateTrackedPoses(bool sampleVelocity)
        {
            if (!InXR) return;
            var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(XRNode.Head);
            var position = headPosition.ReadValue<Vector3>();
            if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.centerEyePosition, out Vector3 eyePosition) && eyePosition.y > 0.5f)
                position = eyePosition;
            else if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out Vector3 devicePosition) && devicePosition.y > 0.5f)
                position = devicePosition;
            // Some runtimes report a zero pose briefly while tracking starts.
            // Preserve the last valid eye position during that interval.
            if (position.sqrMagnitude > 0.0001f && position.y + originHeight > 0.35f)
            {
                physicalEyeHeight = position.y + originHeight;
                virtualLift = Mathf.Clamp(virtualLift, Mathf.Max(-0.95f, 0.70f - physicalEyeHeight),
                    Mathf.Min(0.95f, Mathf.Max(0f, 1.90f - physicalEyeHeight)));
                head.localPosition = position + Vector3.up * (originHeight + virtualLift);
            }
            var rotation = headRotation.ReadValue<Quaternion>();
            if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.centerEyeRotation, out Quaternion eyeRotation)) rotation = eyeRotation;
            else if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceRotation, out Quaternion deviceRotation)) rotation = deviceRotation;
            if (Quaternion.Dot(rotation, rotation) > 0.1f) head.localRotation = rotation;
            left?.UpdatePose(originHeight + virtualLift, sampleVelocity);
            right?.UpdatePose(originHeight + virtualLift, sampleVelocity);
            if (avatar != null)
                avatar.SetHandTargets(left.Tracked ? left.Visual : null, right.Tracked ? right.Visual : null);
            AlignAvatar();
        }

        private void BeforeRender()
        {
            UpdateTrackedPoses(false);
            if (InXR && avatar != null) avatar.RefreshTrackedPose();
        }

        private void AlignAvatar()
        {
            if (avatar == null || head == null) return;
            var targetYaw = Quaternion.Euler(0, head.localEulerAngles.y, 0);
            float difference = Quaternion.Angle(avatar.transform.localRotation, targetYaw);
            if (difference > 35f)
                avatar.transform.localRotation = Quaternion.RotateTowards(avatar.transform.localRotation,
                    targetYaw, Mathf.Max(0f, Time.deltaTime) * 120f);
            float scale = 0.98f;
            avatar.transform.localScale = Vector3.one * scale;
            avatar.SetCrouch(Mathf.Clamp01((1.62f - head.localPosition.y) / 0.85f));
            // The eye is in front of the head and the torso is behind it.
            // This keeps the camera clear of the shirt as the player turns.
            var back = avatar.transform.localRotation * Vector3.forward * (0.14f * scale);
            avatar.transform.localPosition = new Vector3(head.localPosition.x, 0, head.localPosition.z) - back;
        }

        private void LateUpdate() => AlignAvatar();

        private void Update()
        {
            mapMenu.Update();
            if (transform.position.y < -8f)
            {
                Vector3 oldPosition = transform.position;
                Quaternion deltaRotation = spawnRotation * Quaternion.Inverse(transform.rotation);
                motor.enabled = false;
                transform.SetPositionAndRotation(spawnPosition, spawnRotation);
                motor.enabled = true;
                RebaseHands(oldPosition, deltaRotation, spawnPosition - oldPosition);
                verticalSpeed = 0f;
            }
            if (InXR)
            {
                if (subsystems.Count == 0 || originHeight > 0) SetTrackingOrigin();
                UpdateTrackedPoses(true);
                if (mapMenuAction.WasPressedThisFrame()) ToggleMapMenu();
                if (mapMenu.IsOpen)
                {
                    vignette.Tick(0, ComfortSettings.VignetteEnabled);
                    SetHint("");
                    left.Tick(mapMenu);
                    right.Tick(mapMenu);
                    return;
                }
                var stick = move.ReadValue<Vector2>();
                MovePlayer(stick, head.forward);
                Vector2 rightStick = turn.ReadValue<Vector2>();
                AdjustHeight(rightStick.y);
                float yaw = rightStick.x;
                if (Mathf.Abs(yaw) < 0.25f) snapReady = true;
                if (ComfortSettings.SmoothTurn)
                {
                    Vector3 pivot = head.position;
                    float degrees = yaw * 75f * Time.deltaTime;
                    transform.RotateAround(pivot, Vector3.up, degrees);
                    RebaseHands(pivot, Quaternion.AngleAxis(degrees, Vector3.up), Vector3.zero);
                }
                else if (snapReady && Mathf.Abs(yaw) > 0.7f)
                {
                    Vector3 pivot = head.position;
                    float degrees = Mathf.Sign(yaw) * ComfortSettings.SnapDegrees;
                    transform.RotateAround(pivot, Vector3.up, degrees);
                    RebaseHands(pivot, Quaternion.AngleAxis(degrees, Vector3.up), Vector3.zero);
                    snapReady = false;
                    snapPulse = 1f;
                }
                float motion = Mathf.Max(stick.magnitude, ComfortSettings.SmoothTurn ? Mathf.Abs(yaw) : 0f, snapPulse);
                vignette.Tick(motion, ComfortSettings.VignetteEnabled);
                snapPulse = Mathf.MoveTowards(snapPulse, 0f, Time.deltaTime * 3f);
                left.Tick(mapMenu);
                right.Tick(mapMenu);
                SetHint("");
                if (ComfortSettings.TeleportEnabled && teleport.WasReleasedThisFrame()
                    && InteractionQueries.Raycast(right.AimPose.position, right.AimPose.forward, out var hit, 12f)
                    && InteractionQueries.CanTeleport(hit, motor.radius, motor.height))
                {
                    TeleportTo(hit.point);
                    right.Pulse(0.35f, 0.06f);
                }
            }
            else if (Application.isMobilePlatform)
            {
                if (left.Tracked) left.LoseTracking();
                if (right.Tracked) right.LoseTracking();
                if (avatar != null) avatar.SetHandTargets(null, null);
            }
            else
            {
                if (left.Tracked) left.LoseTracking();
                if (right.Tracked) right.LoseTracking();
                var keyboard = Keyboard.current;
                var mouse = Mouse.current;
                if (keyboard == null || mouse == null) return;
                head.localPosition = new Vector3(0, 1.65f, 0);
                if (keyboard.tabKey.wasPressedThisFrame)
                {
                    ToggleMapMenu();
                    if (mapMenu.IsOpen)
                    {
                        Cursor.lockState = CursorLockMode.Locked;
                        Cursor.visible = false;
                    }
                }
                if (mouse.rightButton.wasPressedThisFrame)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
                if (keyboard.escapeKey.wasPressedThisFrame)
                {
                    mapMenu.Close();
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                if (Cursor.lockState == CursorLockMode.Locked)
                {
                    var delta = mouse.delta.ReadValue();
                    transform.Rotate(0, delta.x * 0.08f, 0);
                    desktopPitch = Mathf.Clamp(desktopPitch - delta.y * 0.08f, -80, 80);
                    head.localRotation = Quaternion.Euler(desktopPitch, 0, 0);
                }
                if (mapMenu.IsOpen)
                {
                    SetHint("");
                    if (mouse.leftButton.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame)
                        mapMenu.SelectAt(head.position, head.forward);
                    return;
                }
                var input = new Vector2(
                    (keyboard.dKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed ? 1 : 0),
                    (keyboard.wKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed ? 1 : 0));
                MovePlayer(input, head.forward);
                SetHint(desktopHeld != null ? "F: Drop" : InteractionQueries.Hint(head.position, head.forward, false));
                if (keyboard.eKey.wasPressedThisFrame)
                    TryDoor(head.position, head.forward);
                if (keyboard.fKey.wasPressedThisFrame)
                {
                    if (desktopHeld != null)
                    {
                        desktopHeld.Release(Vector3.zero);
                        desktopHeld = null;
                    }
                    else
                    {
                        var item = InteractionQueries.ItemAt(head.position, head.forward);
                        if (item != null && item.TryHold()) desktopHeld = item;
                    }
                }
                if (desktopHeld != null) desktopHeld.Follow(head, 0.65f);
            }
        }

        private void AdjustHeight(float stick)
        {
            float axis = Mathf.Abs(stick) < 0.22f ? 0f : Mathf.Sign(stick) * (Mathf.Abs(stick) - 0.22f) / 0.78f;
            float next = Mathf.Clamp(virtualLift + axis * Time.deltaTime * 0.8f,
                Mathf.Max(-0.95f, 0.70f - physicalEyeHeight),
                Mathf.Min(0.95f, Mathf.Max(0f, 1.90f - physicalEyeHeight)));
            // Avoid increasing the capsule into a ceiling.
            float height = Mathf.Clamp(physicalEyeHeight + next + 0.08f, 0.80f, 1.90f);
            if (height > motor.height)
            {
                Vector3 top = transform.position + Vector3.up * (height - motor.radius);
                int count = Physics.OverlapSphereNonAlloc(top, motor.radius * 0.95f, heightHits,
                    ~(1 << 2), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++) if (heightHits[i] != motor) return;
            }
            virtualLift = next;
            motor.height = height;
            motor.center = Vector3.up * (height * 0.5f);
            if (avoidance != null) { avoidance.center = motor.center; avoidance.height = height; }
        }

        public void ResetVirtualHeight() { virtualLift = 0f; }

        public void SetWristCalibration(bool isLeft, WristCalibration calibration)
        {
            calibration.Save(isLeft);
            if (isLeft) left?.SetCalibration(calibration);
            else right?.SetCalibration(calibration);
        }

        private void SetHint(string text)
        {
            if (interactionHint == null) return;
            bool visible = !string.IsNullOrEmpty(text);
            if (interactionHint.gameObject.activeSelf != visible) interactionHint.gameObject.SetActive(visible);
            if (visible && interactionHint.text != text) interactionHint.text = text;
        }

        private void ToggleMapMenu()
        {
            if (mapMenu.IsOpen) mapMenu.Close();
            else
            {
                if (desktopHeld != null) { desktopHeld.Release(Vector3.zero); desktopHeld = null; }
                mapMenu.Show(head, FindFirstObjectByType<HouseWorld>());
            }
        }

        private void MovePlayer(Vector2 input, Vector3 forward)
        {
            if (avatar != null)
            {
                avatar.SetMotion(input, left.Tracked ? left.Visual : null, right.Tracked ? right.Visual : null, InXR);
            }
            forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            var rightVector = Vector3.Cross(Vector3.up, forward);
            var horizontal = Vector3.ClampMagnitude(forward * input.y + rightVector * input.x, 1) * ComfortSettings.MoveSpeed;
            if (motor.isGrounded && verticalSpeed < 0) verticalSpeed = -1f;
            verticalSpeed += -9.81f * Time.deltaTime;
            motor.Move((horizontal + Vector3.up * verticalSpeed) * Time.deltaTime);
            if (motor.isGrounded)
                WorldAudio.Step(transform.position, Vector3.ProjectOnPlane(motor.velocity, Vector3.up).magnitude);
        }

        private void RebaseHands(Vector3 pivot, Quaternion rotation, Vector3 translation)
        {
            left?.Rebase(pivot, rotation, translation);
            right?.Rebase(pivot, rotation, translation);
        }

        private void TeleportTo(Vector3 point)
        {
            Vector3 oldPosition = transform.position;
            var offset = head.position - transform.position;
            offset.y = 0;
            motor.enabled = false;
            transform.position = point - offset + Vector3.up * 0.04f;
            motor.enabled = true;
            RebaseHands(oldPosition, Quaternion.identity, transform.position - oldPosition);
            verticalSpeed = 0;
        }

        private static void TryDoor(Vector3 origin, Vector3 direction)
        {
            InteractionQueries.Activate(origin, direction);
        }

        private void OnGUI()
        {
            if (Application.isMobilePlatform || InXR) return;
            GUI.Box(new Rect(12, 12, 560, 65), "PartyQuest | Desktop preview");
            GUI.Label(new Rect(24, 38, 540, 25), "WASD move   RMB look   E door   F grab/drop   Tab maps   Esc cursor");
            GUI.Label(new Rect(Screen.width / 2f - 4, Screen.height / 2f - 10, 16, 20), "+");
        }

        private void OnDestroy()
        {
            Application.onBeforeRender -= BeforeRender;
            mapMenu.Close();
            vignette?.Dispose();
            if (desktopHeld != null) desktopHeld.Release(Vector3.zero);
            left?.Dispose();
            right?.Dispose();
            foreach (var action in actions) action.Dispose();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private sealed class Hand : IDisposable
        {
            public Transform Pose { get; }
            public Transform AimPose { get; }
            public Transform Visual => driver.Visual;
            public bool Tracked => driver.Tracked;
            private readonly InputAction position, rotation, aimPosition, aimRotation, tracked;
            private readonly InputAction grip, trigger, thumb;
            private readonly GameObject marker;
            private Vector3 previousContact;
            private bool haveContactSample;
            private static readonly Collider[] DoorHits = new Collider[24];
            private readonly bool canTeleport;
            private readonly XRNode node;
            private readonly QuestPlayer player;
            private readonly PhysicalHandDriver driver;
            private WristCalibration calibration;
            private Grabbable held;
            private CharacterContacts heldCharacter;
            private LineRenderer menuRay;
            private Material menuRayMaterial;
            private bool triggerDown, gripDown, wasContact;
            private float gripValue, triggerValue, thumbValue, nextContactPulse;

            public Hand(QuestPlayer player, string hand)
            {
                this.player = player;
                string path = "<XRController>{" + hand + "}/";
                position = player.Action(hand + " grip position", path + "devicePosition");
                rotation = player.Action(hand + " grip rotation", path + "deviceRotation");
                aimPosition = player.Action(hand + " aim position", path + "pointerPosition");
                aimRotation = player.Action(hand + " aim rotation", path + "pointerRotation");
                tracked = player.Action(hand + " tracked", path + "isTracked");
                grip = player.Action(hand + " grip", path + "grip");
                trigger = player.Action(hand + " trigger", path + "trigger");
                thumb = player.Action(hand + " thumb", path + "primaryButton");
                Pose = new GameObject(hand + " grip pose").transform;
                Pose.SetParent(player.transform, false);
                AimPose = new GameObject(hand + " aim pose").transform;
                AimPose.SetParent(player.transform, false);
                canTeleport = hand == "RightHand";
                node = canTeleport ? XRNode.RightHand : XRNode.LeftHand;
                calibration = WristCalibration.Load(!canTeleport);
                driver = PhysicalHandDriver.Create(hand, player.motor);
                marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                marker.name = "Teleport marker"; marker.layer = 2;
                UnityEngine.Object.Destroy(marker.GetComponent<Collider>());
                marker.GetComponent<Renderer>().sharedMaterial = SurfaceMaterials.Create(new Color(0.3f, 0.9f, 0.65f));
                marker.SetActive(false);
            }

            public void SetCalibration(WristCalibration value) { calibration = value; }

            public void Rebase(Vector3 pivot, Quaternion rotation, Vector3 translation)
            {
                driver.Rebase(pivot, rotation, translation);
                if (held != null) held.RebaseFor(driver, pivot, rotation, translation);
            }

            public void LoseTracking()
            {
                driver.SetTracked(false);
                if (menuRay != null) menuRay.enabled = false;
                if (held != null) { held.ReleaseHand(driver); held = null; }
                if (heldCharacter != null) { heldCharacter.ReleaseGrip(driver); heldCharacter = null; }
                marker.SetActive(false);
                haveContactSample = false;
                triggerDown = gripDown = wasContact = false;
            }

            public void UpdatePose(float height, bool sampleVelocity)
            {
                var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
                bool valid = device.isValid && position.controls.Count > 0 && rotation.controls.Count > 0;
                if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool deviceTracked))
                    valid &= deviceTracked;
                else if (tracked.controls.Count > 0) valid &= tracked.ReadValue<float>() > 0.5f;
                var q = rotation.ReadValue<Quaternion>();
                valid &= Quaternion.Dot(q, q) > 0.5f;
                if (!valid) { if (driver.Tracked) LoseTracking(); return; }
                driver.SetTracked(true);
                Pose.localPosition = position.ReadValue<Vector3>() + Vector3.up * height;
                Pose.localRotation = q;
                // Aim is used only for pointing. Some OpenXR layouts do not
                // expose it as a control, in which case grip is the fallback.
                var aq = aimRotation.ReadValue<Quaternion>();
                if (aimPosition.controls.Count > 0 && aimRotation.controls.Count > 0 && Quaternion.Dot(aq, aq) > 0.5f)
                {
                    AimPose.localPosition = aimPosition.ReadValue<Vector3>() + Vector3.up * height;
                    AimPose.localRotation = aq;
                }
                else { AimPose.SetPositionAndRotation(Pose.position, Pose.rotation); }
                driver.SetTarget(calibration.Map(new UnityEngine.Pose(Pose.position, Pose.rotation)), sampleVelocity);
                driver.UpdatePresentation();
            }

            public void Tick(MapSelectionMenu menu)
            {
                if (!Tracked) return;
                UpdatePointer();
                UpdateMenuRay(menu);
                MoveDoors();
                float blend = 1f - Mathf.Exp(-18f * Time.deltaTime);
                gripValue = Mathf.Lerp(gripValue, grip.ReadValue<float>(), blend);
                triggerValue = Mathf.Lerp(triggerValue, trigger.ReadValue<float>(), blend);
                thumbValue = Mathf.Lerp(thumbValue, thumb.ReadValue<float>(), blend);
                driver.SetFingerInput(gripValue, triggerValue, thumbValue);
                if (player.avatar != null) player.avatar.SetFingers(!canTeleport, gripValue, triggerValue, thumbValue);
                if (driver.InContact && !wasContact && Time.time >= nextContactPulse)
                {
                    Pulse(0.16f, 0.025f); nextContactPulse = Time.time + 0.15f;
                }
                wasContact = driver.InContact;
                bool pressing = trigger.ReadValue<float>() > 0.7f;
                if (menu.IsOpen)
                {
                    if (held != null) { held.ReleaseHand(driver); held = null; }
                    if (heldCharacter != null) { heldCharacter.ReleaseGrip(driver); heldCharacter = null; }
                    if (pressing && !triggerDown) menu.SelectAt(AimPose.position, AimPose.forward);
                    triggerDown = pressing; gripDown = grip.ReadValue<float>() > 0.65f;
                    return;
                }
                bool gripping = grip.ReadValue<float>() > 0.65f;
                if (gripping && !gripDown && held == null)
                {
                    Vector3 grabPoint = Visual.position + Visual.forward * 0.07f;
                    var life = UnityEngine.Object.FindFirstObjectByType<HouseLife>();
                    held = life != null ? life.TakeCarriedNear(driver, grabPoint) : null;
                    if (held != null) Pulse(0.35f, 0.05f);
                    else
                    {
                        var nearest = InteractionQueries.NearestItem(grabPoint, 0.24f, driver);
                        if (nearest != null && nearest.TryHold(driver)) { held = nearest; Pulse(0.35f, 0.05f); }
                        else
                        {
                            heldCharacter = CharacterContacts.TryGrip(driver, grabPoint, 0.14f);
                            if (heldCharacter != null) Pulse(0.25f, 0.04f);
                        }
                    }
                }
                gripDown = gripping;
                if (held != null && !gripping)
                {
                    var life = UnityEngine.Object.FindFirstObjectByType<HouseLife>();
                    if (life == null || !life.OfferToNearbyActor(held, driver)) held.ReleaseHand(driver);
                    held = null; Pulse(0.18f, 0.035f);
                }
                if (heldCharacter != null && !gripping)
                { heldCharacter.ReleaseGrip(driver); heldCharacter = null; }
                if (pressing && !triggerDown)
                {
                    // Controls are operated at the hand, with no distant door toggle.
                    if (InteractionQueries.ActivateNear(Visual.position + Visual.forward * 0.06f))
                        Pulse(0.25f, 0.05f);
                }
                triggerDown = pressing;
            }

            private void UpdateMenuRay(MapSelectionMenu menu)
            {
                if (!canTeleport) return;
                bool show = menu.IsOpen && menu.PointerEnd(AimPose.position, AimPose.forward, out _);
                if (!show) { if (menuRay != null) menuRay.enabled = false; return; }
                if (menuRay == null)
                {
                    var shader = Resources.Load<Shader>("PartyQuestMenu");
                    if (shader == null) return;
                    var line = new GameObject("Menu pointer");
                    menuRay = line.AddComponent<LineRenderer>();
                    menuRay.positionCount = 2; menuRay.useWorldSpace = true;
                    menuRay.startWidth = 0.004f; menuRay.endWidth = 0.002f;
                    menuRay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    menuRay.receiveShadows = false;
                    menuRayMaterial = new Material(shader);
                    menuRayMaterial.SetColor("_Color", new Color(0.35f, 0.94f, 0.83f, 0.85f));
                    menuRayMaterial.SetFloat("_ZWrite", 0);
                    menuRayMaterial.SetFloat("_UseAtlas", 0);
                    menuRayMaterial.renderQueue = 3101;
                    menuRay.sharedMaterial = menuRayMaterial;
                }
                menu.PointerEnd(AimPose.position, AimPose.forward, out var end);
                menuRay.enabled = true;
                menuRay.SetPosition(0, AimPose.position + AimPose.forward * 0.04f);
                menuRay.SetPosition(1, end);
            }

            public void Pulse(float amplitude, float duration)
            {
                if (!SandboxController.Haptics) return;
                var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
                if (device.isValid && device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                    device.SendHapticImpulse(0, amplitude, duration);
            }

            private void MoveDoors()
            {
                Vector3 point = Visual.position + Visual.forward * 0.065f;
                Vector3 trackedPoint = Pose.position;
                if (!haveContactSample) { previousContact = trackedPoint; haveContactSample = true; return; }
                Vector3 delta = Vector3.ClampMagnitude(trackedPoint - previousContact, 0.08f);
                previousContact = trackedPoint;
                if (delta.sqrMagnitude < 0.000001f) return;
                int count = Physics.OverlapSphereNonAlloc(point, 0.11f, DoorHits, ~4, QueryTriggerInteraction.Ignore);
                DoorHinge last = null;
                for (int i = 0; i < count; i++)
                {
                    var door = DoorHits[i].GetComponentInParent<DoorHinge>();
                    if (door == null || door == last) continue;
                    door.Push(point, delta);
                    last = door;
                }
            }

            private void UpdatePointer()
            {
                bool show = canTeleport && ComfortSettings.TeleportEnabled &&
                    player.teleport.ReadValue<float>() > 0.5f;
                marker.SetActive(false);
                if (!show) return;
                if (Physics.Raycast(AimPose.position, AimPose.forward, out var hit, 12f, ~4, QueryTriggerInteraction.Ignore)
                    && InteractionQueries.CanTeleport(hit, player.motor.radius, player.motor.height))
                {
                    marker.SetActive(true);
                    marker.transform.position = hit.point + Vector3.up * 0.015f;
                    marker.transform.localScale = new Vector3(0.23f, 0.008f, 0.23f);
                }
            }
            public void Dispose()
            {
                if (held != null) held.ReleaseHand(driver);
                if (heldCharacter != null) heldCharacter.ReleaseGrip(driver);
                if (menuRay != null) UnityEngine.Object.Destroy(menuRay.gameObject);
                if (menuRayMaterial != null) UnityEngine.Object.Destroy(menuRayMaterial);
                if (driver != null) UnityEngine.Object.Destroy(driver.gameObject);
                if (Pose != null) UnityEngine.Object.Destroy(Pose.gameObject);
                if (AimPose != null) UnityEngine.Object.Destroy(AimPose.gameObject);
                if (marker != null)
                {
                    UnityEngine.Object.Destroy(marker.GetComponent<Renderer>().sharedMaterial);
                    UnityEngine.Object.Destroy(marker);
                }
            }
        }
    }
}
