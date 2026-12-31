using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    // Labels use a fixed-resolution font atlas and are fitted to their own bounds.
    public sealed class MapSelectionMenu
    {
        private const int FontSize = 96;
        private const string Glyphs = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_yyyabcdefghijklmnopqrstuvwxyz{|}~";
        private readonly List<LabelMesh> labels = new List<LabelMesh>();
        private readonly List<Material> materials = new List<Material>();
        private GameObject root;
        private Collider baseButton, winterButton, closeButton, settingsButton, backButton;
        private Collider speedButton, turnButton, teleportButton, vignetteButton, resetButton;
        private HouseWorld world;
        private Transform menuHead;
        private bool settingsPage, utilityPage, calibrationPage, calibrateLeft = true, calibrateRotation;
        private bool sandboxPage, extrasPage, charactersPage;
        private bool lifePage, snapshotPage;
        private HouseLife life;
        private HouseActor selectedActor;
        private Collider lifeButton, nextActorButton, followActorButton, seatActorButton, pauseActorButton,
            roamActorButton, kitchenActorButton, placeActorButton, snapshotButton, saveWorldButton, loadWorldButton;
        private int sandboxPageIndex;
        private SandboxController sandbox;
        private Collider sandboxButton, extrasButton, categoryButton, previousButton, nextButton;
        private Collider clearSpawnedButton, floatButton, pauseButton, heightButton, hapticsButton, resetItemsButton, resetHouseButton;
        private bool confirmHouseReset;
        private readonly Collider[] spawnButtons = new Collider[3];
        private int calibrationAxis;
        private Collider utilityButton, saveButton, loadButton, effectsButton, ambienceButton;
        private Collider calibrationButton, sideButton, modeButton, axisButton, minusButton, plusButton, defaultsButton;
        private string status = "";
        private Font font;
        private Material textMaterial;
        private Shader shader;
        private bool fontDirty;

        public bool IsOpen => root != null;

        public void Show(Transform head, HouseWorld currentWorld)
        {
            if (IsOpen || currentWorld == null) return;
            world = currentWorld;
            menuHead = head;
            settingsPage = utilityPage = calibrationPage = sandboxPage = extrasPage = lifePage = snapshotPage = false;
            life = Object.FindFirstObjectByType<HouseLife>();
            selectedActor = life != null ? life.Nearest(head.position, head.forward) : null;
            sandbox = Object.FindFirstObjectByType<SandboxController>();
            if (sandbox != null) sandbox.Prepare(head);
            status = "";
            Build(head, world.ActiveVariant, world.WinterAvailable);
        }

#if UNITY_EDITOR
        public void ShowPreview(Transform head, MapVariant active, bool winterAvailable)
        {
            if (!IsOpen) Build(head, active, winterAvailable);
        }
#endif

        private void Build(Transform head, MapVariant active, bool winterAvailable)
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            shader = Resources.Load<Shader>("PartyQuestMenu");
            if (font == null || shader == null || !shader.isSupported)
            {
                Debug.LogError("PartyQuest map menu font or shader is unavailable.");
                return;
            }
            font.RequestCharactersInTexture(Glyphs, FontSize, FontStyle.Normal);
            Font.textureRebuilt += OnFontRebuilt;
            var forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.1f) forward = Vector3.forward;
            root = new GameObject("Map selection");
            root.transform.SetPositionAndRotation(head.position + forward * 1.6f, Quaternion.LookRotation(forward, Vector3.up));

            var panel = CreateMaterial(new Color(0.035f, 0.055f, 0.085f, 0.76f));
            panel.renderQueue = 2990;
            var normal = CreateMaterial(new Color(0.12f, 0.19f, 0.26f, 0.91f));
            var selected = CreateMaterial(new Color(0.04f, 0.36f, 0.32f, 0.95f));
            var disabled = CreateMaterial(new Color(0.09f, 0.12f, 0.16f));
            var accent = CreateMaterial(new Color(0.15f, 0.70f, 0.61f));
            textMaterial = CreateMaterial(Color.white, true);
            Box("Panel", Vector3.zero, new Vector3(1.38f, 1.08f, 0.035f), panel);
            if (lifePage)
            {
                Label("House life", new Vector3(0, 0.425f, -0.023f), 1.10f, 0.065f, Color.white);
                nextActorButton = Button("Person: " + (selectedActor != null ? selectedActor.CharacterName : "None") + "  >",
                    0.30f, 1.12f, selected, Color.white, 0.078f);
                followActorButton = Button("Follow player", 0.20f, 1.12f, normal, Color.white, 0.078f);
                seatActorButton = Button("Sit nearby", 0.10f, 1.12f, normal, Color.white, 0.078f);
                kitchenActorButton = Button("Visit kitchen", 0f, 1.12f, normal, Color.white, 0.078f);
                pauseActorButton = Button("Pause person", -0.10f, 1.12f, normal, Color.white, 0.078f);
                roamActorButton = Button("Resume roaming", -0.20f, 1.12f, normal, Color.white, 0.078f);
                placeActorButton = Button("Place in front", -0.30f, 1.12f, normal, Color.white, 0.078f);
                snapshotButton = Button("Save and load house", -0.39f, 1.12f, normal, Color.white, 0.078f);
                backButton = Button("Back", -0.49f, 0.48f, normal, Color.white, 0.075f, -0.29f);
                closeButton = Button("Close", -0.49f, 0.48f, normal, Color.white, 0.075f, 0.29f);
                RebuildLabels(); return;
            }
            if (snapshotPage)
            {
                Label("House snapshot", new Vector3(0, 0.425f, -0.023f), 1.10f, 0.065f, Color.white);
                saveWorldButton = Button("Save house state", 0.20f, 1.12f, normal, Color.white, 0.11f);
                loadWorldButton = Button(SandboxSnapshot.Exists ? "Load house state" : "No house save",
                    0.04f, 1.12f, normal, Color.white, 0.11f);
                resetHouseButton = Button(confirmHouseReset ? "Confirm reset house" : "Reset entire house", -0.12f, 1.12f, normal, Color.white, 0.11f);
                Label(status, new Vector3(0, -0.27f, -0.024f), 1.10f, 0.038f, Color.white);
                backButton = Button("Back", -0.44f, 0.48f, normal, Color.white, 0.095f, -0.29f);
                closeButton = Button("Close", -0.44f, 0.48f, normal, Color.white, 0.095f, 0.29f);
                RebuildLabels(); return;
            }
            if (sandboxPage)
            {
                Label("Sandbox catalog", new Vector3(0, 0.425f, -0.023f), 1.10f, 0.065f, Color.white);
                categoryButton = Button(charactersPage ? "Characters" : "Objects", 0.30f, 1.12f, selected, Color.white, 0.10f);
                int total = sandbox != null ? sandbox.Count(charactersPage) : 0;
                int pages = Mathf.Max(1, (total + 2) / 3);
                sandboxPageIndex = Mathf.Clamp(sandboxPageIndex, 0, pages - 1);
                for (int i = 0; i < 3; i++)
                {
                    int index = sandboxPageIndex * 3 + i;
                    spawnButtons[i] = index < total ? Button("Spawn " + sandbox.NameAt(charactersPage, index),
                        0.16f - i * 0.12f, 1.12f, normal, Color.white, 0.10f) : null;
                }
                previousButton = Button("Previous", -0.22f, 0.52f, normal, Color.white, 0.09f, -0.29f);
                nextButton = Button("Next", -0.22f, 0.52f, normal, Color.white, 0.09f, 0.29f);
                Label((sandboxPageIndex + 1) + " / " + pages + "   " + status,
                    new Vector3(0, -0.32f, -0.024f), 1.10f, 0.038f, Color.white);
                backButton = Button("Back", -0.44f, 0.48f, normal, Color.white, 0.095f, -0.29f);
                extrasButton = Button("Tools", -0.44f, 0.48f, normal, Color.white, 0.095f, 0.29f);
                RebuildLabels(); return;
            }
            if (extrasPage)
            {
                Label("Sandbox tools", new Vector3(0, 0.425f, -0.023f), 1.10f, 0.065f, Color.white);
                floatButton = Button("Float items: " + (SandboxController.FloatItems ? "On" : "Off"), 0.28f, 1.12f, normal, Color.white, 0.10f);
                pauseButton = Button("Pause spawned actors: " + (sandbox != null && sandbox.ActorsPaused ? "On" : "Off"), 0.16f, 1.12f, normal, Color.white, 0.10f);
                clearSpawnedButton = Button("Remove spawned", 0.04f, 1.12f, normal, Color.white, 0.10f);
                resetItemsButton = Button("Reset loose items", -0.08f, 1.12f, normal, Color.white, 0.10f);
                heightButton = Button("Reset virtual height", -0.20f, 1.12f, normal, Color.white, 0.10f);
                hapticsButton = Button("Haptics: " + (SandboxController.Haptics ? "On" : "Off"), -0.32f, 1.12f, normal, Color.white, 0.10f);
                backButton = Button("Back", -0.44f, 0.48f, normal, Color.white, 0.095f, -0.29f);
                closeButton = Button("Close", -0.44f, 0.48f, normal, Color.white, 0.095f, 0.29f);
                RebuildLabels(); return;
            }
            if (utilityPage)
            {
                Label("Save and audio", new Vector3(0, 0.425f, -0.023f), 1.10f, 0.065f, Color.white);
                Box("Divider", new Vector3(0, 0.345f, -0.025f), new Vector3(1.12f, 0.006f, 0.005f), accent);
                saveButton = Button("Save position", 0.25f, 1.12f, normal, Color.white, 0.10f);
                loadButton = Button(WorldSave.Exists ? "Load position" : "No saved position", 0.13f, 1.12f,
                    WorldSave.Exists ? normal : disabled, Color.white, 0.10f);
                effectsButton = Button("Effects: " + ComfortSettings.EffectsLabel, 0.01f, 1.12f, normal, Color.white, 0.10f);
                ambienceButton = Button("Ambience: " + ComfortSettings.AmbienceLabel, -0.11f, 1.12f, normal, Color.white, 0.10f);
                Label(string.IsNullOrEmpty(status) ? PerformanceMonitor.FramesPerSecond.ToString("F0") + " FPS  |  P95 " + PerformanceMonitor.P95Milliseconds.ToString("F1") + " ms" : status, new Vector3(0, -0.27f, -0.024f), 1.10f, 0.038f, Color.white);
                backButton = Button("Back", -0.44f, 0.48f, normal, Color.white, 0.095f, -0.29f);
                closeButton = Button("Close", -0.44f, 0.48f, normal, Color.white, 0.095f, 0.29f);
                RebuildLabels();
                return;
            }
            if (calibrationPage)
            {
                Label("Wrist calibration", new Vector3(0, 0.425f, -0.023f), 1.10f, 0.065f, Color.white);
                Box("Divider", new Vector3(0, 0.345f, -0.025f), new Vector3(1.12f, 0.006f, 0.005f), accent);
                sideButton = Button("Hand: " + (calibrateLeft ? "Left" : "Right"), 0.27f, 1.12f, normal, Color.white, 0.10f);
                modeButton = Button("Adjust: " + (calibrateRotation ? "Rotation" : "Position"), 0.15f, 1.12f, normal, Color.white, 0.10f);
                var calibration = WristCalibration.Load(calibrateLeft);
                Vector3 value = calibrateRotation ? calibration.euler : calibration.position * 1000f;
                float component = value[calibrationAxis];
                axisButton = Button("Axis " + "XYZ"[calibrationAxis] + ": " + component.ToString("F1") +
                    (calibrateRotation ? " deg" : " mm"), 0.03f, 1.12f, normal, Color.white, 0.10f);
                minusButton = Button("Decrease", -0.09f, 0.52f, normal, Color.white, 0.10f, -0.29f);
                plusButton = Button("Increase", -0.09f, 0.52f, normal, Color.white, 0.10f, 0.29f);
                defaultsButton = Button("Restore defaults", -0.21f, 1.12f, normal, Color.white, 0.10f);
                Label("Select axis to cycle", new Vector3(0, -0.30f, -0.024f), 1.10f, 0.038f, Color.white);
                backButton = Button("Back", -0.44f, 0.48f, normal, Color.white, 0.095f, -0.29f);
                closeButton = Button("Close", -0.44f, 0.48f, normal, Color.white, 0.095f, 0.29f);
                RebuildLabels();
                return;
            }
            if (settingsPage)
            {
                Label("Comfort settings", new Vector3(0, 0.425f, -0.023f), 1.10f, 0.065f, Color.white);
                Box("Divider", new Vector3(0, 0.345f, -0.025f), new Vector3(1.12f, 0.006f, 0.005f), accent);
                speedButton = Button("Move speed: " + ComfortSettings.SpeedLabel, 0.27f, 1.12f, normal, Color.white, 0.10f);
                turnButton = Button("Turn: " + ComfortSettings.TurnLabel, 0.15f, 1.12f, normal, Color.white, 0.10f);
                teleportButton = Button("Teleport: " + ComfortSettings.TeleportLabel, 0.03f, 1.12f, normal, Color.white, 0.10f);
                vignetteButton = Button("Comfort vignette: " + ComfortSettings.VignetteLabel, -0.09f, 1.12f, normal, Color.white, 0.10f);
                resetButton = Button("Reset loose items", -0.21f, 1.12f, normal, Color.white, 0.10f);
                calibrationButton = Button("Wrist calibration", -0.33f, 1.12f, normal, Color.white, 0.10f);
                Label(status, new Vector3(0, -0.385f, -0.024f), 1.10f, 0.038f, new Color(0.72f, 0.80f, 0.85f));
                backButton = Button("Back", -0.44f, 0.48f, normal, Color.white, 0.095f, -0.29f);
                closeButton = Button("Close", -0.44f, 0.48f, normal, Color.white, 0.095f, 0.29f);
                RebuildLabels();
                return;
            }
            Label("Map selection", new Vector3(0, 0.345f, -0.023f), 1.10f, 0.071f, Color.white);
            Box("Divider", new Vector3(0, 0.255f, -0.025f), new Vector3(1.12f, 0.006f, 0.005f), accent);
            baseButton = Button("Base map", 0.145f, 1.12f, active == MapVariant.Base ? selected : normal, Color.white);
            winterButton = Button("Winter DLC", 0.025f, 1.12f,
                !winterAvailable ? disabled : active == MapVariant.Winter ? selected : normal,
                winterAvailable ? Color.white : new Color(0.70f, 0.75f, 0.80f));
            sandboxButton = Button("Sandbox mods", -0.085f, 1.12f, selected, Color.white, 0.095f);
            lifeButton = Button("House life", -0.19f, 1.12f, normal, Color.white, 0.095f);
            settingsButton = Button("Comfort and items", -0.295f, 1.12f, normal, Color.white, 0.095f);
            utilityButton = Button("Save and audio", -0.40f, 1.12f, normal, Color.white, 0.095f);
            closeButton = Button("Close", -0.49f, 0.48f, normal, Color.white, 0.09f);
            RebuildLabels();
        }

        private Material CreateMaterial(Color color, bool atlas = false)
        {
            var material = new Material(shader);
            material.SetColor("_Color", color);
            material.SetFloat("_UseAtlas", atlas ? 1 : 0);
            material.SetFloat("_ZWrite", 0);
            material.renderQueue = atlas ? 3100 : 3000;
            materials.Add(material);
            return material;
        }

        private GameObject Box(string name, Vector3 position, Vector3 scale, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(root.transform, false);
            box.transform.localPosition = position;
            box.transform.localScale = scale;
            box.GetComponent<Renderer>().sharedMaterial = material;
            return box;
        }

        private Collider Button(string text, float y, float width, Material material, Color color, float height = 0.15f, float x = 0f)
        {
            var box = Box(text, new Vector3(x, y, -0.037f), new Vector3(width, height, 0.028f), material);
            Label(text, new Vector3(x, y, -0.055f), width * 0.86f, height * 0.42f, color);
            return box.GetComponent<Collider>();
        }

        private void Label(string text, Vector3 position, float width, float height, Color color)
        {
            var obj = new GameObject(text + " label");
            obj.transform.SetParent(root.transform, false);
            obj.transform.localPosition = position;
            var mesh = new Mesh { name = "Menu label " + text };
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = textMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            labels.Add(new LabelMesh(text, width, height, color, mesh));
        }

        private void OnFontRebuilt(Font changed)
        {
            if (changed == font) fontDirty = true;
        }

        public void Update()
        {
            if (IsOpen && fontDirty)
            {
                font.RequestCharactersInTexture(Glyphs, FontSize, FontStyle.Normal);
                RebuildLabels();
            }
        }

        private void RebuildLabels()
        {
            if (font.material != null) textMaterial.SetTexture("_MainTex", font.material.mainTexture);
            foreach (var label in labels) label.Rebuild(font, FontSize);
            fontDirty = false;
        }

        public void SelectAt(Vector3 origin, Vector3 direction)
        {
            if (!IsOpen || world == null ||
                !Physics.Raycast(origin, direction, out var hit, 5f, ~4, QueryTriggerInteraction.Ignore)) return;
            if (hit.collider == closeButton) { Close(); return; }
            if (snapshotPage)
            {
                if (hit.collider == backButton) { snapshotPage = false; lifePage = true; status = ""; confirmHouseReset = false; }
                else if (hit.collider == resetHouseButton && sandbox != null)
                {
                    if (confirmHouseReset) { status = sandbox.ResetHouse(); confirmHouseReset = false; }
                    else { confirmHouseReset = true; status = "Reset items, doors and people?"; }
                }
                else if (hit.collider == saveWorldButton) { confirmHouseReset = false; status = SandboxSnapshot.Save(life, sandbox); }
                else if (hit.collider == loadWorldButton) { if (SandboxSnapshot.Load()) return; status = "Load failed"; }
                else return;
                RebuildPage(); return;
            }
            if (lifePage)
            {
                if (hit.collider == backButton) lifePage = false;
                else if (hit.collider == snapshotButton) { lifePage = false; snapshotPage = true; confirmHouseReset = false; status = ""; }
                else if (hit.collider == nextActorButton && life != null && life.Actors.Count > 0)
                {
                    int index = life.Actors.IndexOf(selectedActor);
                    selectedActor = life.Actors[(index + 1) % life.Actors.Count];
                }
                else if (selectedActor != null)
                {
                    if (hit.collider == followActorButton) selectedActor.Command(LifeActivity.Follow, menuHead);
                    else if (hit.collider == seatActorButton) selectedActor.Command(LifeActivity.Seat, menuHead);
                    else if (hit.collider == kitchenActorButton) selectedActor.Command(LifeActivity.Kitchen, menuHead);
                    else if (hit.collider == pauseActorButton) selectedActor.Command(LifeActivity.Pause, menuHead);
                    else if (hit.collider == roamActorButton) selectedActor.Command(LifeActivity.Roam, menuHead);
                    else if (hit.collider == placeActorButton)
                    {
                        var player = Object.FindFirstObjectByType<QuestPlayer>();
                        if (player != null) selectedActor.PlaceAt(player.transform.position + Vector3.ProjectOnPlane(menuHead.forward, Vector3.up).normalized * 1.3f);
                    }
                    else return;
                }
                else return;
                RebuildPage(); return;
            }
            if (sandboxPage)
            {
                if (hit.collider == backButton) { sandboxPage = false; status = ""; }
                else if (hit.collider == extrasButton) { sandboxPage = false; extrasPage = true; status = ""; }
                else if (hit.collider == categoryButton) { charactersPage = !charactersPage; sandboxPageIndex = 0; status = ""; }
                else if (hit.collider == previousButton) sandboxPageIndex--;
                else if (hit.collider == nextButton) sandboxPageIndex++;
                else
                {
                    int slot = System.Array.IndexOf(spawnButtons, hit.collider);
                    if (slot < 0 || sandbox == null) return;
                    status = sandbox.Spawn(charactersPage, sandboxPageIndex * 3 + slot);
                }
                RebuildPage(); return;
            }
            if (extrasPage)
            {
                if (hit.collider == backButton) { extrasPage = false; sandboxPage = true; }
                else if (hit.collider == floatButton) SandboxController.ToggleFloat();
                else if (hit.collider == pauseButton && sandbox != null) sandbox.ToggleActors();
                else if (hit.collider == clearSpawnedButton && sandbox != null) sandbox.ClearSpawned();
                else if (hit.collider == resetItemsButton) InteractionQueries.ResetLooseItems();
                else if (hit.collider == heightButton)
                {
                    var player = Object.FindFirstObjectByType<QuestPlayer>();
                    if (player != null) player.ResetVirtualHeight();
                }
                else if (hit.collider == hapticsButton) SandboxController.ToggleHaptics();
                else return;
                RebuildPage(); return;
            }
            if (utilityPage)
            {
                if (hit.collider == backButton) { utilityPage = false; status = ""; }
                else if (hit.collider == saveButton)
                {
                    var player = Object.FindFirstObjectByType<QuestPlayer>();
                    if (player != null) { WorldSave.Save(player.transform, world.ActiveVariant); status = "Position saved"; }
                }
                else if (hit.collider == loadButton && WorldSave.Load()) return;
                else if (hit.collider == effectsButton) ComfortSettings.CycleEffects();
                else if (hit.collider == ambienceButton) ComfortSettings.CycleAmbience();
                else return;
                RebuildPage(); return;
            }
            if (calibrationPage)
            {
                if (hit.collider == backButton) { calibrationPage = false; RebuildPage(); return; }
                if (hit.collider == sideButton) calibrateLeft = !calibrateLeft;
                else if (hit.collider == modeButton) calibrateRotation = !calibrateRotation;
                else if (hit.collider == axisButton) calibrationAxis = (calibrationAxis + 1) % 3;
                else if (hit.collider == minusButton || hit.collider == plusButton || hit.collider == defaultsButton)
                {
                    var c = WristCalibration.Load(calibrateLeft);
                    if (hit.collider == defaultsButton) c = WristCalibration.Default(calibrateLeft);
                    else
                    {
                        float sign = hit.collider == plusButton ? 1f : -1f;
                        if (calibrateRotation) { var v = c.euler; v[calibrationAxis] += sign * 5f; c.euler = v; }
                        else { var v = c.position; v[calibrationAxis] = Mathf.Clamp(v[calibrationAxis] + sign * 0.005f, -0.25f, 0.25f); c.position = v; }
                    }
                    var player = Object.FindFirstObjectByType<QuestPlayer>();
                    if (player != null) player.SetWristCalibration(calibrateLeft, c);
                    else c.Save(calibrateLeft);
                }
                else return;
                RebuildPage(); return;
            }
            if (settingsPage)
            {
                if (hit.collider == backButton) { settingsPage = false; status = ""; }
                else if (hit.collider == speedButton) ComfortSettings.CycleSpeed();
                else if (hit.collider == turnButton) ComfortSettings.CycleTurn();
                else if (hit.collider == teleportButton) ComfortSettings.ToggleTeleport();
                else if (hit.collider == vignetteButton) ComfortSettings.ToggleVignette();
                else if (hit.collider == calibrationButton) { calibrationPage = true; RebuildPage(); return; }
                else if (hit.collider == resetButton) status = "Returned items: " + InteractionQueries.ResetLooseItems();
                else return;
                RebuildPage();
                return;
            }
            if (hit.collider == lifeButton) { lifePage = true; RebuildPage(); return; }
            if (hit.collider == sandboxButton) { sandboxPage = true; sandboxPageIndex = 0; status = ""; RebuildPage(); return; }
            if (hit.collider == utilityButton) { utilityPage = true; RebuildPage(); return; }
            if (hit.collider == settingsButton) { settingsPage = true; RebuildPage(); return; }
            if (hit.collider == baseButton) Choose(MapVariant.Base);
            else if (hit.collider == winterButton && world.WinterAvailable) Choose(MapVariant.Winter);
        }

        public bool PointerEnd(Vector3 origin, Vector3 direction, out Vector3 end)
        {
            end = origin + direction * 2f;
            if (!IsOpen) return false;
            var plane = new Plane(root.transform.forward, root.transform.position);
            float distance = 2f;
            if (plane.Raycast(new Ray(origin, direction), out float planeDistance) && planeDistance <= 5f)
                distance = planeDistance;
            end = origin + direction * distance;
            if (Physics.Raycast(origin, direction, out var hit, distance, ~4, QueryTriggerInteraction.Ignore)) end = hit.point;
            return true;
        }

        private void RebuildPage()
        {
            var currentWorld = world;
            var head = menuHead;
            var oldPosition = root.transform.position;
            var oldRotation = root.transform.rotation;
            ClearVisuals();
            world = currentWorld;
            menuHead = head;
            Build(head, world.ActiveVariant, world.WinterAvailable);
            if (root != null) root.transform.SetPositionAndRotation(oldPosition, oldRotation);
        }

        private void Choose(MapVariant variant)
        {
            var currentWorld = world;
            Close();
            currentWorld.SelectVariant(variant);
        }

        public void Close()
        {
            ClearVisuals();
            world = null;
            menuHead = null;
            settingsPage = false;
            calibrationPage = false;
            sandboxPage = extrasPage = lifePage = snapshotPage = false;
            life = null; selectedActor = null;
            sandbox = null;
            status = "";
        }

        private void ClearVisuals()
        {
            Font.textureRebuilt -= OnFontRebuilt;
            foreach (var label in labels) Release(label.Mesh);
            labels.Clear();
            foreach (var material in materials) Release(material);
            materials.Clear();
            if (root != null) root.SetActive(false);
            Release(root);
            root = null;
            font = null;
            textMaterial = null;
            fontDirty = false;
        }

        private static void Release(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        private sealed class LabelMesh
        {
            public readonly Mesh Mesh;
            private readonly string text;
            private readonly float width, height;
            private readonly Color color;

            public LabelMesh(string text, float width, float height, Color color, Mesh mesh)
            {
                this.text = text;
                this.width = width;
                this.height = height;
                this.color = color;
                Mesh = mesh;
            }

            public void Rebuild(Font font, int size)
            {
                var vertices = new List<Vector3>();
                var uv = new List<Vector2>();
                var indices = new List<int>();
                float pen = 0, minX = float.MaxValue, minY = float.MaxValue;
                float maxX = float.MinValue, maxY = float.MinValue;
                foreach (char c in text)
                {
                    if (!font.GetCharacterInfo(c, out var glyph, size, FontStyle.Normal)) continue;
                    if (glyph.maxX > glyph.minX && glyph.maxY > glyph.minY)
                    {
                        float x0 = pen + glyph.minX, x1 = pen + glyph.maxX;
                        float y0 = glyph.minY, y1 = glyph.maxY;
                        int n = vertices.Count;
                        vertices.Add(new Vector3(x0, y0, 0)); vertices.Add(new Vector3(x1, y0, 0));
                        vertices.Add(new Vector3(x1, y1, 0)); vertices.Add(new Vector3(x0, y1, 0));
                        uv.Add(glyph.uvBottomLeft); uv.Add(glyph.uvBottomRight);
                        uv.Add(glyph.uvTopRight); uv.Add(glyph.uvTopLeft);
                        indices.Add(n); indices.Add(n + 2); indices.Add(n + 1);
                        indices.Add(n); indices.Add(n + 3); indices.Add(n + 2);
                        minX = Mathf.Min(minX, x0); maxX = Mathf.Max(maxX, x1);
                        minY = Mathf.Min(minY, y0); maxY = Mathf.Max(maxY, y1);
                    }
                    pen += glyph.advance;
                }
                if (vertices.Count == 0) { Mesh.Clear(); return; }
                float scale = Mathf.Min(width / (maxX - minX), height / (maxY - minY));
                var center = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, 0);
                var colors = new Color[vertices.Count];
                for (int i = 0; i < vertices.Count; i++)
                {
                    vertices[i] = (vertices[i] - center) * scale;
                    colors[i] = color;
                }
                Mesh.Clear();
                Mesh.SetVertices(vertices);
                Mesh.SetUVs(0, uv);
                Mesh.colors = colors;
                Mesh.SetTriangles(indices, 0);
                Mesh.RecalculateBounds();
            }
        }
    }
}
