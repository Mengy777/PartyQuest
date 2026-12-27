using UnityEngine;

namespace PartyQuest
{
    // A world-space menu usable with either controller or the desktop preview.
    public sealed class MapSelectionMenu
    {
        private GameObject root;
        private Collider baseButton, winterButton, closeButton;
        private Material panelMaterial, buttonMaterial, selectedMaterial, disabledMaterial;
        private HouseWorld world;

        public bool IsOpen => root != null;

        public void Show(Transform head, HouseWorld currentWorld)
        {
            if (IsOpen || currentWorld == null) return;
            world = currentWorld;
            var forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.1f) forward = Vector3.forward;
            root = new GameObject("Map selection");
            root.transform.SetPositionAndRotation(head.position + forward * 1.6f, Quaternion.LookRotation(forward, Vector3.up));
            panelMaterial = SurfaceMaterials.Create(new Color(0.08f, 0.11f, 0.16f));
            buttonMaterial = SurfaceMaterials.Create(new Color(0.16f, 0.23f, 0.30f));
            selectedMaterial = SurfaceMaterials.Create(new Color(0.13f, 0.46f, 0.45f));
            disabledMaterial = SurfaceMaterials.Create(new Color(0.20f, 0.21f, 0.24f));
            Box("Panel", Vector3.zero, new Vector3(1.3f, 0.89f, 0.045f), panelMaterial);
            Label("Map selection", new Vector3(0, 0.33f, -0.03f), 0.048f, Color.white);
            baseButton = Button("Base map", 0.14f, world.ActiveVariant == MapVariant.Base ? selectedMaterial : buttonMaterial);
            winterButton = Button(world.WinterAvailable ? "Winter DLC" : "Winter DLC (unavailable)", -0.05f,
                !world.WinterAvailable ? disabledMaterial : world.ActiveVariant == MapVariant.Winter ? selectedMaterial : buttonMaterial);
            closeButton = Button("Close", -0.24f, buttonMaterial);
            Label("Select with trigger", new Vector3(0, -0.38f, -0.03f), 0.024f, new Color(0.75f, 0.82f, 0.88f));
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

        private Collider Button(string text, float y, Material material)
        {
            var box = Box(text, new Vector3(0, y, -0.045f), new Vector3(1.08f, 0.15f, 0.035f), material);
            Label(text, new Vector3(0, y, -0.067f), 0.035f, Color.white);
            return box.GetComponent<Collider>();
        }

        private void Label(string text, Vector3 position, float size, Color color)
        {
            var obj = new GameObject("Label");
            obj.transform.SetParent(root.transform, false);
            obj.transform.localPosition = position;
            var label = obj.AddComponent<TextMesh>();
            label.text = text;
            label.fontSize = 48;
            label.characterSize = size;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.color = color;
        }

        public void SelectAt(Vector3 origin, Vector3 direction)
        {
            if (!IsOpen || !Physics.Raycast(origin, direction, out var hit, 5f, ~4, QueryTriggerInteraction.Ignore)) return;
            if (hit.collider == closeButton) { Close(); return; }
            if (hit.collider == baseButton) Choose(MapVariant.Base);
            else if (hit.collider == winterButton && world.WinterAvailable) Choose(MapVariant.Winter);
        }

        private void Choose(MapVariant variant)
        {
            var currentWorld = world;
            Close();
            currentWorld.SelectVariant(variant);
        }

        public void Close()
        {
            if (root != null) Object.Destroy(root);
            root = null;
            world = null;
            if (panelMaterial != null) Object.Destroy(panelMaterial);
            if (buttonMaterial != null) Object.Destroy(buttonMaterial);
            if (selectedMaterial != null) Object.Destroy(selectedMaterial);
            if (disabledMaterial != null) Object.Destroy(disabledMaterial);
            panelMaterial = buttonMaterial = selectedMaterial = disabledMaterial = null;
        }
    }
}
