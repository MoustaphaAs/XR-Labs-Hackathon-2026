using System.Collections.Generic;
using UnityEngine;
namespace RoadIncidents
{
    // Attach to a centred visual pivot. Local +Z is the nose, Y=0 is the road.
    public sealed class VehicleView : MonoBehaviour
    {
        public VehicleClass kind;
        public Color paint=new Color(.06f,.28f,.8f);
        public Material litTemplate;
        // TrafficControlVR: per-part materials from the game's vehicle library (null = the kit's own flat colour).
        public Material paintMaterial;
        public static System.Func<VehicleView,string,bool,Color,Material> PartMaterial;
        readonly Dictionary<Color,Material> materials=new Dictionary<Color,Material>();
        readonly List<GameObject> left=new List<GameObject>(),right=new List<GameObject>();
        GameObject blueL,blueR;
        AudioSource siren,horn;
        GameObject shell;
        VehicleSpec spec;
        double nextHorn;
        bool built,soundPaused;
        static readonly string[] HornNames={"Car_Short_01","Car_Short_02","Car_Short_03","Car_Long_01","Car_Long_02","Car_Double_01","Car_Double_02","Car_Double_03","Vintage_Long"};
        public static Material CreatePaint(Color color,Material template=null)
        {
            Shader lit=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?Shader.Find("Universal Render Pipeline/Lit"):Shader.Find("Standard");
            var m=template?new Material(template):new Material(lit??Shader.Find("Unlit/Color")??Shader.Find("Sprites/Default"));
            if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",color);
            if(m.HasProperty("_Color"))m.SetColor("_Color",color);
            return m;
        }
        public static GameObject Piece(Transform parent,string label,Vector3 centre,Vector3 dimensions,Material shared,PrimitiveType type=PrimitiveType.Cube)
        {
            var o=GameObject.CreatePrimitive(type);o.name=label;o.transform.SetParent(parent,false);
            var col=o.GetComponent<Collider>();if(col){col.enabled=false;Object.Destroy(col);}
            o.transform.localPosition=centre;o.transform.localScale=dimensions;
            o.GetComponent<Renderer>().sharedMaterial=shared;
            return o;
        }
        GameObject Box(string label,float x,float y,float z,float w,float h,float l,uint hex,bool bright=false)
        {
            var c=hex==0?paint:RoadFx.Hex(hex);
            Material lib=PartMaterial!=null?PartMaterial(this,label,hex==0,c):null;
            if(lib)return Piece(shell.transform,label,new Vector3(x,y,z),new Vector3(w,h,l),lib);
            if(!materials.TryGetValue(c,out var m))
            {
                m=CreatePaint(c,litTemplate);materials[c]=m;
                if(bright && m.HasProperty("_EmissionColor")){m.EnableKeyword("_EMISSION");m.SetColor("_EmissionColor",c*1.6f);}
            }
            return Piece(shell.transform,label,new Vector3(x,y,z),new Vector3(w,h,l),m);
        }
        public void Build(VehicleClass vehicle,Color colour,bool addModel=true)
        {
            if(built)return;built=true;kind=vehicle;paint=colour;spec=VehicleSpec.Get(kind);
            shell=new GameObject("Vehicle details");shell.transform.SetParent(transform,false);
            float L=(float)spec.Length,W=(float)spec.Width,H=(float)spec.Height;
            bool amb=kind==VehicleClass.Ambulance,truck=kind==VehicleClass.BoxTruck;
            if(amb)paint=RoadFx.Hex(0xffdb29);
            if(addModel)
            {
                Box("Chassis",0,.44f,0,W*.91f,.31f,L*.97f,0x263344);
                if(truck||amb || kind==VehicleClass.Van)
                {
                    float cab=truck?2.45f:1.97f,top=truck?2.95f:H*.83f;
                    Box("Box",0,(.72f+H)*.5f,-cab*.5f,W,H-.72f,L-cab-.08f,truck?0xe0e7ebU:0);
                    Box("Cab",0,(top+.54f)*.5f,(L-cab)*.5f,W*.94f,top-.54f,cab,0);
                    Box("Windows",0,top-.56f,L*.5f-cab*.36f,W*.953f,.69f,cab*.74f,0x193449);
                    for(int i=-1;i<=1;i+=2)
                    {
                        Box("Stripe",i*W*.502f,H*.49f,-cab*.5f,.024f,.30f,L-cab-.2f,amb?0x00875cU:0x225eb3U);
                        if(amb)
                        {
                            Box("Medical symbol",i*W*.505f,H*.74f,-.65f,.04f,.25f,.76f,0x1450a7);
                            Box("Medical symbol",i*W*.505f,H*.74f,-.65f,.04f,.76f,.25f,0x1450a7);
                        }
                    }
                }
                else
                {
                    Box("Body",0,H*.43f,0,W,H*.48f,L,0);
                    Box("Glass",0,H*.765f,-.22f,W*.85f,H*.37f,L*.63f,0x213d52);
                    Box("Roof",0,H*.957f,-.22f,W*.88f,H*.086f,L*.64f,0);
                }
                for(int side=-1;side<=1;side+=2)
                {
                    float r=truck?.5f:.35f;
                    foreach(float z in truck?new[]{-.38f,-.276f,.387f}:new[]{-.32f,.326f})
                    {
                        GameObject wheel=Box("Wheel",side*W*.455f,r,z*L,.23f,2*r,2*r,0x18202b);
                        var tire=Piece(shell.transform,"Tyre",wheel.transform.localPosition,new Vector3(2*r,.128f,2*r),
                            wheel.GetComponent<Renderer>().sharedMaterial,PrimitiveType.Cylinder);
                        tire.transform.localRotation=Quaternion.Euler(0,0,90);Destroy(wheel);
                        Box("Hub",side*(W*.455f+.135f),r,z*L,.025f,r*.86f,r*.86f,0x98a3b2);
                    }
                    Box("Headlamp",side*W*.28f,.76f,L*.5f,W*.21f,.14f,.054f,0xfff8de,true);
                    Box("Tail",side*W*.32f,.79f,-L*.5f,W*.18f,.18f,.052f,0xb01d21);
                }
            }
            for(int i=-1;i<=1;i+=2)for(int j=-1;j<=1;j+=2)
            {
                var lamp=Box("Indicator",i*W*.423f,.76f,j*(L*.5f+.02f),.18f,.165f,.072f,0xff9800,true);
                (i<0?left:right).Add(lamp);lamp.SetActive(false);
            }
            if(amb)
            {
                blueL=Box("Blue left",-.49f,H+.075f,L*.5f-2.21f,.78f,.15f,.23f,0x007fff,true);
                blueR=Box("Blue right",.49f,H+.075f,L*.5f-2.21f,.78f,.15f,.23f,0x007fff,true);
                siren=RoadFx.Source(gameObject,true,"Siren",true,.62f);
                blueL.SetActive(false);blueR.SetActive(false);
            }
            horn=RoadFx.Source(gameObject,true,null,false,.42f);
        }
        public void Show(Trip trip,double time,bool emergencyOn)
        {
            var pose=trip.Pose;
            transform.SetPositionAndRotation(new Vector3((float)pose.X,0,(float)pose.Z),Quaternion.Euler(0,(float)pose.Yaw,0));
            Signals(trip.Path.Direction,trip.Path.Blinking(trip.S,time),emergencyOn,time);
        }
        public void Signals(Turn turn,bool on,bool emergencyOn,double seconds)
        {
            for(int i=0;i<left.Count;i++){left[i].SetActive(on&&turn==Turn.Left);right[i].SetActive(on&&turn==Turn.Right);}
            if(!siren)return;
            blueL.SetActive(emergencyOn&&seconds%.8<.4);blueR.SetActive(emergencyOn&&seconds%.8>=.4);
            if(!emergencyOn)siren.Stop();
            else if(!soundPaused && !siren.isPlaying && siren.clip)siren.Play();
        }
        public void Horn(int variant,double time)
        {
            if(!horn||horn.isPlaying||soundPaused||time<nextHorn||kind==VehicleClass.Ambulance)return;
            int k=variant & int.MaxValue;
            string clip=kind==VehicleClass.BoxTruck?(k%2==0?"Truck_01":"Truck_02"):HornNames[k%HornNames.Length];
            horn.clip=Resources.Load<AudioClip>("RoadIncidents/"+clip);
            if(horn.clip){horn.Play();nextHorn=time+4;}
        }
        public void PauseSound(bool pause)
        {
            soundPaused=pause;
            if(siren){if(pause)siren.Pause();else siren.UnPause();}
            if(horn){if(pause)horn.Pause();else horn.UnPause();}
        }
        public void StopSounds()
        {
            nextHorn=0;soundPaused=false;
            if(horn)horn.Stop();if(siren)siren.Stop();
            Signals(Turn.Straight,false,false,0);
        }
        void OnDisable(){StopSounds();}
        void OnDestroy(){foreach(var m in materials.Values)if(m)Destroy(m);}
    }
}
