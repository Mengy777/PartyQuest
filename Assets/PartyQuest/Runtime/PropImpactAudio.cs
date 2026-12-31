using UnityEngine;

namespace PartyQuest
{
    public sealed class PropImpactAudio : MonoBehaviour
    {
        private float next;
        private void OnCollisionEnter(Collision collision)
        {
            float speed = collision.relativeVelocity.magnitude;
            if (collision.contactCount == 0 || speed < 1.15f || Time.time < next) return;
            next = Time.time + 0.35f;
            WorldAudio.Play(WorldAudio.Effect.Impact, collision.GetContact(0).point,
                Mathf.Clamp01((speed - 0.8f) * 0.12f));
        }
    }
}