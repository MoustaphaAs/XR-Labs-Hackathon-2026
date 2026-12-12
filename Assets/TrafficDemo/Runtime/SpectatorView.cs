using UnityEngine;

namespace TrafficDemo
{
    // Jury camera: a few framed views of the junction with smooth transitions. V cycles; never affects orders.
    [RequireComponent(typeof(Camera))]
    public sealed class SpectatorView : MonoBehaviour
    {
        public enum View { Overview, Officer, TopDown, Orbit }
        public View current = View.Overview;
        public Transform officer;
        public Vector3 focus = new Vector3(0, 0, 0);
        public float smoothTime = 0.6f;
        float orbitYaw = 225f; Vector3 vel; Quaternion rotFrom; float rotT = 1f;

        public string Name => current switch
        {
            View.Overview => "Overview", View.Officer => "Behind the officer", View.TopDown => "Top-down", _ => "Slow orbit"
        };

        public void Next() { current = (View)(((int)current + 1) % 4); rotFrom = transform.rotation; rotT = 0f; }

        public void Snap() { Target(out var p, out var r); transform.SetPositionAndRotation(p, r); vel = Vector3.zero; rotT = 1f; }

        void Start() => Snap();

        void Target(out Vector3 pos, out Quaternion rot)
        {
            Vector3 o = officer ? officer.position : focus;
            switch (current)
            {
                case View.Officer:
                {
                    Vector3 back = officer ? -Flat(officer.forward) : Vector3.back;
                    pos = o + back * 9f + Vector3.up * 5.5f;
                    rot = Quaternion.LookRotation((o + Flat(-back) * 14f) - pos);
                    break;
                }
                case View.TopDown:
                    pos = focus + Vector3.up * 58f + Vector3.back * 6f; rot = Quaternion.LookRotation(focus - pos, Vector3.forward); break;
                case View.Orbit:
                    orbitYaw += Time.unscaledDeltaTime * 6f;
                    pos = focus + Quaternion.Euler(0, orbitYaw, 0) * new Vector3(0, 0, -32f) + Vector3.up * 19f;
                    rot = Quaternion.LookRotation(focus + Vector3.up * 1f - pos); break;
                default:
                    pos = focus + new Vector3(-22f, 17f, -24f); rot = Quaternion.LookRotation(focus + new Vector3(2f, 0f, 3f) - pos); break;
            }
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-4f ? Vector3.forward : v.normalized; }

        void LateUpdate()
        {
            Target(out var p, out var r);
            transform.position = Vector3.SmoothDamp(transform.position, p, ref vel, current == View.Orbit ? 0.15f : smoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
            if (rotT < 1f) { rotT = Mathf.Min(1f, rotT + Time.unscaledDeltaTime / smoothTime); transform.rotation = Quaternion.Slerp(rotFrom, r, Mathf.SmoothStep(0, 1, rotT)); }
            else transform.rotation = Quaternion.Slerp(transform.rotation, r, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
        }
    }
}
