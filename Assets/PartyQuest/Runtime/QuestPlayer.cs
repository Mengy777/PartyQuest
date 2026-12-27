using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace PartyQuest
{
    public sealed class QuestPlayer : MonoBehaviour
    {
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

        private void Awake()
        {
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
            motor = gameObject.AddComponent<CharacterController>();
            motor.height = 1.7f;
            motor.radius = 0.22f;
            motor.center = new Vector3(0, 0.85f, 0);
            motor.stepOffset = 0.25f;

            head = new GameObject("Head").transform;
            head.SetParent(transform, false);
            head.localPosition = new Vector3(0, 1.65f, 0);
            var camera = head.gameObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.06f;
            camera.farClipPlane = 70f;
            camera.clearFlags = CameraClearFlags.Skybox;
            head.gameObject.AddComponent<AudioListener>();

            headPosition = Action("Head position", "<XRHMD>/centerEyePosition");
            headRotation = Action("Head rotation", "<XRHMD>/centerEyeRotation");
            move = Action("Move", "<XRController>{LeftHand}/primary2DAxis");
            turn = Action("Turn", "<XRController>{RightHand}/primary2DAxis");
            teleport = Action("Teleport", "<XRController>{RightHand}/primaryButton", InputActionType.Button);
            mapMenuAction = Action("Map selection", "<XRController>{LeftHand}/secondaryButton", InputActionType.Button);
            left = new Hand(this, "LeftHand");
            right = new Hand(this, "RightHand");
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
            head.localPosition = headPosition.ReadValue<Vector3>() + Vector3.up * originHeight;
            var rotation = headRotation.ReadValue<Quaternion>();
            if (Quaternion.Dot(rotation, rotation) > 0.1f) head.localRotation = rotation;
            left?.UpdatePose(originHeight);
            right?.UpdatePose(originHeight);
        }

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
                    left.Tick(mapMenu);
                    right.Tick(mapMenu);
                    return;
                }
                var stick = move.ReadValue<Vector2>();
                MovePlayer(stick, head.forward);
                float yaw = turn.ReadValue<Vector2>().x;
                if (Mathf.Abs(yaw) < 0.25f) snapReady = true;
                if (snapReady && Mathf.Abs(yaw) > 0.7f)
                {
                    transform.RotateAround(head.position, Vector3.up, Mathf.Sign(yaw) * 30f);
                    snapReady = false;
                }
                left.Tick(mapMenu);
                right.Tick(mapMenu);
                if (teleport.WasPressedThisFrame() && Physics.Raycast(right.Pose.position, right.Pose.forward, out var hit, 12f, ~4, QueryTriggerInteraction.Ignore)
                    && hit.collider.GetComponent<FloorSurface>() != null)
                    TeleportTo(hit.point);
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
                    if (mouse.leftButton.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame)
                        mapMenu.SelectAt(head.position, head.forward);
                    return;
                }
                var input = new Vector2(
                    (keyboard.dKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed ? 1 : 0),
                    (keyboard.wKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed ? 1 : 0));
                MovePlayer(input, head.forward);
                if (keyboard.eKey.wasPressedThisFrame)
                    TryDoor(head.position, head.forward);
                if (keyboard.fKey.wasPressedThisFrame)
                {
                    if (desktopHeld != null)
                    {
                        desktopHeld.Release(Vector3.zero);
                        desktopHeld = null;
                    }
                    else if (Physics.Raycast(head.position, head.forward, out var pickup, 3f, ~4, QueryTriggerInteraction.Ignore))
                    {
                        var item = pickup.collider.GetComponentInParent<Grabbable>();
                        if (item != null && item.TryHold()) desktopHeld = item;
                    }
                }
                if (desktopHeld != null) desktopHeld.Follow(head, 0.65f);
            }
        }

        private void ToggleMapMenu()
        {
            if (mapMenu.IsOpen) mapMenu.Close();
            else mapMenu.Show(head, FindFirstObjectByType<HouseWorld>());
        }

        private void MovePlayer(Vector2 input, Vector3 forward)
        {
            forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            var rightVector = Vector3.Cross(Vector3.up, forward);
            var horizontal = Vector3.ClampMagnitude(forward * input.y + rightVector * input.x, 1) * 1.7f;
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
            if (Physics.Raycast(origin, direction, out var hit, 3f, ~4, QueryTriggerInteraction.Ignore))
                hit.collider.GetComponentInParent<DoorHinge>()?.Toggle();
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
            private readonly ProceduralHand visual;
            private readonly GameObject beam;
            private readonly GameObject marker;
            private readonly bool canTeleport;
            private Grabbable held;
            private Vector3 previous;
            private Vector3 velocity;
            private bool triggerDown;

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
                visual = new ProceduralHand(Pose, hand == "RightHand");
                visual.Root.SetActive(false);
                canTeleport = hand == "RightHand";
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
                visual.Root.SetActive(true);
                Pose.localPosition = position.ReadValue<Vector3>() + Vector3.up * height;
                var q = rotation.ReadValue<Quaternion>();
                if (Quaternion.Dot(q, q) > 0.1f) Pose.localRotation = q;
            }

            public void Tick(MapSelectionMenu menu)
            {
                UpdatePointer();
                visual.SetPose(grip.ReadValue<float>(), trigger.ReadValue<float>(),
                    thumb.ReadValue<float>(), Time.deltaTime);
                bool pressing = trigger.ReadValue<float>() > 0.7f;
                if (menu.IsOpen)
                {
                    if (held != null) { held.Release(Vector3.zero); held = null; }
                    if (pressing && !triggerDown) menu.SelectAt(Pose.position, Pose.forward);
                    triggerDown = pressing;
                    return;
                }
                float dt = Mathf.Max(Time.deltaTime, 0.001f);
                velocity = Vector3.Lerp(velocity, (Pose.position - previous) / dt, 0.35f);
                previous = Pose.position;
                bool gripping = grip.ReadValue<float>() > 0.65f;
                if (gripping && held == null)
                {
                    var nearby = Physics.OverlapSphere(Pose.position, 0.24f, ~4, QueryTriggerInteraction.Ignore);
                    Grabbable nearest = null;
                    float distance = float.MaxValue;
                    foreach (var collider in nearby)
                    {
                        var item = collider.GetComponentInParent<Grabbable>();
                        if (item == null) continue;
                        float d = Vector3.Distance(Pose.position, item.transform.position);
                        if (d < distance) { nearest = item; distance = d; }
                    }
                    if (nearest != null && nearest.TryHold()) held = nearest;
                }
                if (held != null)
                {
                    if (gripping) held.Follow(Pose);
                    else { held.Release(velocity); held = null; }
                }
                if (pressing && !triggerDown) TryDoor(Pose.position, Pose.forward);
                triggerDown = pressing;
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
                    floor = hit.collider.GetComponent<FloorSurface>() != null;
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
                visual.Dispose();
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
