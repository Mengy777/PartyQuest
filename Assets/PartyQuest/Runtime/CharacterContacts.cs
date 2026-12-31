using System.Collections.Generic;
using UnityEngine;

namespace PartyQuest
{
    // Simple kinematic contact volumes follow the skeleton. They never replace the render mesh.
    [DefaultExecutionOrder(120)]
    public sealed class CharacterContacts : MonoBehaviour
    {
        private sealed class LinkData
        {
            public Transform a, b, volume;
            public CapsuleCollider shape;
            public Vector3 offset;
            public float radius;
        }
        private readonly List<LinkData> links = new List<LinkData>();
        private Rigidbody body;

        public void Link(Transform a, Transform b, float radius, Vector3 offset = default)
        {
            if (a == null || b == null) return;
            if (body == null)
            {
                body = gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
            }
            var proxy = new GameObject("Body contact");
            proxy.transform.SetParent(transform, false);
            var shape = proxy.AddComponent<CapsuleCollider>();
            shape.direction = 2;
            var link = new LinkData { a = a, b = b, volume = proxy.transform, shape = shape, radius = radius, offset = offset };
            links.Add(link);
            UpdateLink(link);
        }

        private void UpdateLink(LinkData link)
        {
            if (link.a == null || link.b == null) return;
            Vector3 a = link.a.position + transform.TransformVector(link.offset);
            Vector3 b = link.b.position + transform.TransformVector(link.offset);
            float distance = Vector3.Distance(a, b);
            link.volume.position = (a + b) * 0.5f;
            if (distance > 0.001f) link.volume.rotation = Quaternion.FromToRotation(Vector3.forward, b - a);
            link.shape.radius = link.radius;
            link.shape.height = Mathf.Max(link.radius * 2f, distance + link.radius * 1.4f);
        }

        private void LateUpdate() { foreach (var link in links) UpdateLink(link); }
        public void Freeze()
        {
            foreach (var link in links) UpdateLink(link);
            enabled = false;
        }
    }
}
