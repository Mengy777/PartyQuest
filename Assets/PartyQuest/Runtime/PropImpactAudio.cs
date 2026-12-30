using UnityEngine;

namespace PartyQuest
{
    public sealed class PropImpactAudio : MonoBehaviour
    {
        private float next;
        private void OnCollisionEnter(Collision collision)
        {
            float speed = collision.relativeVelocity.magnitude;
            if (speed < 0.55f || Time.time < next) return;
            next = Time.time + 0.10f;
            WorldAudio.Play(WorldAudio.Effect.Impact, collision.GetContact(0).point,
                Mathf.Clamp01(speed * 0.15f));
        }
    }
}