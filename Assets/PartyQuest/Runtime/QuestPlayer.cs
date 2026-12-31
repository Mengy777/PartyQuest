using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace PartyQuest
{
    public sealed partial class QuestPlayer : MonoBehaviour
    {
        public const float StepHeight = 0.24f;
        private CharacterController motor;
        private Transform head;
        private Hand left;
        private Hand right;
        private InputAction headPosition;
        private InputAction headRotation;
        private InputAction move;
        private InputAction turn;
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
            residents = FindFirstObjectByType<HouseLife>();
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
            motor = gameObject.AddComponent<CharacterController>();
            motor.height = 1.7f;
            motor.radius = 0.22f;
            motor.center = new Vector3(0, 0.85f, 0);
            motor.stepOffset = StepHeight;
            motor.skinWidth = 0.025f;
            motor.minMoveDistance = 0f;
            motor.slopeLimit = 46f;
            motor.excludeLayers |= (1 << CharacterContacts.ContactLayer) | (1 << Grabbable.SmallPropLayer);
            avoidance = gameObject.AddComponent<UnityEngine.AI.NavMeshObstacle>();
            avoidance.shape = UnityEngine.AI.NavMeshObstacleShape.Capsule;
            avoidance.center = motor.center; avoidance.radius = motor.radius;
            avoidance.height = motor.height; avoidance.carving = false;

            head = new GameObject("Head").transform;
            head.gameObject.tag = "MainCamera";
            head.SetParent(transform, false);
            head.localPosition = Vector3.up * (seat == null ? 1.65f : seat.eyeHeight);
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
            phone = Action("Phone", "<XRController>{LeftHand}/secondaryButton", InputActionType.Button);
            move = Action("Move", "<XRController>{LeftHand}/primary2DAxis");
            turn = Action("Turn", "<XRController>{RightHand}/primary2DAxis");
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

        private HouseLife residents;
        private Vector3 trackedCenter;

        // Slide along standing and seated actors without treating animation as stairs.
        private Vector3 LimitByResidents(Vector3 delta)
        {
            if (residents == null || delta.sqrMagnitude < 0.00000001f) return delta;
            Vector3 here = transform.position;
            foreach (var actor in residents.Actors)
            {
                if (actor == null) continue;
                Vector3 to = actor.transform.position - here;
                if (Mathf.Abs(to.y) > 0.75f) continue;
                to.y = 0;
                if (to.sqrMagnitude > 1f || to.sqrMagnitude < 0.000001f) continue;
                float distance = to.magnitude;
                Vector3 axis = to / distance;
                float allowed = Mathf.Max(0, distance - motor.radius - 0.21f);
                float excess = Vector3.Dot(delta, axis) - allowed;
                if (excess > 0) delta -= axis * excess;
            }
            return delta;
        }
        private bool haveCenter, opened;
        private void OpenWelcome()
        {
            if (opened || Application.isBatchMode) return;
            opened = true;
            mapMenu.Show(head, FindFirstObjectByType<HouseWorld>());
            if (!mapMenu.IsOpen && residents != null) residents.SetPaused(false);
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
                // Consume room-scale travel once through the same swept capsule as stick movement.
                Vector3 center = new Vector3(position.x, 0, position.z);
                if (sampleVelocity)
                {
                    Vector3 delta = center - trackedCenter;
                    if (seat == null && haveCenter && delta.sqrMagnitude < 0.25f && delta.sqrMagnitude > 0.0000001f && !mapMenu.IsOpen)
                    {
                        var moveDelta = transform.TransformDirection(delta);
                        int count = Mathf.CeilToInt(moveDelta.magnitude / 0.075f);
                        for (int i = 0; i < count; i++) motor.Move(LimitByResidents(moveDelta / count));
                    }
                    trackedCenter = center;
                    haveCenter = true;
                }
                if (seat != null) virtualLift = seat.eyeHeight - physicalEyeHeight;
                head.localPosition = Vector3.up * (physicalEyeHeight + virtualLift);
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
            if (SandboxSnapshot.Loading) return;
            mapMenu.Update();
            TickRoute();
            if (opened && (phone.WasPressedThisFrame() || Keyboard.current?.tabKey.wasPressedThisFrame == true))
            {
                if (mapMenu.InSession || mapMenu.IsWheel) mapMenu.Close();
                else if (!mapMenu.IsOpen)
                {
                    if (desktopHeld != null) { desktopHeld.Release(Vector3.zero); desktopHeld = null; }
                    mapMenu.ShowPhone(head, residents);
                }
            }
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
                if (!haveCenter) return;
                OpenWelcome();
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
                if (seat == null) AdjustHeight(rightStick.y);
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
            }
            else if (Application.isMobilePlatform)
            {
                haveCenter = false;
                if (left.Tracked) left.LoseTracking();
                if (right.Tracked) right.LoseTracking();
                if (avatar != null) avatar.SetHandTargets(null, null);
            }
            else
            {
                haveCenter = false;
                if (left.Tracked) left.LoseTracking();
                if (right.Tracked) right.LoseTracking();
                var keyboard = Keyboard.current;
                var mouse = Mouse.current;
                if (keyboard == null || mouse == null) return;
                head.localPosition = Vector3.up * (seat == null ? 1.65f : seat.eyeHeight);
                OpenWelcome();
                if (mouse.rightButton.wasPressedThisFrame)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
                if (keyboard.escapeKey.wasPressedThisFrame)
                {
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
                    if (mapMenu.IsWheel) mapMenu.PointerEnd(head.position, head.forward, out _);
                    if (mouse.leftButton.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame)
                        mapMenu.SelectAt(head.position, head.forward);
                    return;
                }
                var input = new Vector2(
                    (keyboard.dKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed ? 1 : 0),
                    (keyboard.wKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed ? 1 : 0));
                MovePlayer(input, head.forward);
                SetHint(desktopHeld != null ? "F: Drop" : InteractionQueries.Hint(head.position, head.forward, false));
                if (keyboard.eKey.wasPressedThisFrame && !mapMenu.TryInteract(head, head.position, head.forward))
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
                int count = Physics.OverlapCapsuleNonAlloc(transform.position + Vector3.up * (motor.height - motor.radius), top, motor.radius * 0.95f, heightHits,
                    BodyMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++) if (heightHits[i] != motor) return;
            }
            virtualLift = next;
            if (Mathf.Abs(height - motor.height) < 0.008f) return;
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


        private void MovePlayer(Vector2 input, Vector3 forward)
        {
            if (avatar != null)
            {
                avatar.SetMotion(seat == null ? input : Vector2.zero, left.Tracked ? left.Visual : null, right.Tracked ? right.Visual : null, InXR);
            }
            if (seat != null) return;
            forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            var rightVector = Vector3.Cross(Vector3.up, forward);
            var horizontal = Vector3.ClampMagnitude(forward * input.y + rightVector * input.x, 1) * ComfortSettings.MoveSpeed;
            if (motor.isGrounded && verticalSpeed < 0) verticalSpeed = -1f;
            verticalSpeed -= 9.81f * Mathf.Min(Time.deltaTime, 0.08f);
            float dt = Mathf.Min(Time.deltaTime, 0.08f);
            verticalSpeed = Mathf.Max(verticalSpeed, -12f);
            var travel = (horizontal + Vector3.up * verticalSpeed) * dt;
            int steps = Mathf.Max(1, Mathf.CeilToInt(travel.magnitude / 0.09f));
            for (int i = 0; i < steps; i++)
                motor.Move(LimitByResidents(horizontal * (dt / steps)) + Vector3.up * (travel.y / steps));
            if (motor.isGrounded)
                WorldAudio.Step(transform.position, Vector3.ProjectOnPlane(motor.velocity, Vector3.up).magnitude);
        }

        private void RebaseHands(Vector3 pivot, Quaternion rotation, Vector3 translation)
        {
            left?.Rebase(pivot, rotation, translation);
            right?.Rebase(pivot, rotation, translation);
        }

        private static void TryDoor(Vector3 origin, Vector3 direction)
        {
            InteractionQueries.Activate(origin, direction);
        }

        private void OnGUI()
        {
            if (Application.isMobilePlatform || InXR) return;
            GUI.Box(new Rect(12, 12, 560, 65), "PartyQuest | Desktop preview");
            GUI.Label(new Rect(24, 38, 540, 25), "WASD move   RMB look   E door   F grab/drop   Tab phone   Esc cursor");
            GUI.Label(new Rect(Screen.width / 2f - 4, Screen.height / 2f - 10, 16, 20), "+");
        }

        private void OnDestroy()
        {
            EndRace();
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
            private Vector3 previousContact;
            private bool haveContactSample;
            private static readonly Collider[] DoorHits = new Collider[24];
            private readonly bool rightSide;
            private readonly XRNode node;
            private readonly QuestPlayer player;
            private readonly PhysicalHandDriver driver;
            private WristCalibration calibration;
            private Grabbable held;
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
                rightSide = hand == "RightHand";
                node = rightSide ? XRNode.RightHand : XRNode.LeftHand;
                calibration = WristCalibration.Load(!rightSide);
                driver = PhysicalHandDriver.Create(hand, player.motor);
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
                haveContactSample = false; latch = null;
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
                Pose.localPosition = position.ReadValue<Vector3>() - player.trackedCenter + Vector3.up * height;
                Pose.localRotation = q;
                // Aim is used only for pointing. Some OpenXR layouts do not
                // expose it as a control, in which case grip is the fallback.
                var aq = aimRotation.ReadValue<Quaternion>();
                if (aimPosition.controls.Count > 0 && aimRotation.controls.Count > 0 && Quaternion.Dot(aq, aq) > 0.5f)
                {
                    AimPose.localPosition = aimPosition.ReadValue<Vector3>() - player.trackedCenter + Vector3.up * height;
                    AimPose.localRotation = aq;
                }
                else { AimPose.SetPositionAndRotation(Pose.position, Pose.rotation); }
                driver.SetTarget(calibration.Map(new UnityEngine.Pose(Pose.position, Pose.rotation)), sampleVelocity);
                driver.UpdatePresentation();
            }

            public void Tick(MapSelectionMenu menu)
            {
                if (!Tracked) return;
                UpdateMenuRay(menu);
                if (!menu.IsOpen && held == null) MoveDoors();
                else { haveContactSample = false; latch = null; }
                float blend = 1f - Mathf.Exp(-18f * Time.deltaTime);
                gripValue = Mathf.Lerp(gripValue, held == null ? grip.ReadValue<float>() : held.GripCurl, blend);
                triggerValue = Mathf.Lerp(triggerValue, trigger.ReadValue<float>(), blend);
                thumbValue = Mathf.Lerp(thumbValue, thumb.ReadValue<float>(), blend);
                driver.SetFingerInput(gripValue, triggerValue, thumbValue);
                if (player.avatar != null) player.avatar.SetFingers(!rightSide, gripValue, triggerValue, thumbValue);
                if (driver.InContact && !wasContact && Time.time >= nextContactPulse)
                {
                    Pulse(0.16f, 0.025f); nextContactPulse = Time.time + 0.15f;
                }
                wasContact = driver.InContact;
                bool pressing = trigger.ReadValue<float>() > 0.7f;
                if (menu.IsOpen)
                {
                    if (held != null && (!menu.IsWheel || grip.ReadValue<float>() < 0.65f)) { held.ReleaseHand(driver); held = null; }
                    if (rightSide && pressing && !triggerDown) menu.SelectAt(AimPose.position, AimPose.forward);
                    triggerDown = pressing; gripDown = grip.ReadValue<float>() > 0.65f;
                    return;
                }
                bool gripping = grip.ReadValue<float>() > (gripDown ? 0.38f : 0.65f);
                if (gripping && !gripDown && held == null && latch == null)
                {
                    Vector3 grabPoint = Visual.position + Visual.forward * 0.07f;
                    var life = UnityEngine.Object.FindFirstObjectByType<HouseLife>();
                    held = life != null ? life.TakeCarriedNear(driver, grabPoint) : null;
                    if (held != null) Pulse(0.35f, 0.05f);
                    else
                    {
                        var nearest = InteractionQueries.NearestItem(grabPoint, 0.24f, driver);
                        if (nearest != null && nearest.TryHold(driver)) { held = nearest; Pulse(0.35f, 0.05f); }
                    }
                }
                gripDown = gripping;
                if (held != null && !gripping)
                {
                    var life = UnityEngine.Object.FindFirstObjectByType<HouseLife>();
                    if (life == null || !life.OfferToNearbyActor(held, driver)) held.ReleaseHand(driver);
                    held = null; Pulse(0.18f, 0.035f);
                }
                if (pressing && !triggerDown)
                {
                    // Controls are operated at the hand, with no distant door toggle.
                    if (InteractionQueries.ActivateNear(Visual.position + Visual.forward * 0.06f)
                        || (rightSide && held == null && menu.TryInteract(player.head, AimPose.position, AimPose.forward)))
                        Pulse(0.25f, 0.05f);
                }
                triggerDown = pressing;
            }

            private void UpdateMenuRay(MapSelectionMenu menu)
            {
                if (!rightSide) return;
                bool show = menu.IsOpen;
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

            private DoorHinge latch;
            private Vector3 contactLocal;
            private void MoveDoors()
            {
                Vector3 point = Visual.position + Visual.forward * 0.065f;
                Vector3 trackedPoint = Pose.position;
                if (!haveContactSample) { previousContact = trackedPoint; haveContactSample = true; return; }
                Vector3 delta = Vector3.ClampMagnitude(trackedPoint - previousContact, 0.08f);
                previousContact = trackedPoint;
                float squeeze = grip.ReadValue<float>();
                if (latch != null)
                {
                    Vector3 handle = latch.transform.TransformPoint(contactLocal);
                    if (squeeze < 0.38f || (handle - point).sqrMagnitude > 0.09f) latch = null;
                    else { latch.Push(handle, delta); return; }
                }
                int count = Physics.OverlapSphereNonAlloc(point, 0.095f, DoorHits, ~4, QueryTriggerInteraction.Ignore);
                DoorHinge nearest = null;
                Vector3 contact = point;
                float best = float.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    var hit = DoorHits[i];
                    var door = hit.GetComponentInParent<DoorHinge>();
                    if (door == null) continue;
                    Vector3 p = hit is MeshCollider mesh && !mesh.convex ? hit.bounds.ClosestPoint(point) : hit.ClosestPoint(point);
                    float d = (p - point).sqrMagnitude;
                    if (d >= best) continue;
                    nearest = door; best = d; contact = p;
                }
                if (nearest == null) return;
                if (!gripDown && squeeze > 0.65f)
                {
                    latch = nearest;
                    contactLocal = latch.transform.InverseTransformPoint(contact);
                    Pulse(0.18f, 0.03f);
                }
                nearest.Push(contact, delta);
            }

            public void Dispose()
            {
                if (held != null) held.ReleaseHand(driver);
                if (menuRay != null) UnityEngine.Object.Destroy(menuRay.gameObject);
                if (menuRayMaterial != null) UnityEngine.Object.Destroy(menuRayMaterial);
                if (driver != null) UnityEngine.Object.Destroy(driver.gameObject);
                if (Pose != null) UnityEngine.Object.Destroy(Pose.gameObject);
                if (AimPose != null) UnityEngine.Object.Destroy(AimPose.gameObject);
            }
        }
    }
}
