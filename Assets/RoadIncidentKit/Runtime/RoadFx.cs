using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RoadIncidents
{
    // Attach once to a world object. Keep it outside the camera and avatar hierarchies.
    public sealed class RoadFx : MonoBehaviour
    {
        public Light sun;
        public Transform weatherAnchor;
        public Weather initial=Weather.Sunny;
        public bool streetBed=true;
        // TrafficControlVR integration: fog never thinner than this (hides the cut edge of the city at the far plane),
        // particle budget scale (Focus 3), and the camera whose solid background is the sky (null = Camera.main).
        public float densityFloor=0f;
        public float particleScale=1f;
        public Camera viewCamera;
        public float fogDensity=0.058f; // Fog preset: dense smoky fog, about 50 % at 14 m and 90 % at 26 m (cars emerge ~25-30 m out)
        // TrafficControlVR integration: time of day (difficulty) modulates the weather's sky, fog, ambient and sun, and aims the sun.
        public struct DayLight
        {
            public float Pitch,Yaw,Power,Ambient; public Color Light,Sky,Fog;
            public static DayLight Neutral=>new DayLight{Pitch=48,Yaw=-35,Power=1,Ambient=1,Light=Color.white,Sky=Color.white,Fog=Color.white};
        }
        public DayLight Day {get;private set;}=DayLight.Neutral;
        bool dayAimed;
        public void SetDayLight(DayLight d){Day=d;dayAimed=true;target=Combine(baseTarget,d);}
        static Color Mul(Color a,Color b)=>new Color(a.r*b.r,a.g*b.g,a.b*b.b,1);
        static Target Combine(Target t,DayLight d)=>new Target(Mul(t.Sky,d.Sky),Mul(t.Fog,d.Fog),Mul(t.Ambient,d.Light)*d.Ambient,Mul(t.Light,d.Light),t.Power*d.Power,t.Density);
        public Weather Current {get;private set;}
        // TrafficControlVR integration: ambience level multiplier (lowered under result screens so the result sound stands out).
        public float Duck=1f;
        public bool Paused {get;private set;}
        ParticleSystem particles;
        Material flakes;
        AudioSource street,wind,showers;
        bool started,oldFog;
        Color oldFogColor,oldAmbient,oldLight,oldBackground;
        FogMode oldMode;
        float oldDensity,oldPower; Quaternion oldRot;
        Camera view;
        struct Target
        {
            public Color Sky,Fog,Ambient,Light;
            public float Power,Density;
            public Target(Color sky,Color fog,Color ambient,Color light,float power,float density)
            {Sky=sky;Fog=fog;Ambient=ambient;Light=light;Power=power;Density=density;}
        }
        Target target,baseTarget;
        public static Color Hex(uint v)
        {return new Color(((v>>16)&255)/255f,((v>>8)&255)/255f,(v&255)/255f);}
        internal static AudioSource Source(GameObject go,bool spatial,string clip,bool loop,float level)
        {
            var a=go.AddComponent<AudioSource>();a.playOnAwake=false;a.loop=loop;
            a.volume=level;a.spatialBlend=spatial?1:0;a.dopplerLevel=0;
            a.rolloffMode=AudioRolloffMode.Linear;a.minDistance=4;a.maxDistance=90;
            if(clip!=null)a.clip=Resources.Load<AudioClip>("RoadIncidents/"+clip);
            return a;
        }
        public void SetWeather(Weather w)
        {
            initial=Current=w;
            switch(w){
                case Weather.Cloudy:target=new Target(Hex(0x9caec0),Hex(0xa6b8c5),Hex(0x858f9e),Hex(0xe4efff),.76f,.008f);break;
                case Weather.Fog:target=new Target(Hex(0xb4bcbf),Hex(0xb4bcbf),Hex(0x8e9ca1),Hex(0xd6dcdc),.38f,fogDensity);break;
                case Weather.Rain:target=new Target(Hex(0x546978),Hex(0x8c9ea9),Hex(0x647987),Hex(0xb9cddd),.55f,.015f);break;
                case Weather.Snow:target=new Target(Hex(0xc3d1de),Hex(0xdce9f0),Hex(0x95acbe),Hex(0xecf5ff),.89f,.019f);break;
                default:target=new Target(Hex(0x7dbfeb),Hex(0xbcd9e9),Hex(0x898680),Hex(0xffebce),1.25f,.003f);break;
            }
            baseTarget=target;target=Combine(baseTarget,Day);
            if(!started)return;
            particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            if(w==Weather.Rain || w==Weather.Snow)
            {
                bool snow=w==Weather.Snow;
                var m=particles.main;m.maxParticles=Mathf.Max(50,Mathf.RoundToInt(1100*particleScale));m.simulationSpace=ParticleSystemSimulationSpace.World;
                m.startLifetime=snow?6.6f:1.04f;m.startSpeed=0f;
                m.startSize=snow?.044f:.027f;m.startColor=snow?new Color(.98f,1,1,.92f):new Color(.69f,.86f,1,.57f);
                var shape=particles.shape;shape.enabled=true;shape.shapeType=ParticleSystemShapeType.Box;shape.scale=new Vector3(23,1,23);
                var em=particles.emission;em.enabled=true;em.rateOverTime=(snow?142:720)*particleScale;
                var v=particles.velocityOverLifetime;v.enabled=true;v.space=ParticleSystemSimulationSpace.World;
                v.x=snow?.25f:1.15f;v.y=snow?-1.7f:-11f;v.z=.15f;
                var pr=particles.GetComponent<ParticleSystemRenderer>();
                pr.renderMode=snow?ParticleSystemRenderMode.Billboard:ParticleSystemRenderMode.Stretch;
                if(!snow){pr.velocityScale=.025f;pr.lengthScale=1.5f;}
                particles.Play(); if(Paused)particles.Pause();
            }
        }
        void OnEnable()
        {
            oldAmbient=RenderSettings.ambientLight;oldFog=RenderSettings.fog;oldMode=RenderSettings.fogMode;
            oldDensity=RenderSettings.fogDensity;oldFogColor=RenderSettings.fogColor;
            if(!sun)sun=RenderSettings.sun;
            if(sun){oldLight=sun.color;oldPower=sun.intensity;oldRot=sun.transform.rotation;}
            view=viewCamera?viewCamera:Camera.main;if(view)oldBackground=view.backgroundColor;
            var go=new GameObject("Local precipitation");go.transform.SetParent(transform,false);
            particles=go.AddComponent<ParticleSystem>();
            particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=particles.main;main.playOnAwake=false;main.loop=true;
            var r=go.GetComponent<ParticleSystemRenderer>();
            r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
            Shader s=Resources.Load<Shader>("RoadIncidents/WeatherSpeck");
            if(s){flakes=new Material(s);r.sharedMaterial=flakes;}
            street=Source(go,false,"Street",true,0);wind=Source(go,false,"Wind",true,0);
            showers=Source(go,false,"Rain",true,0);
            Paused=false;started=true;SetWeather(initial);Apply(1);
        }
        public void PauseEffects(bool pause)
        {
            if(pause==Paused || !started)return;
            Paused=pause;
            if(pause){particles.Pause();street.Pause();wind.Pause();showers.Pause();}
            else
            {
                if(Current==Weather.Rain || Current==Weather.Snow)particles.Play();
                street.UnPause();wind.UnPause();showers.UnPause();
            }
        }
        static void Mix(AudioSource a,float level,float t)
        {
            if(!a || !a.clip)return;
            if(level>0 && !a.isPlaying)a.Play();
            a.volume=Mathf.Lerp(a.volume,level,t);
            if(level==0 && a.volume<.001f)a.Stop();
        }
        void Apply(float t)
        {
            RenderSettings.fog=true;RenderSettings.fogMode=FogMode.ExponentialSquared;
            RenderSettings.fogDensity=Mathf.Lerp(RenderSettings.fogDensity,Mathf.Max(densityFloor,target.Density),t);
            RenderSettings.fogColor=Color.Lerp(RenderSettings.fogColor,target.Fog,t);
            RenderSettings.ambientLight=Color.Lerp(RenderSettings.ambientLight,target.Ambient,t);
            if(sun){sun.color=Color.Lerp(sun.color,target.Light,t);sun.intensity=Mathf.Lerp(sun.intensity,target.Power,t);
                if(dayAimed)sun.transform.rotation=Quaternion.Slerp(sun.transform.rotation,Quaternion.Euler(Day.Pitch,Day.Yaw,0),t);}
            if(view && view.clearFlags==CameraClearFlags.SolidColor)view.backgroundColor=Color.Lerp(view.backgroundColor,target.Sky,t);
            Mix(street,(streetBed?.24f:0)*Duck,t);Mix(wind,(Current==Weather.Snow?.29f:0)*Duck,t);
            Mix(showers,(Current==Weather.Rain?.32f:0)*Duck,t);
        }
        void LateUpdate()
        {
            if(!started || Paused)return;
            Transform a=weatherAnchor?weatherAnchor:(view?view.transform:transform);
            particles.transform.position=a.position+Vector3.up*8.6f;
            Apply(1-Mathf.Exp(-3*Time.deltaTime));
        }
        void OnDisable()
        {
            if(!started)return;started=false;
            RenderSettings.fog=oldFog;RenderSettings.fogColor=oldFogColor;
            RenderSettings.fogMode=oldMode;RenderSettings.fogDensity=oldDensity;RenderSettings.ambientLight=oldAmbient;
            if(sun){sun.color=oldLight;sun.intensity=oldPower;if(dayAimed)sun.transform.rotation=oldRot;}
            if(view)view.backgroundColor=oldBackground;
            if(particles)Destroy(particles.gameObject);
            if(flakes)Destroy(flakes);
        }
    }

    public static class LookAndBody
    {
        // Use the calibrated torso vector, never Camera.forward. Apply before arm IK.
        public static void Align(Transform visualRoot,Vector3 torsoForward,bool reliable,float modelYawCorrection,float dt)
        {
            Vector3 flat=Vector3.ProjectOnPlane(torsoForward,Vector3.up);
            if(!visualRoot || !reliable || flat.sqrMagnitude<.0001f || dt<=0)return;
            var goal=Quaternion.LookRotation(flat.normalized,Vector3.up)*Quaternion.Euler(0,modelYawCorrection,0);
            visualRoot.rotation=Quaternion.RotateTowards(visualRoot.rotation,goal,330*dt);
        }
        // Run once at import or spawn. 'template' must be a colour-capable lit material.
        // Clone templates so no shared original textures or materials are overwritten.
        public static Material ColourCopy(Material original,Material template,Color tint,Texture albedo=null)
        {
            if(!template)throw new System.ArgumentNullException("template");
            var m=new Material(template);
            if(!albedo && original)
            {
                if(original.HasProperty("_BaseMap"))albedo=original.GetTexture("_BaseMap");
                if(!albedo && original.HasProperty("_MainTex"))albedo=original.GetTexture("_MainTex");
            }
            string dst=m.HasProperty("_BaseMap")?"_BaseMap":"_MainTex";
            if(albedo && m.HasProperty(dst))
            {
                m.SetTexture(dst,albedo);
                if(original)
                {
                    string src=original.HasProperty("_BaseMap")?"_BaseMap":"_MainTex";
                    if(original.HasProperty(src))
                    {m.SetTextureScale(dst,original.GetTextureScale(src));m.SetTextureOffset(dst,original.GetTextureOffset(src));}
                }
            }
            if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",tint);
            if(m.HasProperty("_Color"))m.SetColor("_Color",tint);
            return m;
        }
    }
}
