using System.Collections.Generic;
using UnityEngine;

namespace PartyQuest
{
    // Small damped modes on hair tips and loose garment hems. The zero-weight
    // surface remains attached to the original skinned mesh at the seams.
    public sealed class CharacterSecondaryMotion
    {
        private sealed class Part
        {
            public SkinnedMeshRenderer renderer;
            public float contactScale = 1f;
        }
        private readonly List<Part> parts = new List<Part>();
        private Vector3 previous, velocity, offset, offsetVelocity;
        private bool initialized;
        private float nextContact;
        private static Camera view;
        private static readonly RaycastHit[] Hits = new RaycastHit[8];

        public void Add(string name, Mesh mesh, Vector3[] vertices, SkinnedMeshRenderer renderer)
        {
            string n = name.ToLowerInvariant();
            bool hair = n.Contains("hair") || n.Contains("ponytail");
            bool cloth = n.Contains("dress") || n.Contains("skirt") || n.Contains("shirt") || n.Contains("top")
                || n.Contains("jacket") || n.Contains("coat") || n.Contains("hood") || n.Contains("scarf")
                || n.Contains("backpack") || n.Contains("cape");
            if ((!hair && !cloth) || vertices.Length == 0 || mesh.blendShapeCount != 0) return;
            float low = float.MaxValue, high = float.MinValue;
            foreach (var v in vertices) { low = Mathf.Min(low, v.y); high = Mathf.Max(high, v.y); }
            float extent = high - low;
            if (extent < 0.035f) return;
            float amplitude = hair ? 0.024f : 0.012f;
            float region = extent * (hair ? 0.5f : 0.24f);
            var weights = new float[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
                weights[i] = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((vertices[i].y - low) / region));
            Vector3[] axes = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            string[] labels = { "sway right", "sway left", "sway forward", "sway back" };
            for (int axis = 0; axis < axes.Length; axis++)
            {
                var delta = new Vector3[vertices.Length];
                for (int i = 0; i < delta.Length; i++) delta[i] = axes[axis] * (amplitude * weights[i]);
                mesh.AddBlendShapeFrame(labels[axis], 100f, delta, null, null);
            }
            parts.Add(new Part { renderer = renderer });
        }

        public void Tick(Transform root, float deltaTime)
        {
            if (parts.Count == 0 || deltaTime <= 0f) return;
            float dt = Mathf.Min(deltaTime, 0.05f);
            if (!initialized) { previous = root.position; initialized = true; return; }
            Vector3 displacement = root.position - previous; previous = root.position;
            if (displacement.sqrMagnitude > 0.25f)
            { velocity = offset = offsetVelocity = Vector3.zero; return; }
            Vector3 localVelocity = root.InverseTransformDirection(displacement / dt);
            velocity = Vector3.Lerp(velocity, localVelocity, 1f - Mathf.Exp(-12f * dt));
            Vector3 target = Vector3.ClampMagnitude(new Vector3(-velocity.x, 0f, -velocity.z) * 0.013f, 0.022f);
            int steps = Mathf.CeilToInt(dt / 0.0125f); float step = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                offsetVelocity += ((target - offset) * 105f - offsetVelocity * 17f) * step;
                offset += offsetVelocity * step;
                if (offset.sqrMagnitude > 0.0009f) { offset = Vector3.ClampMagnitude(offset, 0.03f); offsetVelocity *= 0.5f; }
            }
            foreach (var p in parts)
            {
                if (p.renderer == null) continue;
                if (Time.time >= nextContact)
                {
                    if (view == null) view = Camera.main;
                    p.contactScale = 1f;
                    Vector3 motion = root.TransformDirection(offset);
                    if (motion.sqrMagnitude > 0.000004f && (view == null || (view.transform.position - root.position).sqrMagnitude < 144f))
                    {
                        Bounds bounds = p.renderer.bounds;
                        Vector3 origin = bounds.center; origin.y = bounds.min.y + 0.04f;
                        int count = Physics.SphereCastNonAlloc(origin, 0.018f, motion.normalized, Hits,
                            motion.magnitude + 0.02f, ~4, QueryTriggerInteraction.Ignore);
                        for (int i = 0; i < count; i++)
                        {
                            var hit = Hits[i];
                            if (hit.collider == null || hit.collider.transform.IsChildOf(root) ||
                                hit.collider.GetComponentInParent<PuppetPart>() != null) continue;
                            p.contactScale = Mathf.Min(p.contactScale, Mathf.Clamp01((hit.distance - 0.008f) / motion.magnitude));
                        }
                    }
                }
                float x = Mathf.Clamp(offset.x * p.contactScale / 0.024f, -1f, 1f) * 100f;
                float z = Mathf.Clamp(offset.z * p.contactScale / 0.024f, -1f, 1f) * 100f;
                p.renderer.SetBlendShapeWeight(0, Mathf.Max(0f, x));
                p.renderer.SetBlendShapeWeight(1, Mathf.Max(0f, -x));
                p.renderer.SetBlendShapeWeight(2, Mathf.Max(0f, z));
                p.renderer.SetBlendShapeWeight(3, Mathf.Max(0f, -z));
            }
            if (Time.time >= nextContact) nextContact = Time.time + 0.12f;
        }
    }
}
