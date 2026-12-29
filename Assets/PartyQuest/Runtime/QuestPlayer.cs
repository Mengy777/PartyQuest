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
        private bool snapReady = true;
        private Vector3 spawnPosition;
        private Quaternion spawnRotation;
        private Grabbable desktopHeld;
        private TextMesh interactionHint;
        private ComfortVignette vignette;
        private float snapPulse;
        private CharacterRig avatar;

        private void Awake()
        {
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
            motor = gameObject.AddComponent<CharacterController>();
            motor.height = 1.7f;
            motor.radius = 0.22f;
            motor.center = new Vector3(0, 0.85f, 0);
            motor.stepOffset = StepHeight;

            head = new GameObject("Head").transform;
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
            Application.onBeforeRender += UpdateTrackedPoses;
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

        private void UpdateTrackedPoses()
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
            if (position.sqrMagnitude > 0.0001f && position.y + originHeight > 0.75f)
                head.localPosition = position + Vector3.up * originHeight;
            var rotation = headRotation.ReadValue<Quaternion>();
            if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.centerEyeRotation, out Quaternion eyeRotation)) rotation = eyeRotation;
            else if (device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceRotation, out Quaternion deviceRotation)) rotation = deviceRotation;
            if (Quaternion.Dot(rotation, rotation) > 0.1f) head.localRotation = rotation;
            left?.UpdatePose(originHeight);
            right?.UpdatePose(originHeight);
            AlignAvatar();
        }

        private void AlignAvatar()
        {
            if (avatar == null || head == null) return;
            var targetYaw = Quaternion.Euler(0, head.localEulerAngles.y, 0);
            float difference = Quaternion.Angle(avatar.transform.localRotation, targetYaw);
            if (difference > 35f)
                avatar.transform.localRotation = Quaternion.RotateTowards(avatar.transform.localRotation,
                    targetYaw, Mathf.Max(0f, Time.deltaTime) * 120f);
            float scale = Mathf.Clamp(head.localPosition.y / 1.685f, 0.75f, 1.18f);
            avatar.transform.localScale = Vector3.one * scale;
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
                motor.enabled = false;
                transform.SetPositionAndRotation(spawnPosition, spawnRotation);
                motor.enabled = true;
                verticalSpeed = 0f;
            }
            if (InXR)
            {
                if (subsystems.Count == 0 || originHeight > 0) SetTrackingOrigin();
                UpdateTrackedPoses();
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
                float yaw = turn.ReadValue<Vector2>().x;
                if (Mathf.Abs(yaw) < 0.25f) snapReady = true;
                if (ComfortSettings.SmoothTurn)
                    transform.RotateAround(head.position, Vector3.up, yaw * 75f * Time.deltaTime);
                else if (snapReady && Mathf.Abs(yaw) > 0.7f)
                {
                    transform.RotateAround(head.position, Vector3.up, Mathf.Sign(yaw) * ComfortSettings.SnapDegrees);
                    snapReady = false;
                    snapPulse = 1f;
                }
                float motion = Mathf.Max(stick.magnitude, ComfortSettings.SmoothTurn ? Mathf.Abs(yaw) : 0f, snapPulse);
                vignette.Tick(motion, ComfortSettings.VignetteEnabled);
                snapPulse = Mathf.MoveTowards(snapPulse, 0f, Time.deltaTime * 3f);
                left.Tick(mapMenu);
                right.Tick(mapMenu);
                var hint = InteractionQueries.Hint(right.Pose.position, right.Pose.forward, true);
                if (string.IsNullOrEmpty(hint)) hint = InteractionQueries.Hint(left.Pose.position, left.Pose.forward, true);
                SetHint(hint);
                if (ComfortSettings.TeleportEnabled && teleport.WasPressedThisFrame()
                    && InteractionQueries.Raycast(right.Pose.position, right.Pose.forward, out var hit, 12f)
                    && InteractionQueries.CanTeleport(hit, motor.radius, motor.height))
                {
                    TeleportTo(hit.point);
                    right.Pulse(0.35f, 0.06f);
                }
            }
            else if (!Application.isMobilePlatform)
            {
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
                avatar.SetMotion(input, left.Pose, right.Pose, InXR);
            }
            forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            var rightVector = Vector3.Cross(Vector3.up, forward);
            var horizontal = Vector3.ClampMagnitude(forward * input.y + rightVector * input.x, 1) * ComfortSettings.MoveSpeed;
            if (motor.isGrounded && verticalSpeed < 0) verticalSpeed = -1f;
            verticalSpeed += -9.81f * Time.deltaTime;
            motor.Move((horizontal + Vector3.up * verticalSpeed) * Time.deltaTime);
        }

        private void TeleportTo(Vector3 point)
        {
            var offset = head.position - transform.position;
            offset.y = 0;
            motor.enabled = false;
            transform.position = point - offset + Vector3.up * 0.04f;
            motor.enabled = true;
            verticalSpeed = 0;
        }

        private static void TryDoor(Vector3 origin, Vector3 direction)
        {
            InteractionQueries.DoorAt(origin, direction)?.Toggle();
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
            Application.onBeforeRender -= UpdateTrackedPoses;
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
            private readonly InputAction position;
            private readonly InputAction rotation;
            private readonly InputAction grip;
            private readonly InputAction trigger;
            private readonly InputAction thumb;
            private readonly GameObject beam;
            private readonly GameObject marker;
            private readonly bool canTeleport;
            private readonly XRNode node;
            private Grabbable held;
            private Vector3 previous;
            private Vector3 velocity;
            private bool triggerDown;
            private bool gripDown;

            public Hand(QuestPlayer player, string hand)
            {
                string path = "<XRController>{" + hand + "}/";
                position = player.Action(hand + " position", path + "devicePosition");
                rotation = player.Action(hand + " rotation", path + "deviceRotation");
                grip = player.Action(hand + " grip", path + "grip");
                trigger = player.Action(hand + " trigger", path + "trigger");
                thumb = player.Action(hand + " thumb", path + "primaryButton");
                Pose = new GameObject(hand).transform;
                Pose.SetParent(player.transform, false);
                canTeleport = hand == "RightHand";
                node = canTeleport ? XRNode.RightHand : XRNode.LeftHand;
                beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
                beam.name = "Pointer beam";
                beam.layer = 2;
                UnityEngine.Object.Destroy(beam.GetComponent<Collider>());
                beam.GetComponent<Renderer>().sharedMaterial = SurfaceMaterials.Create(new Color(0.25f, 0.85f, 0.76f));
                beam.SetActive(false);
                marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                marker.name = "Teleport marker";
                marker.layer = 2;
                UnityEngine.Object.Destroy(marker.GetComponent<Collider>());
                marker.GetComponent<Renderer>().sharedMaterial = SurfaceMaterials.Create(new Color(0.3f, 0.9f, 0.65f));
                marker.SetActive(false);
            }

            public void UpdatePose(float height)
            {
                Pose.localPosition = position.ReadValue<Vector3>() + Vector3.up * height;
                var q = rotation.ReadValue<Quaternion>();
                if (Quaternion.Dot(q, q) > 0.1f) Pose.localRotation = q;
            }

            public void Tick(MapSelectionMenu menu)
            {
                UpdatePointer();
                bool pressing = trigger.ReadValue<float>() > 0.7f;
                if (menu.IsOpen)
                {
                    if (held != null) { held.Release(Vector3.zero); held = null; }
                    if (pressing && !triggerDown) menu.SelectAt(Pose.position, Pose.forward);
                    triggerDown = pressing;
                    gripDown = grip.ReadValue<float>() > 0.65f;
                    return;
                }
                float dt = Mathf.Max(Time.deltaTime, 0.001f);
                velocity = Vector3.Lerp(velocity, (Pose.position - previous) / dt, 0.35f);
                previous = Pose.position;
                bool gripping = grip.ReadValue<float>() > 0.65f;
                if (gripping && !gripDown && held == null)
                {
                    var nearest = InteractionQueries.NearestItem(Pose.position, 0.24f);
                    if (nearest != null && nearest.TryHold()) { held = nearest; Pulse(0.35f, 0.05f); }
                }
                gripDown = gripping;
                if (held != null)
                {
                    if (gripping) held.Follow(Pose);
                    else { held.Release(velocity); held = null; Pulse(0.18f, 0.035f); }
                }
                if (pressing && !triggerDown)
                {
                    var door = InteractionQueries.DoorAt(Pose.position, Pose.forward);
                    if (door != null) { door.Toggle(); Pulse(0.25f, 0.05f); }
                }
                triggerDown = pressing;
            }

            public void Pulse(float amplitude, float duration)
            {
                var device = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
                if (device.isValid && device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                    device.SendHapticImpulse(0, amplitude, duration);
            }

            private void UpdatePointer()
            {
                float length = 10f;
                bool floor = false;
                Vector3 point = Pose.position + Pose.forward * length;
                if (Physics.Raycast(Pose.position, Pose.forward, out var hit, length, ~4, QueryTriggerInteraction.Ignore))
                {
                    length = Mathf.Max(0.01f, hit.distance);
                    point = hit.point;
                    floor = canTeleport && ComfortSettings.TeleportEnabled && InteractionQueries.CanTeleport(hit);
                }
                beam.SetActive(true);
                beam.transform.position = Pose.position + Pose.forward * (length * 0.5f);
                beam.transform.rotation = Pose.rotation;
                beam.transform.localScale = new Vector3(0.006f, 0.006f, length);
                marker.SetActive(canTeleport && floor);
                if (canTeleport && floor)
                {
                    marker.transform.position = point + Vector3.up * 0.015f;
                    marker.transform.localScale = new Vector3(0.23f, 0.008f, 0.23f);
                }
            }
            public void Dispose()
            {
                if (held != null) held.Release(Vector3.zero);
                if (beam != null)
                {
                    UnityEngine.Object.Destroy(beam.GetComponent<Renderer>().sharedMaterial);
                    UnityEngine.Object.Destroy(beam);
                }
                if (marker != null)
                {
                    UnityEngine.Object.Destroy(marker.GetComponent<Renderer>().sharedMaterial);
                    UnityEngine.Object.Destroy(marker);
                }
            }
        }
    }
}
