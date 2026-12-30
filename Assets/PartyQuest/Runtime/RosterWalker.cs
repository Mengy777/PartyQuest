using UnityEngine;

namespace PartyQuest
{
    // Ground-checked routes use the same stair step limit as the player.
    public sealed class RosterWalker : MonoBehaviour
    {
        private CharacterRig rig;
        private Vector3 home, destination;
        private float phase, wait;
        private bool outbound;
        private Quaternion homeRotation;
        private Camera view;

        public void Initialize(CharacterRig character, int index, Vector3 goal)
        {
            rig = character;
            home = transform.position;
            homeRotation = transform.rotation;
            destination = goal;
            phase = index * 1.73f;
            wait = 2f + index % 4;
            outbound = true;
        }

        private void Update()
        {
            if (rig == null) return;
            if (view == null) view = Camera.main;
            if (view != null && (view.transform.position - transform.position).sqrMagnitude > 100f)
            { rig.SetAmbientMotion(0f, phase); return; }
            phase += Time.deltaTime;
            if (wait > 0f) { wait -= Time.deltaTime; rig.SetAmbientMotion(0f, phase); return; }
            Vector3 goal = outbound ? destination : home;
            Vector3 delta = goal - transform.position;
            delta.y = 0f;
            if (delta.magnitude < 0.04f)
            {
                outbound = !outbound;
                wait = 2.5f + Mathf.Abs(Mathf.Sin(phase)) * 3f;
                rig.SetAmbientMotion(0f, phase);
                return;
            }
            Vector3 direction = delta.normalized;
            float distance = Mathf.Min(delta.magnitude, 0.42f * Time.deltaTime);
            Vector3 next = transform.position + direction * distance;
            bool ground = Physics.Raycast(next + Vector3.up * 0.38f, Vector3.down, out var hit, 0.79f,
                ~4, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.70f
                && Mathf.Abs(hit.point.y - transform.position.y) < QuestPlayer.StepHeight + 0.025f;
            if (ground)
            {
                next.y = hit.point.y + 0.015f;
                // Lift the sweep above the step so stair risers do not block it.
                float sweepY = Mathf.Max(transform.position.y, next.y);
                var a = new Vector3(transform.position.x, sweepY + 0.32f, transform.position.z);
                var b = new Vector3(transform.position.x, sweepY + 1.55f, transform.position.z);
                if (!Physics.CapsuleCast(a, b, 0.17f, direction, distance + 0.04f, ~4,
                    QueryTriggerInteraction.Ignore))
                {
                    transform.position = next;
                    var facing = Quaternion.LookRotation(direction, Vector3.up);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, facing, 110f * Time.deltaTime);
                    rig.SetAmbientMotion(1f, phase);
                    return;
                }
            }
            // A blocked route is retried after a pause. Never cross a gap or wall.
            wait = 1.5f;
            rig.SetAmbientMotion(0f, phase);
        }
    }
}