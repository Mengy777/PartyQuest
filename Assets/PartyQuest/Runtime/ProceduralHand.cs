using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    // Controller-driven hands with a continuous palm and curved, articulated fingers.
    public sealed class ProceduralHand : IDisposable
    {
        public GameObject Root { get; private set; }
        private readonly float side;
        private readonly List<Mesh> meshes = new List<Mesh>();
        private readonly List<Material> materials = new List<Material>();
        private readonly Finger[] fingers;
        private float grip, index, thumb;

        public ProceduralHand(Transform parent, bool right)
        {
            side = right ? 1f : -1f;
            Root = new GameObject(right ? "Right hand" : "Left hand");
            Root.transform.SetParent(parent, false);
            Root.layer = 2;
            Root.AddComponent<LocalLightReceiver>();
            var skin = CreateSkin(new Color(0.63f, 0.37f, 0.25f), 0);
            var fingerSkin = CreateSkin(new Color(0.63f, 0.37f, 0.25f), 1);
            var nail = CreateSkin(new Color(0.76f, 0.51f, 0.43f), 2);
            var sleeve = CreateMaterial(new Color(0.09f, 0.13f, 0.18f));
            var seam = CreateMaterial(new Color(0.19f, 0.24f, 0.28f));

            // z, thickness, width. The forearm narrows at the wrist and widens into the palm.
            AddRings("Forearm and palm", new float[,]
            {
                {-0.205f,0.027f,0.036f},{-0.175f,0.026f,0.034f},{-0.135f,0.023f,0.030f},
                {-0.105f,0.018f,0.026f},{-0.080f,0.017f,0.027f},{-0.057f,0.019f,0.034f},
                {-0.030f,0.021f,0.040f},{-0.005f,0.020f,0.041f},{0.018f,0.018f,0.040f},
                {0.031f,0.016f,0.039f},{0.040f,0.012f,0.034f},{0.047f,0.007f,0.024f},
                {0.052f,0.002f,0.010f}
            }, skin);
            AddRings("Sleeve", new float[,]
            {
                {-0.235f,0.035f,0.044f},{-0.220f,0.034f,0.043f},
                {-0.180f,0.031f,0.039f},{-0.164f,0.030f,0.037f}
            }, sleeve);
            AddRings("Sleeve seam", new float[,]
            {
                {-0.170f,0.031f,0.038f},{-0.166f,0.031f,0.038f},{-0.163f,0.030f,0.037f}
            }, seam);

            fingers = new[]
            {
                new Finger(this, "Index", new Vector3(0,0.027f,0.031f), new Vector3(0,0.08f,1),
                    new Vector3(-side,0,0), Vector3.right * side, 0.076f, 0.0091f, fingerSkin, nail, false),
                new Finger(this, "Middle", new Vector3(0,0.009f,0.038f), new Vector3(0,0.015f,1),
                    new Vector3(-side,0,0), Vector3.right * side, 0.084f, 0.0096f, fingerSkin, nail, false),
                new Finger(this, "Ring", new Vector3(0,-0.011f,0.035f), new Vector3(0,-0.055f,1),
                    new Vector3(-side,0,0), Vector3.right * side, 0.078f, 0.0090f, fingerSkin, nail, false),
                new Finger(this, "Little", new Vector3(0,-0.029f,0.026f), new Vector3(0,-0.13f,1),
                    new Vector3(-side,0,0), Vector3.right * side, 0.062f, 0.0075f, fingerSkin, nail, false),
                new Finger(this, "Thumb", new Vector3(-side*0.006f,0.023f,-0.052f),
                    new Vector3(-side*0.38f,0.64f,0.67f), new Vector3(-side*0.9f,-0.55f,0.1f),
                    Vector3.up, 0.067f, 0.0110f, fingerSkin, nail, true)
            };
            SetPose(0, 0, 0, 1);
        }

        private Material CreateSkin(Color color, int part)
        {
            var shader = Resources.Load<Shader>("PartyQuestHandSkin");
            if (shader == null || !shader.isSupported) throw new InvalidOperationException("Hand skin shader unavailable.");
            var material = new Material(shader);
            material.SetColor("_Color", color);
            material.SetFloat("_Part", part);
            material.SetFloat("_Side", side);
            materials.Add(material);
            return material;
        }

        private Material CreateMaterial(Color color)
        {
            var material = SurfaceMaterials.Create(color);
            materials.Add(material);
            return material;
        }

        private GameObject MeshObject(string name, Mesh mesh, Material material)
        {
            meshes.Add(mesh);
            var obj = new GameObject(name);
            obj.layer = 2;
            obj.transform.SetParent(Root.transform, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return obj;
        }

        private void AddRings(string name, float[,] profile, Material material)
        {
            const int sides = 40, subdivisions = 4;
            int controls = profile.GetLength(0);
            int rings = (controls - 1) * subdivisions + 1;
            var vertices = new Vector3[rings * sides];
            var uv = new Vector2[rings * sides];
            var triangles = new int[(rings - 1) * sides * 6];
            float[] knuckleY = { 0.027f, 0.009f, -0.011f, -0.029f };
            for (int r = 0; r < rings; r++)
            {
                int segment = Mathf.Min(r / subdivisions, controls - 2);
                float t = (float)(r - segment * subdivisions) / subdivisions;
                float z = Profile(profile, segment, 0, t);
                float thickness = Profile(profile, segment, 1, t);
                float width = Profile(profile, segment, 2, t);
                for (int j = 0; j < sides; j++)
                {
                    float angle = j * Mathf.PI * 2f / sides;
                    float cosine = Mathf.Cos(angle), sine = Mathf.Sin(angle);
                    float y = sine * width;
                    float dorsal = Mathf.Max(0, cosine * side);
                    float palm = Mathf.Max(0, -cosine * side);
                    float tendons = 0;
                    foreach (float ky in knuckleY)
                    {
                        float spread = Mathf.Lerp(0.42f, 1f, Mathf.InverseLerp(-0.08f, 0.035f, z));
                        tendons += Mathf.Exp(-Mathf.Pow((y-ky*spread)/0.0045f,2));
                    }
                    float knuckles = 0;
                    for (int k = 0; k < knuckleY.Length; k++)
                    {
                        float kz = k == 1 ? 0.032f : k == 3 ? 0.021f : 0.027f;
                        knuckles += Mathf.Exp(-Mathf.Pow((y-knuckleY[k])/0.009f,2)
                            -Mathf.Pow((z-kz)/0.014f,2));
                    }
                    float ridge = 1 + dorsal * (0.19f * tendons * Mathf.Exp(-Mathf.Pow((z+0.008f)/0.060f,2))
                        + 0.23f * knuckles);
                    float thenar = palm * 0.22f * Mathf.Exp(-Mathf.Pow((y-0.020f)/0.018f,2)
                        -Mathf.Pow((z+0.043f)/0.032f,2));
                    vertices[r*sides+j] = new Vector3(cosine * thickness * (ridge + thenar), y, z);
                    uv[r*sides+j] = new Vector2(cosine, (float)r/(rings-1));
                }
            }
            ConnectRings(triangles, rings, sides);
            var mesh = new Mesh { name = name, vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            MeshObject(name, mesh, material);
        }

        private static float Profile(float[,] values, int i, int column, float t)
        {
            int last = values.GetLength(0)-1;
            float a = values[Mathf.Max(0,i-1),column], b = values[i,column];
            float c = values[Mathf.Min(last,i+1),column], d = values[Mathf.Min(last,i+2),column];
            return 0.5f * ((2*b) + (-a+c)*t + (2*a-5*b+4*c-d)*t*t + (-a+3*b-3*c+d)*t*t*t);
        }

        private static void ConnectRings(int[] triangles, int rings, int sides)
        {
            int t = 0;
            for (int r = 0; r < rings - 1; r++)
                for (int j = 0; j < sides; j++)
                {
                    int a = r * sides + j, b = r * sides + (j + 1) % sides;
                    int c = a + sides, d = b + sides;
                    triangles[t++] = a; triangles[t++] = b; triangles[t++] = d;
                    triangles[t++] = a; triangles[t++] = d; triangles[t++] = c;
                }
        }

        public void SetPose(float gripValue, float triggerValue, float thumbValue, float deltaTime)
        {
            float speed = Mathf.Max(deltaTime, 0f) * 12f;
            float g = Mathf.MoveTowards(grip, Mathf.Clamp01(gripValue), speed);
            float i = Mathf.MoveTowards(index, Mathf.Max(Mathf.Clamp01(triggerValue), g * 0.35f), speed);
            float t = Mathf.MoveTowards(thumb, Mathf.Max(Mathf.Clamp01(thumbValue), g * 0.65f), speed);
            if (Mathf.Abs(g-grip) + Mathf.Abs(i-index) + Mathf.Abs(t-thumb) < 0.001f) return;
            grip = g; index = i; thumb = t;
            for (int f = 0; f < fingers.Length; f++)
                fingers[f].Pose(f == 0 ? index : f == 4 ? thumb : grip);
        }

        public void Dispose()
        {
            foreach (var mesh in meshes) Release(mesh);
            foreach (var material in materials) Release(material);
            Release(Root);
            Root = null;
        }

        private static void Release(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        private sealed class Finger
        {
            private const int Rings = 19, Sides = 12;
            private readonly Mesh mesh;
            private readonly Transform nail;
            private readonly Vector3 start, initial, curl, dorsal;
            private readonly float length, radius;
            private readonly bool isThumb;
            private readonly Vector3[] vertices = new Vector3[Rings * Sides];

            public Finger(ProceduralHand hand, string name, Vector3 start, Vector3 direction,
                Vector3 curlDirection, Vector3 dorsalDirection, float length, float radius,
                Material skin, Material nailMaterial, bool isThumb)
            {
                this.start = start;
                initial = direction.normalized;
                curl = Vector3.ProjectOnPlane(curlDirection, initial).normalized;
                dorsal = Vector3.ProjectOnPlane(dorsalDirection, initial).normalized;
                this.length = length; this.radius = radius; this.isThumb = isThumb;
                var triangles = new int[(Rings-1) * Sides * 6];
                ConnectRings(triangles, Rings, Sides);
                mesh = new Mesh { name = name + " skin" };
                mesh.MarkDynamic();
                var uv = new Vector2[Rings * Sides];
                for (int r = 0; r < Rings; r++)
                    for (int j = 0; j < Sides; j++)
                        uv[r*Sides+j] = new Vector2(Mathf.Cos(j*Mathf.PI*2f/Sides), (float)r/(Rings-1));
                mesh.vertices = vertices;
                mesh.uv = uv;
                mesh.triangles = triangles;
                hand.MeshObject(name, mesh, skin);
                var nailObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                nailObject.name = name + " nail";
                nailObject.layer = 2;
                Release(nailObject.GetComponent<Collider>());
                nailObject.transform.SetParent(hand.Root.transform, false);
                nailObject.GetComponent<Renderer>().sharedMaterial = nailMaterial;
                nailObject.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                nail = nailObject.transform;
                Pose(0);
            }

            private float Angle(float t, float bend)
            {
                float a = isThumb ? 5f + bend*20f : 5f + bend*38f;
                float b = isThumb ? 7f + bend*34f : 8f + bend*65f;
                float c = isThumb ? 4f + bend*22f : 5f + bend*49f;
                return (a + b * Smooth(0.34f,0.52f,t) + c * Smooth(0.66f,0.84f,t)) * Mathf.Deg2Rad;
            }

            private static float Smooth(float a, float b, float x)
            {
                float t = Mathf.Clamp01((x-a)/(b-a));
                return t*t*(3f-2f*t);
            }

            private Vector3 Direction(float t, float bend)
            {
                float angle = Angle(t,bend);
                return (initial * Mathf.Cos(angle) + curl * Mathf.Sin(angle)).normalized;
            }

            public void Pose(float bend)
            {
                Vector3 center = start;
                Vector3 tangent = initial, back = dorsal;
                for (int r = 0; r < Rings; r++)
                {
                    float t = (float)r / (Rings-1);
                    if (r > 0) center += Direction((r-0.5f)/(Rings-1), bend) * (length/(Rings-1));
                    tangent = Direction(t,bend);
                    back = (Quaternion.FromToRotation(initial,tangent) * dorsal).normalized;
                    var width = Vector3.Cross(tangent,back).normalized;
                    float tip = t < 0.84f ? 1f : Mathf.Sqrt(Mathf.Max(0.003f, 1f - Mathf.Pow((t-0.84f)/0.16f, 2)));
                    float joint = 1f + 0.12f * Mathf.Exp(-Mathf.Pow((t-0.43f)/0.09f,2))
                        + 0.075f * Mathf.Exp(-Mathf.Pow((t-0.75f)/0.08f,2));
                    float rad = radius * (1f - 0.27f*t) * tip * joint;
                    for (int j = 0; j < Sides; j++)
                    {
                        float angle = j * Mathf.PI * 2f / Sides;
                        vertices[r*Sides+j] = center + back * (Mathf.Cos(angle)*rad*0.88f)
                            + width * (Mathf.Sin(angle)*rad);
                    }
                }
                mesh.vertices = vertices;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                float nailRadius = radius * 0.73f;
                nail.localPosition = center - tangent * (length*0.13f) + back * (nailRadius*0.78f);
                nail.localRotation = Quaternion.LookRotation(tangent,back);
                nail.localScale = new Vector3(nailRadius*1.38f,0.0018f,length*0.20f);
            }
        }
    }
}
