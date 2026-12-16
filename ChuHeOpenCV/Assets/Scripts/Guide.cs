using System;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe
{
    public partial class Trial
    {
        // Connectivity checks run only when generating a field.
        IEnumerable<int> Neighbours(int n){
            if(n>8)yield return n-9;if(n<81)yield return n+9;
            if(n%9!=0)yield return n-1;if(n%9!=8)yield return n+1;
        }
        bool Pad(int j)=>Array.IndexOf(Pads,j)>=0;
        int[] Breadth(int from){
            var prev=new int[90];for(int i=0;i<90;i++)prev[i]=-1;
            var q=new Queue<int>();q.Enqueue(from);prev[from]=from;
            while(q.Count>0){
                int n=q.Dequeue();
                foreach(int k in Neighbours(n))if(!blocked[k]&&prev[k]<0){
                    prev[k]=n;if(!Pad(k))q.Enqueue(k);
                }
            }
            return prev;
        }
        bool Connected(){
            int origin=drawnPads!=null||special?(drawnNorth?76:13):Approach;
            if(blocked[origin]||Pad(origin)){
                origin=0;
                while(origin<90&&(blocked[origin]||Pad(origin)))origin++;
                if(origin>=90)return false;
            }
            var p=Breadth(origin);for(int i=0;i<90;i++)if(!blocked[i]&&p[i]<0)return false;return true;
        }
        public VisionPilot pilot;
        public bool Pure=>pilot!=null;
        // Operator and log stage only. The sensor driver classifies pulses independently.
        public Phase DisplayStage {
            get {
                Phase stage=Pure&&s.phase!=Phase.Done?pilot.stage:s.phase;
                return s.earlyLamps&&stage==Phase.Collect?Phase.Explore:stage;
            }
        }
        readonly long[] pulses=new long[4];
        public LoongCamera visionLink;
        public void StartVision(){
            pilot=new VisionPilot(cfg.cell){remote=visionLink,batchPose=batchRun};
            survey=pilot.map;nav=pilot.nav;
            fog=true;mode=Mode.Demo;
        }
        public bool fog,cameraFrames,cvActive;
        public Survey survey;
        public Navigator nav;
        readonly CameraSurvey cameraSurvey=new CameraSurvey();
        readonly Sample directionSample=new Sample();
        double captureAt;
        V bearing;
        public void ShowDemo(){Reset(cfg.seed);mode=Mode.Demo;}
        public void NewSurvey(){
            pilot=null;survey=new Survey(cfg.cell);nav=new Navigator(survey);
            int j=survey.Index(s.car);
            if(j>=0)survey.Note(j,Feature.Empty,survey.points[j],s.clock);
            bearing=new V();captureAt=-1;
            if(fog||cameraFrames)survey.surface=new FogSurface(cfg.cell);
            Observe();
        }
        public void SetFog(bool on){
            fog=on;
            if(on&&survey.surface==null){survey.surface=new FogSurface(cfg.cell);Observe();}
        }
        public void Observe(byte[] rgb=null){
            if(Pure||cvActive||cameraFrames&&rgb==null)return;
            cameraSurvey.Capture(this,survey,rgb);
            captureAt=s.clock+1.0/cfg.fps;
            if(s.Guidance!=Phase.Collect||mode!=Mode.Demo)return;
            directionSample.Read(this,ticks);
            bearing=new V();
            for(int j=0;j<8;j++)bearing+=new V(0,directionSample.ir[j]).Rot(s.heading+j*45);
            bearing=bearing/Max(.04,bearing.Length);
        }
        void Demo(){
            if(Pure){
                pilot.Drive(Step,cfg.flashHz);
                command=pilot.command;yawCommand=0;s.pan+=pilot.panRate*Step;
                return;
            }
            if(captureAt<0)return;
            nav.Drive(s.car,s.cameraHeading,s.Guidance,s.index,1/cfg.flashHz,bearing);
            command=nav.velocity.Rot(-s.heading);
            // Aim the physical camera support independently of mecanum motion.
            yawCommand=0;s.pan+=nav.turn*Step;
        }
    }
}
