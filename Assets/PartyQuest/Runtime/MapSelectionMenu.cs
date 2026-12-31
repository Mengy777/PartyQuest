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
        private Collider primary, back;
        private HouseLife life;
        private Transform anchor;
        private bool choosing;
        private Font font;
        private Material textMaterial;
        private Shader shader;
        private bool fontDirty;

        public bool IsOpen => root != null;

        public void Show(Transform head, HouseWorld currentWorld)
        {
            if (IsOpen || currentWorld == null) return;
            life = currentWorld.GetComponent<HouseLife>();
            anchor = head;
            choosing = false;
            Build(head, currentWorld.ActiveVariant, currentWorld.WinterAvailable);
        }

#if UNITY_EDITOR
        public void ShowPreview(Transform head, MapVariant active, bool winterAvailable)
        {
            anchor = head; if (!IsOpen) Build(head, active, winterAvailable);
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
            root = new GameObject("PartyQuest welcome");
            root.transform.SetPositionAndRotation(head.position + forward * 1.6f, Quaternion.LookRotation(forward, Vector3.up));

            var panel = CreateMaterial(new Color(0.035f, 0.055f, 0.085f, 0.97f));
            panel.renderQueue = 2990;
            var normal = CreateMaterial(new Color(0.12f, 0.19f, 0.26f, 0.91f));
            var selected = CreateMaterial(new Color(0.04f, 0.36f, 0.32f, 0.95f));
            textMaterial = CreateMaterial(Color.white, true);
            Box("Panel", Vector3.zero, new Vector3(1.38f, 1.08f, 0.035f), panel);
            Label("P A R T Y Q U E S T", new Vector3(0, 0.39f, -0.03f), 1.1f, 0.046f, new Color(0.52f, 0.95f, 0.86f));
            Label(choosing ? "Choose a mode" : "PartyQuest", new Vector3(0, 0.225f, -0.03f), 1.15f, 0.115f, Color.white);
            primary = Button(choosing ? "Normal" : "New game", 0.015f, 1.1f, selected, Color.white);
            back = null;
            if (choosing)
            {
                Label("Free mode  /  Coming later", new Vector3(0, -0.16f, -0.03f), 1.1f, 0.052f, new Color(0.70f, 0.76f, 0.82f));
                back = Button("Back", -0.36f, 0.48f, normal, Color.white, 0.11f);
            }
            else Label("Point and press the right trigger", new Vector3(0, -0.24f, -0.03f), 1.15f, 0.043f, Color.white);
            RebuildLabels();
            Physics.SyncTransforms();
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
            box.GetComponent<Collider>().isTrigger = true;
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
            if (!IsOpen) return;
            var ray = new Ray(origin, direction);
            if (primary.Raycast(ray, out _, 5f))
            {
                if (choosing) { Close(); return; }
                choosing = true;
            }
            else if (back != null && back.Raycast(ray, out _, 5f)) choosing = false;
            else return;
            ClearVisuals();
            Build(anchor, MapVariant.Base, false);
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
            if (primary.Raycast(new Ray(origin, direction), out var hit, 5f)) end = hit.point;
            return true;
        }

        public void Close()
        {
            ClearVisuals();
            if (life != null) life.SetPaused(false);
            life = null; anchor = null;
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
