using System;
using UnityEngine;
namespace RoadIncidents
{
    // One session per tabletop or real intersection. All transforms use world metres.
    // The host gates scoring, UI and unrelated spawning while this owns the challenge pair.
    public sealed class IncidentSession : MonoBehaviour
    {
        public RoadFx environmentFx;
        public Material vehicleMaterial;
        public Transform intersection;
        public bool tickInUpdate=true;
        public bool showWorldBoard=true;
        public Font boardFont;
        public Transform viewer;
        public Language language;
        public Drill Model {get;private set;}
        public bool Paused {get;private set;}
        public event Action<Result> Finished;
        public VehicleView A {get;private set;}
        public VehicleView B {get;private set;}
        ImpactBlocks impact;
        GameObject board;
        Material plate;
        TextMesh heading,message;
        Language lastLanguage;
        public bool Playing {get{return Model!=null && Model.Outcome==Result.Running && !Paused;}}
        public void Begin(Exercise exercise)
        {
            Exit();
            if(!impact)
            {
                var fx=new GameObject("Impact pool");fx.transform.SetParent(transform,false);
                impact=fx.AddComponent<ImpactBlocks>();
            }
            Model=new Drill(exercise);Paused=false;
            A=Create("A",Model.A,RoadFx.Hex(0x2586db));
            B=Create("B",Model.B,RoadFx.Hex(0xdc5930));
            Draw();if(environmentFx)environmentFx.PauseEffects(false);
        }
        VehicleView Create(string label,Trip trip,Color col)
        {
            var obj=new GameObject("Drill "+label+" "+trip.Kind);obj.transform.SetParent(transform,false);
            var view=obj.AddComponent<VehicleView>();view.litTemplate=vehicleMaterial;view.Build(trip.Kind,col);return view;
        }
        void Place(VehicleView view,Trip trip,bool emergencyOn)
        {
            view.Show(trip,Model.Elapsed,emergencyOn);
            if(intersection)
            {
                Transform tr=view.transform;
                tr.SetPositionAndRotation(intersection.position+intersection.rotation*tr.position,intersection.rotation*tr.rotation);
            }
        }
        void Draw()
        {
            Place(A,Model.A,Model.Mode==Exercise.Emergency && Playing && !Model.A.Cleared);
            Place(B,Model.B,false);
        }
        public void Command(InputEvent action)
        {
            if(Playing)Model.Act(action);
        }
        public void Pause(bool pause)
        {
            if(Model==null || Model.Outcome!=Result.Running)return;
            Paused=pause;A.PauseSound(pause);B.PauseSound(pause);
            if(environmentFx)environmentFx.PauseEffects(pause);
        }
        void Update()
        {
            if(tickInUpdate && Playing)Step(Time.deltaTime);
            if(board && Model!=null && lastLanguage!=language)WriteBoard();
        }
        public void Step(double dt)
        {
            if(!Playing)return;
            Model.Advance(dt);Draw();
            if(Model.Outcome==Result.Running)return;
            Result reason=Model.Outcome;
            A.StopSounds();B.StopSounds();
            if(environmentFx)environmentFx.PauseEffects(true);
            if(reason==Result.DistractedCrash||reason==Result.EarlyReleaseCrash||reason==Result.Collision)
                impact.Play(A,B,(A.transform.position+B.transform.position)*.5f);
            if(showWorldBoard)ShowBoard();
            Finished?.Invoke(reason);
        }
        void ShowBoard()
        {
            Transform eye=viewer?viewer:(Camera.main?Camera.main.transform:null);if(!eye)return;
            Vector3 flat=Vector3.ProjectOnPlane(eye.forward,Vector3.up).normalized;
            if(flat.sqrMagnitude<.1f)flat=Vector3.forward;
            board=new GameObject("Exercise result");
            board.transform.SetPositionAndRotation(eye.position+flat*2.15f+Vector3.up*.04f,Quaternion.LookRotation(flat));
            if(!plate)plate=VehicleView.CreatePaint(RoadFx.Hex(0x101c2c),vehicleMaterial);
            VehicleView.Piece(board.transform,"Background",new Vector3(0,0,.03f),new Vector3(1.86f,.72f,.022f),plate);
            if(!boardFont)
            {
#if UNITY_2022_2_OR_NEWER
                boardFont=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
                boardFont=Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
            }
            heading=TextLine(.206f,.0057f,Model.Outcome==Result.Clear?RoadFx.Hex(0x8befcb):RoadFx.Hex(0xffcf78));
            message=TextLine(-.07f,.0044f,Color.white);WriteBoard();
        }
        TextMesh TextLine(float y,float scale,Color color)
        {
            var o=new GameObject("Text");o.transform.SetParent(board.transform,false);
            o.transform.localPosition=Vector3.up*y;o.transform.localScale=Vector3.one*scale;
            var t=o.AddComponent<TextMesh>();t.font=boardFont;
            o.GetComponent<MeshRenderer>().sharedMaterial=boardFont.material;
            t.fontSize=96;t.characterSize=1;t.anchor=TextAnchor.MiddleCenter;t.alignment=TextAlignment.Center;t.color=color;return t;
        }
        static string Wrap(string s,int max)
        {
            string output="";int n=0;
            foreach(string word in s.Split(' '))
            {
                if(n>0 && n+word.Length+1>max){output+="\n";n=0;}
                if(n!=0){output+=" ";n++;}output+=word;n+=word.Length;
            }
            return output;
        }
        void WriteBoard()
        {
            lastLanguage=language;
            heading.text=Debrief.Title(Model.Outcome,language);
            message.text=Wrap(Debrief.Advice(Model.Outcome,language),58);
        }
        public void Retry(){if(Model!=null)Begin(Model.Mode);}
        public void Exit()
        {
            if(impact)impact.ResetFx();
            if(board){board.SetActive(false);Destroy(board);board=null;}
            if(A){A.gameObject.SetActive(false);Destroy(A.gameObject);A=null;}
            if(B){B.gameObject.SetActive(false);Destroy(B.gameObject);B=null;}
            if(Model!=null && environmentFx)environmentFx.PauseEffects(false);
            Model=null;Paused=false;
        }
        void OnDisable(){Exit();}
        void OnDestroy(){if(plate)Destroy(plate);}
    }
}
