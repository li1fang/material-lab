using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    // A consuming scene binds mount to the front wall's bottom-centre transform (unit scale).
    // Ticks start from a pristine installation. A ray may miss; outcomes are not replay commands.
    [Serializable] public sealed class WallTakeV1
    {
        [Serializable] public sealed class InputShot
        {
            public string mount;
            public int tick,number,power;
            public Vector3 localOrigin,localDirection;
            public Ray At(Transform wall)=>new Ray(wall.TransformPoint(localOrigin),wall.TransformDirection(localDirection));
        }
        public string format="material-lab/wall-input/v1",sourceAssembly,sWallGeometry,initialState="pristine";
        public float stepSeconds;
        public int endTick;
        public List<InputShot> shots=new();
    }

    public sealed partial class GroundLab
    {
        static readonly string[] TakeMounts={"s-wall","plain-concrete","s-concrete-flush","s-concrete-gap-30cm"};
        string takeFolder,takeMessage,lastSaved;
        string[] takeFiles=Array.Empty<string>();
        int takeSelected,takeCursor,savedCount;
        WallTakeV1 currentTake,playingTake;
        bool manualDirty,choseTake;

        void InitLayerTakes(string proofPath){
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"--layer-takes");
            takeFolder=proofPath!=null?Path.Combine(proofPath,"test-takes"):
                at>=0&&at+1<args.Length?args[at+1]:Path.Combine(Application.persistentDataPath,"WallTakes");
            RefreshTakeFiles(null);
        }
        void RefreshTakeFiles(string selected){
            takeFiles=Directory.Exists(takeFolder)?Directory.GetFiles(takeFolder,"wall-*.json"):Array.Empty<string>();
            Array.Sort(takeFiles,StringComparer.Ordinal);Array.Reverse(takeFiles);
            takeSelected=Math.Max(0,Array.IndexOf(takeFiles,selected));
            choseTake=false;
        }
        void ResetTakeSession(){
            currentTake=new WallTakeV1{stepSeconds=Time.fixedDeltaTime,sWallGeometry=LayerGeometry,
                sourceAssembly=typeof(GroundLab).Module.ModuleVersionId.ToString()};
            playingTake=null;manualDirty=false;savedCount=0;lastSaved=null;takeCursor=0;
            Array.Clear(cueCounts,0,cueCounts.Length);Array.Clear(soundEvents,0,soundEvents.Length);
            Array.Fill(lastCueSound,-100);Array.Fill(lastCueTick,-100);
            takeMessage="本局自动录制";
        }
        void ManualLayerShot(Ray ray,int level,int flightTick){
            LayerShoot(layerBays[layerIndex],ray,level,++layerSerial,flightTick);
            manualDirty=true;takeMessage="本局自动录制";
        }
        void RememberLayerShot(Bay bay,Ray ray,int level,int number,int flightTick){
            currentTake.shots.Add(new WallTakeV1.InputShot{mount=TakeMounts[layerBays.IndexOf(bay)],tick=flightTick,
                number=number,power=level,localOrigin=bay.Anchor.InverseTransformPoint(ray.origin),
                localDirection=bay.Anchor.InverseTransformDirection(ray.direction)});
        }
        string WriteLayerTake(){
            if(currentTake.shots.Count==0)return null;
            currentTake.endTick=Math.Max(tick,currentTake.shots[currentTake.shots.Count-1].tick);
            Directory.CreateDirectory(takeFolder);
            string id=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
            string path=Path.Combine(takeFolder,"wall-"+id+".json");
            string temporary=path+".tmp";
            File.WriteAllText(temporary,JsonUtility.ToJson(currentTake,true));File.Move(temporary,path);
            lastSaved=path;savedCount=currentTake.shots.Count;manualDirty=false;
            RefreshTakeFiles(path);return path;
        }
        bool SaveUserTake(){
            if(currentTake.shots.Count==0){takeMessage="先在墙上敲一下";return true;}
            try{
                if(lastSaved==null||savedCount!=currentTake.shots.Count||currentTake.endTick!=tick)WriteLayerTake();
                takeMessage="已保存 "+currentTake.shots.Count+" 球";return true;
            }catch(Exception ex){takeMessage="保存失败 · "+ex.Message;Debug.LogWarning(takeMessage);return false;}
        }
        bool ArchiveBeforeReset()=>!manualDirty||SaveUserTake();
        void OnApplicationQuit(){if(layerTrial&&layerDirectory==null&&manualDirty)SaveUserTake();}

        WallTakeV1 ReadLayerTake(string path){
            var data=JsonUtility.FromJson<WallTakeV1>(File.ReadAllText(path));
            if(data==null||data.format!="material-lab/wall-input/v1"||data.initialState!="pristine"||
                (data.sWallGeometry!=OriginalS&&data.sWallGeometry!=SeededS)||Mathf.Abs(data.stepSeconds-Time.fixedDeltaTime)>1e-6f||
                !float.IsFinite(data.stepSeconds)||data.shots==null||data.shots.Count==0)
                throw new InvalidDataException("录制格式、材料或物理步长不匹配");
            int previous=1;
            foreach(var s in data.shots){
                if(s==null||Array.IndexOf(TakeMounts,s.mount)<0||s.tick<previous||s.tick>data.endTick||
                    s.number<1||s.power<1||s.power>10||!float.IsFinite(s.localOrigin.sqrMagnitude)||
                    !float.IsFinite(s.localDirection.sqrMagnitude)||Mathf.Abs(s.localDirection.magnitude-1)>.001f)
                    throw new InvalidDataException("录制含无效的发球输入");
                previous=s.tick;
            }
            return data;
        }
        void PlayTake(WallTakeV1 data){
            ResetLayers();playingTake=data;
            layerIndex=Array.IndexOf(TakeMounts,data.shots[0].mount);LayerView();takeMessage="正在重放 "+data.shots.Count+" 球";
        }
        void ReplaySelectedTake(){
            try{
                // P plays the current attempt immediately if it has not been saved yet.
                string path=takeFiles.Length>0&&(!manualDirty||choseTake)?takeFiles[takeSelected]:null;
                if(!ArchiveBeforeReset())return;
                path??=lastSaved;
                if(path==null){takeMessage="还没有保存的打法";return;}
                PlayTake(ReadLayerTake(path));RefreshTakeFiles(path);
            }catch(Exception ex){takeMessage="无法重放 · "+ex.Message;Debug.LogWarning(takeMessage);}
        }
        void DispatchTake(){
            while(takeCursor<playingTake.shots.Count&&playingTake.shots[takeCursor].tick==tick){
                var s=playingTake.shots[takeCursor++];var bay=layerBays[Array.IndexOf(TakeMounts,s.mount)];
                if(takeCursor>1&&playingTake.shots[takeCursor-2].mount!=s.mount){layerIndex=Array.IndexOf(TakeMounts,s.mount);LayerView();}
                layerSerial=Math.Max(s.number,layerSerial);
                LayerShoot(bay,s.At(bay.Anchor),s.power,s.number,tick);
            }
        }
        void DrawTakeControls(){
            GUI.Box(new Rect(10,85,Mathf.Min(Screen.width-20,980),41),"");
            if(GUI.Button(new Rect(19,90,112,29),"保存打法  F5"))SaveUserTake();
            if(GUI.Button(new Rect(136,90,110,29),"重放打法  P"))ReplaySelectedTake();
            if(GUI.Button(new Rect(253,90,28,29),"‹")&&takeFiles.Length>0){takeSelected=(takeSelected+1)%takeFiles.Length;choseTake=true;}
            if(GUI.Button(new Rect(285,90,28,29),"›")&&takeFiles.Length>0){takeSelected=(takeSelected+takeFiles.Length-1)%takeFiles.Length;choseTake=true;}
            string slot="暂无存档";
            if(takeFiles.Length>0){
                string name=Path.GetFileNameWithoutExtension(takeFiles[takeSelected]).Substring(5);
                slot=$"{takeSelected+1}/{takeFiles.Length}  "+name.Substring(0,Math.Min(15,name.Length));
            }
            GUI.Label(new Rect(322,90,640,29),$"{slot}    ·    {takeMessage}    ·    本局 {currentTake.shots.Count} 球");
            int x=712;
            if(Screen.width>=1000)GUI.Box(new Rect(702,30,284,43),"");
            for(int i=0;i<3;i++){
                if(x+85>Screen.width)break;
                GUI.color=CueColors[i];GUI.Label(new Rect(x,39,97,30),CueNames[i]);
                if(tick-lastCueTick[i]<22)GUI.DrawTexture(new Rect(x,63,70,3),Texture2D.whiteTexture);x+=90;
            }
            GUI.color=Color.white;
        }

        // Exercise the manual input path at multiple heights, including a miss and a
        // long gap. The saved witness lives inside the proof, away from user recordings.
        [Serializable] sealed class TakeCheck {
            public bool passed,portableRay,identicalInputs,firstContactMatches;
            public string file;
            public int shots,firstRunBrickHits,replayBrickHits;
            public int[] recordedCues,replayedCues;
            public int[] audioEvents;
        }
        int takeProofPhase;
        TakeCheck takeCheck;
        WallTakeV1 referenceTake;
        string firstHitKey;
        void BeginTakeCheck(){
            ResetLayers();layerIndex=2;LayerView();takeProofPhase=1;
        }
        void DriveTakeCheck(){
            int level;Vector3 local;var aim=Vector3.forward;
            switch(tick){
                case 4:local=new Vector3(-.35f,.13f,-2);level=1;break;
                case 26:local=new Vector3(.28f,.14f,-2);level=5;break;
                case 58:local=new Vector3(.14f,.855f,-2);level=10;break;
                case 102:local=new Vector3(.35f,1.57f,-2);aim=new Vector3(-.07f,.015f,1).normalized;level=7;break;
                case 136:local=new Vector3(2.6f,1.2f,-2);level=1;break;
                default:return;
            }
            ManualLayerShot(new Ray(layerBays[2].origin+local,aim),level,tick);
        }
        static string FirstHitKey(Bay bay){
            var h=bay.ballHits.FirstOrDefault();
            return h==null?null:$"{h.shot}/{h.tick}/{h.material}/{h.piece}/{h.path}";
        }
        void FinishTakeCheckStep(){
            if(takeProofPhase==1&&tick==64)ScreenCapture.CaptureScreenshot(Path.Combine(layerDirectory,"feedback-view.png"));
            if(tick<310)return;
            var bay=layerBays[2];
            if(takeProofPhase==1){
                string path=WriteLayerTake();referenceTake=ReadLayerTake(path);
                takeCheck=new TakeCheck{file=Path.GetFileName(path),shots=referenceTake.shots.Count,
                    recordedCues=(int[])cueCounts.Clone(),firstRunBrickHits=bay.ballHits.Count(h=>h.material=="brick")};
                firstHitKey=FirstHitKey(bay);
                var anchor=new GameObject("wall pose witness").transform;
                anchor.SetPositionAndRotation(new Vector3(5,1,7),Quaternion.Euler(0,90,0));
                var rotated=referenceTake.shots[0].At(anchor);
                takeCheck.portableRay=(rotated.direction-Vector3.right).sqrMagnitude<1e-8f&&
                    (rotated.origin-new Vector3(3,1.13f,7.35f)).sqrMagnitude<1e-7f;
                Destroy(anchor.gameObject);
                PlayTake(referenceTake);takeProofPhase=2;
            }else{
                currentTake.endTick=tick;
                takeCheck.identicalInputs=JsonUtility.ToJson(currentTake)==JsonUtility.ToJson(referenceTake);
                takeCheck.replayedCues=(int[])cueCounts.Clone();
                takeCheck.audioEvents=(int[])soundEvents.Clone();
                takeCheck.firstContactMatches=firstHitKey!=null&&FirstHitKey(bay)==firstHitKey;
                takeCheck.replayBrickHits=bay.ballHits.Count(h=>h.material=="brick");
                takeCheck.passed=takeCheck.shots==5&&takeCheck.portableRay&&takeCheck.identicalInputs&&takeCheck.firstContactMatches&&
                    takeCheck.recordedCues.All(c=>c>0)&&cueCounts.All(c=>c>0)&&soundEvents.All(n=>n>0)&&takeCheck.replayBrickHits>=3;
                File.WriteAllText(Path.Combine(layerDirectory,"take-check.json"),JsonUtility.ToJson(takeCheck,true));
                takeProofPhase=0;layerFinished=true;Application.Quit(takeCheck.passed?0:1);
            }
        }
    }
}
