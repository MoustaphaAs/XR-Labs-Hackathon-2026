using System.Collections.Generic;
using UnityEngine;
namespace RoadIncidents
{
    // One instance per collision site. Render-only fragments, with no simulation colliders.
    public sealed class ImpactBlocks : MonoBehaviour
    {
        class Part {public Transform tr;public Vector3 v,spin;public float bottom;}
        // TrafficControlVR: pieces never come closer than this to the player (the headset), so debris never reaches the officer.
        public static Transform KeepClearOf;
        public static float KeepClearRadius=2.5f;
        readonly List<Part> pool=new List<Part>();
        readonly List<Renderer> restore=new List<Renderer>();
        Material[] palette;
        int active;
        float age;
        AudioSource impact;
        public bool Playing { get {return active>0 && age<1.6f;} }
        public void Play(VehicleView a,VehicleView b,Vector3 hit)
        {
            if(!a||!b || active>0)return;
            transform.position=hit;
            if(!impact)impact=RoadFx.Source(gameObject,true,"Impact",false,.72f);
            if(impact.clip)impact.Play();
            if(palette==null)
            {
                palette=new[]{VehicleView.CreatePaint(a.paint),VehicleView.CreatePaint(b.paint),VehicleView.CreatePaint(RoadFx.Hex(0x243849)),VehicleView.CreatePaint(RoadFx.Hex(0xbcc9d0))};
            }
            for(int i=0;i<2;i++){
                var m=palette[i];var col=i==0?a.paint:b.paint;
                if(m.HasProperty("_Color"))m.SetColor("_Color",col);
                if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",col);
            }
            age=0;var random=new System.Random(147);
            AddVehicle(a,0,hit,random);AddVehicle(b,1,hit,random);
        }
        void AddVehicle(VehicleView car,int index,Vector3 hit,System.Random random)
        {
            foreach(var r in car.GetComponentsInChildren<Renderer>(false))if(r.enabled){r.enabled=false;restore.Add(r);}
            var s=VehicleSpec.Get(car.kind);
            float l=(float)s.Length,w=(float)s.Width,h=(float)s.Height;
            int rows=car.kind==VehicleClass.BoxTruck?7:4;
            for(int i=0;i<rows;i++)for(int j=0;j<2;j++)for(int k=0;k<2;k++)
            {
                int mat=k==0?index:((i+j)%3==0?3:2);
                if(active==pool.Count)pool.Add(new Part{tr=VehicleView.Piece(transform,"Breakaway",Vector3.zero,Vector3.one,palette[mat]).transform});
                Part p=pool[active++];p.tr.gameObject.SetActive(true);
                p.tr.GetComponent<Renderer>().sharedMaterial=palette[mat];
                var pos=car.transform.position+car.transform.rotation*new Vector3((j-.5f)*w*.5f,(k+.56f)*h*.48f,((i+.5f)/rows-.5f)*l);
                p.tr.SetPositionAndRotation(pos,car.transform.rotation);p.tr.localScale=new Vector3(w*.45f,h*.39f,l*.86f/rows);
                p.bottom=h*.195f;
                var dir=Vector3.ProjectOnPlane(pos-hit,Vector3.up).normalized;
                p.v=dir*(1.3f+2.6f*(float)random.NextDouble())+Vector3.up*(1.3f+2.8f*(float)random.NextDouble());
                p.spin=new Vector3(random.Next(-170,171),random.Next(-200,201),random.Next(-160,161));
            }
        }
        void Update()
        {
            if(!Playing)return;
            float dt=Mathf.Min(.04f,Time.unscaledDeltaTime);age+=Time.unscaledDeltaTime;
            for(int i=0;i<active;i++){
                var p=pool[i];p.v.y-=12f*dt;Vector3 at=p.tr.position+p.v*dt;
                if(at.y<transform.position.y+p.bottom)
                {
                    at.y=transform.position.y+p.bottom;p.v=new Vector3(p.v.x*.76f,Mathf.Abs(p.v.y)*.28f,p.v.z*.76f);p.spin*=.83f;
                }
                if(KeepClearOf)
                {
                    Vector3 off=at-KeepClearOf.position;off.y=0;
                    if(off.magnitude<KeepClearRadius)
                    {
                        Vector3 n=off.sqrMagnitude>1e-6f?off.normalized:Vector3.forward;
                        at=new Vector3(KeepClearOf.position.x,at.y,KeepClearOf.position.z)+n*KeepClearRadius;
                        float inward=Vector3.Dot(p.v,n);if(inward<0)p.v-=n*inward;
                    }
                }
                p.tr.position=at;p.tr.Rotate(p.spin*dt);
                if(age>=1.6f){at.y=transform.position.y+p.bottom;p.tr.position=at;p.tr.rotation=Quaternion.Euler(0,p.tr.eulerAngles.y,0);}
            }
        }
        public void ResetFx()
        {
            if(impact)impact.Stop();
            for(int i=0;i<active;i++)if(pool[i].tr)pool[i].tr.gameObject.SetActive(false);
            foreach(var r in restore)if(r)r.enabled=true;
            restore.Clear();active=0;age=0;
        }
        void OnDisable(){ResetFx();}
        void OnDestroy(){if(palette!=null)foreach(var m in palette)if(m)Destroy(m);}
    }
}
