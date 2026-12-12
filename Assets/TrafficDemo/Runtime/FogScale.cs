using UnityEngine;

namespace TrafficDemo
{
    // Per-camera fog density (built-in pipeline): the jury's spectator camera renders the same fog a little thinner so traffic stays
    // readable from its distant viewpoints; the headset camera keeps the full density. Restored after the camera renders.
    [RequireComponent(typeof(Camera))]
    public sealed class FogScale : MonoBehaviour
    {
        public float scale = 0.6f;
        Camera cam; float saved; bool changed;
        void OnEnable() { cam = GetComponent<Camera>(); Camera.onPreCull += Pre; Camera.onPostRender += Post; }
        void OnDisable() { Camera.onPreCull -= Pre; Camera.onPostRender -= Post; }
        void Pre(Camera c) { if (c != cam || changed) return; saved = RenderSettings.fogDensity; RenderSettings.fogDensity = saved * scale; changed = true; }
        void Post(Camera c) { if (c != cam || !changed) return; RenderSettings.fogDensity = saved; changed = false; }
    }
}
