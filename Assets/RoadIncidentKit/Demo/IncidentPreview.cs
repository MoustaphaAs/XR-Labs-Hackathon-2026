using System.Collections.Generic;
using UnityEngine;
using RoadIncidents;
namespace RoadIncidents.Demo
{
    // Optional sandbox. Add only to a new empty Unity test scene, never the main XR scene.
    public sealed class IncidentPreview : MonoBehaviour
    {
        readonly List<Material> mats=new List<Material>();
        IncidentSession session;
        RoadFx fx;
        Material tarmac,line,white;
        VehicleView turnView;Route previewPath;double pathS,previewTime;
        Camera cam;
        void Make(string name,float x,float y,float z,float w,float h,float l,Material m)
        {VehicleView.Piece(transform,name,new Vector3(x,y,z),new Vector3(w,h,l),m);}
        Material Paint(uint hex){var m=VehicleView.CreatePaint(RoadFx.Hex(hex));mats.Add(m);return m;}
        void Start()
        {
            cam=Camera.main;
            if(!cam){var o=new GameObject("Preview camera");o.tag="MainCamera";cam=o.AddComponent<Camera>();o.AddComponent<AudioListener>();}
            cam.transform.position=new Vector3(0,51,-42);cam.transform.LookAt(new Vector3(0,0,-6));
            cam.clearFlags=CameraClearFlags.SolidColor;cam.fieldOfView=61;
            var sun=RenderSettings.sun;
            if(!sun){sun=new GameObject("Sun").AddComponent<Light>();sun.type=LightType.Directional;sun.transform.rotation=Quaternion.Euler(55,-25,0);RenderSettings.sun=sun;}
            tarmac=Paint(0x384455);line=Paint(0xffc054);white=Paint(0xe4ebe9);
            Make("Verge",0,-.17f,0,180,.2f,180,Paint(0x698e78));
            Make("Street",0,-.04f,0,14,.08f,180,tarmac);Make("Street",0,-.051f,0,180,.08f,14,tarmac);
            for(int sign=-1;sign<=1;sign+=2)
            {
                for(int k=0;k<8;k++)
                {
                    float d=-6.1f+k*1.72f;
                    Make("Zebra",d,.012f,12.7f*sign,.80f,.02f,3.4f,white);
                    Make("Zebra",12.7f*sign,.012f,d,3.4f,.02f,.80f,white);
                }
                Make("Stop",-3.5f*sign,.02f,15.75f*sign,6.65f,.02f,.7f,white);
                Make("Stop",15.75f*sign,.02f,3.5f*sign,.7f,.02f,6.65f,white);
                Make("Centre",0,.01f,42*sign,.18f,.02f,54,line);
                Make("Centre",42*sign,.01f,0,54,.02f,.18f,line);
            }
            fx=gameObject.AddComponent<RoadFx>();fx.weatherAnchor=transform;
            session=gameObject.AddComponent<IncidentSession>();session.environmentFx=fx;session.showWorldBoard=false;
        }
        void EndTurn(){if(turnView){Destroy(turnView.gameObject);turnView=null;}}
        void Begin(Exercise e){EndTurn();session.Begin(e);}
        void TurnDemo(Turn t)
        {
            EndTurn();session.Exit();previewTime=0;pathS=-36;
            turnView=new GameObject("Turning car").AddComponent<VehicleView>();
            turnView.Build(VehicleClass.SUV,RoadFx.Hex(0xf55c33));previewPath=new Route(Approach.South,t);
        }
        void Update()
        {
            if(!turnView)return;
            previewTime+=Time.deltaTime;pathS+=6*Time.deltaTime;
            PoseXZ p=previewPath.At(pathS);
            turnView.transform.SetPositionAndRotation(new Vector3((float)p.X,0,(float)p.Z),Quaternion.Euler(0,(float)p.Yaw,0));
            turnView.Signals(previewPath.Direction,previewPath.Blinking(pathS,previewTime),false,previewTime);
            if(pathS>previewPath.ExitS(48))EndTurn();
        }
        void OnGUI()
        {
            if(!session)return;
            float scale=Mathf.Clamp(Mathf.Min(Screen.width/980f,Screen.height/620f),.65f,2.4f);
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
            float w=Screen.width/scale,h=Screen.height/scale;
            GUILayout.BeginArea(new Rect(14,12,w-28,108),GUI.skin.box);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("1  Distracted driver",GUILayout.Height(32)))Begin(Exercise.Distracted);
            if(GUILayout.Button("2  Early release",GUILayout.Height(32)))Begin(Exercise.EarlyRelease);
            if(GUILayout.Button("3  Ambulance",GUILayout.Height(32)))Begin(Exercise.Emergency);
            if(GUILayout.Button("Left turn",GUILayout.Height(32)))TurnDemo(Turn.Left);
            if(GUILayout.Button("Right turn",GUILayout.Height(32)))TurnDemo(Turn.Right);
            GUILayout.EndHorizontal();GUILayout.BeginHorizontal();
            for(int i=0;i<5;i++){var condition=(Weather)i;if(GUILayout.Button(Debrief.WeatherName(condition,session.language)))fx.SetWeather(condition);}
            if(GUILayout.Button("EN / FR / NL"))session.language=(Language)(((int)session.language+1)%3);
            GUILayout.EndHorizontal();
            GUILayout.Label("DESKTOP TEST    |    "+Debrief.WeatherName(fx.Current,session.language)+"   •   Choose an exercise or view a turn");
            GUILayout.EndArea();
            Drill d=session.Model;if(d==null)return;
            if(d.Outcome!=Result.Running)
            {
                GUILayout.BeginArea(new Rect((w-550)/2,h-175,550,160),GUI.skin.box);
                GUILayout.Label(Debrief.Title(d.Outcome,session.language),new GUIStyle(GUI.skin.label){fontSize=19,fontStyle=FontStyle.Bold,wordWrap=true});
                GUILayout.Label(Debrief.Advice(d.Outcome,session.language),new GUIStyle(GUI.skin.label){wordWrap=true,fontSize=15});
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(Debrief.Choose(session.language,"Retry","Réessayer","Opnieuw"),GUILayout.Height(30)))session.Retry();
                if(GUILayout.Button("Menu",GUILayout.Height(30)))session.Exit();
                GUILayout.EndHorizontal();GUILayout.EndArea();return;
            }
            GUILayout.BeginArea(new Rect((w-660)/2,h-112,660,98),GUI.skin.box);
            string hint=d.Mode==Exercise.Distracted?(d.Warned?"Driver alerted":d.TooLate?"Too late to brake":"Warning! The approaching blue car missed your earlier stop."):
                d.Mode==Exercise.EarlyRelease?(d.TruckClear?"Clear to proceed":"Watch the rear of the truck before releasing the car."):
                "Emergency • blocked "+d.Wait.Seconds.ToString("0.00")+" / 5.00 s    "+(d.OthersHeld?"Other lane held":"Hold conflicting traffic first");
            GUILayout.Label(hint);GUILayout.BeginHorizontal();
            if(d.Mode==Exercise.Distracted){
                if(GUILayout.Button("Whistle",GUILayout.Height(37)))session.Command(InputEvent.Whistle);
                if(GUILayout.Button("Repeat stop",GUILayout.Height(37)))session.Command(InputEvent.StopTarget);}
            if(d.Mode==Exercise.Emergency && GUILayout.Button("Stop other traffic",GUILayout.Height(37)))session.Command(InputEvent.AllStop);
            if(d.Mode!=Exercise.Distracted && GUILayout.Button("Release vehicle",GUILayout.Height(37)))session.Command(InputEvent.Release);
            if(GUILayout.Button(session.Paused?"Resume":"Pause",GUILayout.Height(37)))session.Pause(!session.Paused);
            GUILayout.EndHorizontal();GUILayout.EndArea();
        }
        void OnDestroy(){EndTurn();foreach(var m in mats)if(m)Destroy(m);}
    }
}
