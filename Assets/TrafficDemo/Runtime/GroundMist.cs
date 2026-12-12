using UnityEngine;

namespace TrafficDemo
{
    // Slow, low-lying mist around the junction for the Fog weather: large soft horizontal puffs (0.2-1.4 m high) that drift
    // across the roads, tinted with the current fog colour so they melt into the distance fog. Turned on and off smoothly.
    // Budget: one particle system, at most maxParticles quads, camera-faded so the headset never looks through a sheet.
    public sealed class GroundMist : MonoBehaviour
    {
        public Material material;              // TrafficDemo/Mist with the generated puff texture
        public float radius = 34f;             // m around this transform (the junction centre)
        public int maxParticles = 70;
        public float opacity = 0.34f;
        public Vector2 heightRange = new Vector2(0.15f, 1.4f);
        public Vector2 sizeRange = new Vector2(5f, 10f);
        public Vector3 drift = new Vector3(0.35f, 0f, 0.12f);   // m/s
        ParticleSystem ps; Material mat; float level, goal; bool paused;
        public float Level => level;
        public bool On => goal > 0f;
        public int AliveCount => ps ? ps.particleCount : 0;
        public string State => ps ? $"playing={ps.isPlaying} paused={ps.isPaused} emitting={ps.isEmitting} em={ps.emission.enabled} rate={ps.emission.rateOverTime.constant} max={ps.main.maxParticles} t={ps.time:0.0} active={ps.gameObject.activeInHierarchy} goal={goal} level={level:0.00}" : "no system";

        void Awake() => Build();

        void Build()
        {
            if (ps) return;
            var go = new GameObject("Ground mist particles"); go.transform.SetParent(transform, false);
            ps = go.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.loop = true; main.playOnAwake = false; main.maxParticles = maxParticles; main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(16f, 26f); main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(sizeRange.x, sizeRange.y); main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.prewarm = false; main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate; // 70 puffs: cheap, and no pop-in when turning back
            var em = ps.emission; em.rateOverTime = maxParticles / 20f;
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(radius * 2f, heightRange.y - heightRange.x, radius * 2f);
            sh.position = new Vector3(0, (heightRange.x + heightRange.y) * 0.5f, 0);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(drift.x * 0.6f, drift.x * 1.4f); vel.y = new ParticleSystem.MinMaxCurve(-0.01f, 0.02f); vel.z = new ParticleSystem.MinMaxCurve(drift.z * 0.6f, drift.z * 1.4f);
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                                              new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.25f), new GradientAlphaKey(1, 0.75f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.HorizontalBillboard; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.maxParticleSize = 3f; r.sortMode = ParticleSystemSortMode.Distance;
            mat = material ? new Material(material) : new Material(Shader.Find("TrafficDemo/Mist") ?? Shader.Find("Sprites/Default"));
            r.sharedMaterial = mat;
        }

        // Instant = no fade (tests, first frame).
        public void Set(bool on, bool instant = false)
        {
            Build(); goal = on ? 1f : 0f;
            if (on && !ps.isPlaying) { ps.Play(); if (instant) { ps.Simulate(14f, true, false, false); ps.Play(); } }
            if (!on) { var em = ps.emission; em.enabled = false; } else { var em = ps.emission; em.enabled = true; }
            if (instant) level = goal;
            if (paused) ps.Pause();
        }

        public void Pause(bool p)
        {
            if (p == paused) return;   // called every frame: act on changes only (Play() each frame keeps restarting the system)
            paused = p; if (!ps) return;
            if (p) ps.Pause(); else if (goal > 0f || ps.particleCount > 0) ps.Play();
        }

        void LateUpdate()
        {
            if (!ps) return;
            level = Mathf.MoveTowards(level, goal, Time.unscaledDeltaTime / 2.5f);   // 2.5 s fade in / out
            var c = RenderSettings.fogColor; c.a = opacity * level;
            mat.color = c;
            if (level <= 0f && goal <= 0f && ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        void OnDestroy() { if (mat) Destroy(mat); }
    }
}
