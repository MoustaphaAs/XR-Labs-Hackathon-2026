using UnityEngine;

namespace TrafficDemo
{
    // Hand-ray cursor: a line from the hand and a small dot where it meets a panel.
    public sealed class RayCursor : MonoBehaviour
    {
        LineRenderer line; Transform dot; Renderer dotR;
        public void Init(Material lineMat, Material dotMat)
        {
            line = gameObject.AddComponent<LineRenderer>(); line.material = lineMat; line.positionCount = 2; line.widthMultiplier = 0.004f; line.useWorldSpace = true;
            line.startColor = new Color(1, 1, 1, 0.1f); line.endColor = new Color(1, 1, 1, 0.8f);
            var d = GameObject.CreatePrimitive(PrimitiveType.Sphere); Destroy(d.GetComponent<Collider>()); dot = d.transform; dot.SetParent(transform, false); dot.localScale = Vector3.one * 0.018f;
            dotR = d.GetComponent<Renderer>(); dotR.sharedMaterial = dotMat; Hide();
        }
        public void Show(Vector3 from, Vector3 to, bool pinching)
        {
            line.enabled = true; line.SetPosition(0, from); line.SetPosition(1, to);
            dot.gameObject.SetActive(true); dot.position = to; dot.localScale = Vector3.one * (pinching ? 0.012f : 0.02f);
        }
        public void Hide() { if (line) line.enabled = false; if (dot) dot.gameObject.SetActive(false); }
    }
}
