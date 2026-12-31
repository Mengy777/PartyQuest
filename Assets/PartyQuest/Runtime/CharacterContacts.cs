using System.Collections.Generic;
using UnityEngine;

namespace PartyQuest
{
    // The skeleton owns the contact capsules. Pushes affect only planar navigation.
    [DefaultExecutionOrder(120)]
    public sealed class CharacterContacts : MonoBehaviour
    {
        public enum Limb { None, LeftArm, RightArm, LeftLeg, RightLeg }
        private sealed class LinkData
        {
            public Transform a, b, volume;
            public CapsuleCollider shape;
            public Vector3 offset;
            public float radius;
            public Limb limb;
        }
        private readonly List<LinkData> links = new List<LinkData>();
        public const int ContactLayer = 8;
        private Rigidbody body;
        private HouseActor actor;
        private Vector3 recoil;
        private float lastPushTime = -1f;

        public void Link(Transform a, Transform b, float radius, Vector3 offset = default, Limb limb = Limb.None)
        {
            if (a == null || b == null) return;
            if (body == null)
            {
                body = gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true; body.useGravity = false;
            }
            var proxy = new GameObject("Body contact");
            proxy.layer = ContactLayer;
            proxy.transform.SetParent(transform, false);
            var shape = proxy.AddComponent<CapsuleCollider>(); shape.direction = 2;
            var link = new LinkData { a = a, b = b, volume = proxy.transform, shape = shape,
                radius = radius, offset = offset, limb = limb };
            links.Add(link); UpdateLink(link);
        }

        private void UpdateLink(LinkData link)
        {
            if (link.a == null || link.b == null) return;
            Vector3 offset = transform.TransformVector(link.offset);
            Vector3 a = link.a.position + offset, b = link.b.position + offset;
            float distance = Vector3.Distance(a, b);
            link.volume.position = (a + b) * 0.5f;
            if (distance > 0.001f) link.volume.rotation = Quaternion.FromToRotation(Vector3.forward, b - a);
            link.shape.radius = link.radius;
            link.shape.height = Mathf.Max(link.radius * 2f, distance + link.radius * 1.4f);
        }

        private void LateUpdate()
        {

            foreach (var link in links) UpdateLink(link);
        }
        public static CharacterContacts FromCollider(Collider c) =>
            c != null ? c.GetComponentInParent<CharacterContacts>() : null;

        public void Push(Vector3 velocity, Vector3 point)
        {
            if (lastPushTime == Time.fixedTime || velocity.sqrMagnitude < 0.04f) return;
            lastPushTime = Time.fixedTime;
            velocity.y = 0;
            recoil = Vector3.ClampMagnitude(recoil + velocity * 0.45f, 0.85f);
        }

        private void FixedUpdate()
        {
            if (recoil.sqrMagnitude < 0.0001f) return;
            if (actor == null) actor = GetComponent<HouseActor>();
            if (actor != null) actor.Push(recoil * Time.fixedDeltaTime);
            recoil *= Mathf.Exp(-6f * Time.fixedDeltaTime);
        }

        public void Freeze()
        {
            foreach (var link in links) UpdateLink(link);
            enabled = false;
        }
    }
}
