using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool seamMode,seamBonded,seamReplay;
        string seamOutput;
        PerimeterRecipe seamRecipe;
        int seamTick,seamCursor,seamPower=8;
        float seamX,seamZ,nextSeamShot;
        bool runningBond;
        readonly List<Shot> seamTape=new();
        [Serializable] sealed class SeamResult {
            public bool bonded,passed,running;
            public int crossingBricks,initialBedLinks,peakFree,peakSplit,highImpactStrength;
            public int initialLinks,remainingLinks,cutTick=-1,leftHits,rightHits,shots;
            public float neighbourPeakBeforeCut,neighbourPeakDuringSeam,leftFallBeforeRight,rightFallBeforeRight,rightFallAtEnd;
            public string error;
            public int[] crossingByBoundary;
            public bool aimedHole;public int aimedDetached;
            public float farRightFallBeforeRight;
        }
        SeamResult seamResult;

        void EnterSeam(string path,string[] args)
        {
            seamMode=true;
            int proofIndex=Array.IndexOf(args,"--seam-proof");
            seamOutput=proofIndex<0?null:args[proofIndex+1];
            try{
                seamRecipe=JsonUtility.FromJson<PerimeterRecipe>(File.ReadAllText(path));
                var s=seamRecipe.masonry.OrderBy(w=>w.x).ToArray();
                seamRecipe.masonry=s;
                bool layoutOnly=args.Contains("--verify-seam-extension");
                if(seamRecipe.materialSource!="Testground 1"||seamRecipe.material!="S"||seamRecipe.units!="m"||
                    seamRecipe.axis!="unity-y-up"||s.Length<2||s.Select(w=>w.id).Distinct().Count()!=s.Length||
                    s.Any(w=>w.yaw!=0||w.width!=3.52f||w.height!=1.959f||w.depth!=.23f)||
                    s.Skip(1).Where((w,i)=>w.z!=s[i].z||Mathf.Abs(w.x-s[i].x-s[i].width)>.0001f).Any())
                    throw new InvalidDataException("Expected a straight continuous row of original S modules.");
                seamX=(s[0].x+s[1].x)*.5f;seamZ=s[0].z;
                eye.transform.position=new Vector3(seamX,2.25f,seamZ-6);
                eye.transform.LookAt(new Vector3(seamX,.9f,seamZ));
                previousSimulationMode=Physics.simulationMode;
                Physics.simulationMode=SimulationMode.Script;ownsMasonryPhysics=true;
                houseKit=new CampusKit();
                runningBond=!args.Contains("--unbonded")&&!args.Contains("--straight-joint");
                spanMode=args.Contains("--span-load");
                ResetSeam(!args.Contains("--unbonded"));
                if(spanMode){BeginSpan(args);return;}
                Debug.Log("CAD_SEAM_READY "+seamResult.initialLinks);
                if(seamOutput!=null){
                    if(layoutOnly){
                        seamResult.passed=runningBond&&seamResult.crossingByBoundary.All(count=>count==4)&&
                            wall.Pieces.Select(p=>p.Brick.Section).Distinct().Count()==s.Length;
                        FinishSeamProof();return;
                    }
                    Vector3 aim=field.TransformPoint(new Vector3(-.12f,1.15f,-.115f));
                    Ray aimedRay=new Ray(eye.transform.position,(aim-eye.transform.position).normalized);
                    bool Occupied()=>Physics.Raycast(aimedRay,out var struck,Vector3.Distance(aimedRay.origin,aim)+.28f,~(1<<2))&&wallRuntime.Targets.ContainsKey(struck.collider);
                    bool startedSolid=Occupied();
                    // Sweep the lip of the first chip, as a player can from the fixed camera.
                    var offsets=new[]{Vector3.zero,Vector3.left*.12f,Vector3.right*.12f,Vector3.up*.10f,Vector3.down*.10f};
                    for(int t=0;t<185;t++){
                        if(t<120&&t%8==0){
                            Vector3 direction=(aim+offsets[t/8%offsets.Length]-aimedRay.origin).normalized;
                            Spawn(new Shot{origin=aimedRay.origin,direction=direction,power=8});
                        }
                        SeamStep();
                    }
                    bool hole=startedSolid&&!Occupied();
                    int detached=wall.Free;
                    ResetSeam(seamBonded);
                    seamResult.aimedHole=hole;seamResult.aimedDetached=detached;
                    if(s.Length!=2)throw new InvalidDataException("Independent two-side fall replay requires the pair recipe");
                    seamReplay=true;
                    while(seamTick<seamTape[^1].tick+125)SeamStep();
                    seamResult.passed=hole&&detached>0&&(runningBond?seamResult.crossingBricks==4&&seamResult.initialBedLinks>0:seamResult.initialLinks==(seamBonded?16:0))&&wall.LiveSeam==0&&
                        seamResult.leftHits>0&&seamResult.rightHits>0&&seamResult.leftFallBeforeRight>.25f&&
                        seamResult.farRightFallBeforeRight<.12f&&seamResult.rightFallAtEnd>.25f;
                    FinishSeamProof();
                }
            }catch(Exception e){
                if(seamOutput==null)throw;
                seamResult??=new SeamResult();seamResult.error=e.ToString();FinishSeamProof();
            }
        }

        void FinishSeamProof(){
            File.WriteAllText(seamOutput,JsonUtility.ToJson(seamResult,true));
            Application.Quit(seamResult.passed?0:1);
        }
        void ResetSeam(bool bonded){
            if(field){field.gameObject.SetActive(false);Destroy(field.gameObject);}
            flying.Clear();seamTape.Clear();seamReplay=false;seamCursor=seamTick=0;
            seamBonded=bonded;
            field=new GameObject("CAD seam pair").transform;
            wallRuntime=field.gameObject.AddComponent<ConcreteWallRuntime>();
            wallRuntime.Mount(new Vector3(seamX,0,seamZ),Quaternion.identity,0,shader,Specimen.Fill.Masonry,
                houseKit,Specimen.MasonryForm.SoftWall,stripCentres:seamRecipe.masonry.Select(s=>s.x-seamX).ToArray(),bondSections:bonded,runningBond:runningBond);
            seamResult=new SeamResult{running=runningBond,crossingBricks=wall.CrossingBricks(0),initialBedLinks=wall.CrossBedLinks,highImpactStrength=Dial(10),bonded=bonded,initialLinks=wall.LiveSeam,remainingLinks=wall.LiveSeam};
            seamResult.crossingByBoundary=seamRecipe.masonry.Skip(1).Select(w=>wall.CrossingBricks(w.x-w.width*.5f-seamX)).ToArray();
            // Same launches in both runs. First hit only the left lip, then clear its
            // footing. Allow it to settle before repeating the footing sweep on the right.
            for(int pass=0;pass<2;pass++)for(int r=7;r>=0;r--)
                QueueSeamBall(new Vector3(-.07f,(r+.5f)*.245f,0),pass==0?4:10,12*seamTape.Count+2);
            // Hit the second sweep one course above the rubble left by the first sweep.
            for(int side=0;side<2;side++)for(int pass=0;pass<2;pass++)for(int i=0;i<24;i++){
                float x=(i+.5f)*3.52f/24+(side==0?-3.52f:0);
                QueueSeamBall(new Vector3(x,pass==0?.12f:.37f,0),10,240+side*560+pass*192+i*8);
            }
        }
        void QueueSeamBall(Vector3 point,int strength,int beat,float distance=1.4f){
            seamTape.Add(new Shot{tick=beat,origin=field.TransformPoint(point)-Vector3.forward*distance,
                direction=Vector3.forward,power=strength});
        }
        void SeamStep(){
            seamTick++;
            if(seamReplay)while(seamCursor<seamTape.Count&&seamTape[seamCursor].tick<=seamTick){
                Spawn(seamTape[seamCursor++]);seamResult.shots++;
            }
            const float dt=.02f;
            for(int i=flying.Count-1;i>=0;i--){
                var ball=flying[i];
                float distance=(7+2.5f*ball.shot.power)*dt;
                if(Physics.SphereCast(ball.t.position,.042f,ball.shot.direction,out var hit,distance,~(1<<2),QueryTriggerInteraction.Ignore)){
                    if(wallRuntime.Targets.TryGetValue(hit.collider,out var piece)&&wallRuntime.TryImpact(hit,ball.shot.direction,Dial(ball.shot.power))){
                        if(spanMode)RecordSpanHit(piece);
                        if(piece.Brick.Section==0)seamResult.leftHits++;else seamResult.rightHits++;
                    }
                }else if(++ball.age<120){ball.t.position+=ball.shot.direction*distance;continue;}
                ball.t.gameObject.SetActive(false);Destroy(ball.t.gameObject);flying.RemoveAt(i);
            }
            wall.SettleMasonry(dt,seamTick*dt,false);
            Physics.SyncTransforms();ConcreteContactPhysics.Step(dt);
            seamResult.peakFree=Math.Max(wall.Free,seamResult.peakFree);
            seamResult.peakSplit=Math.Max(wall.SplitBricks,seamResult.peakSplit);
            seamResult.remainingLinks=wall.LiveSeam;
            if(seamResult.initialLinks>0&&wall.LiveSeam==0&&seamResult.cutTick<0)seamResult.cutTick=seamTick;
            foreach(var p in wall.Pieces){
                Vector3 local=field.InverseTransformPoint(p.T.position);
                if(p.Brick.Section==1&&seamTick<240){
                    float shift=Vector3.Distance(local,p.Rest);
                    seamResult.neighbourPeakDuringSeam=Mathf.Max(seamResult.neighbourPeakDuringSeam,shift);
                    if(wall.LiveSeam>0)seamResult.neighbourPeakBeforeCut=Mathf.Max(seamResult.neighbourPeakBeforeCut,shift);
                }
                if(p.Rest.y<1.3f)continue;
                float fall=p.Rest.y-local.y;
                if(seamTick<800){
                    if(p.Brick.Section==0)seamResult.leftFallBeforeRight=Mathf.Max(fall,seamResult.leftFallBeforeRight);
                    else {
                        seamResult.rightFallBeforeRight=Mathf.Max(fall,seamResult.rightFallBeforeRight);
                        if(p.Rest.x>1.76f)seamResult.farRightFallBeforeRight=Mathf.Max(fall,seamResult.farRightFallBeforeRight);
                    }
                }else if(p.Brick.Section==1)seamResult.rightFallAtEnd=Mathf.Max(fall,seamResult.rightFallAtEnd);
            }
        }
        void SeamInput(){
            if(Input.GetKeyDown(KeyCode.Tab)){bool nextBonded=runningBond||!seamBonded;runningBond=!seamBonded;ResetSeam(nextBonded);}
            if(Input.GetKeyDown(KeyCode.R))ResetSeam(seamBonded);
            if(Input.GetKeyDown(KeyCode.Space)){ResetSeam(seamBonded);seamReplay=true;}
            seamPower=Mathf.Clamp(seamPower+(int)Mathf.Sign(Input.mouseScrollDelta.y)*(Input.mouseScrollDelta.y==0?0:1),1,10);
            if(Input.GetMouseButton(0)&&Time.time>=nextSeamShot){
                nextSeamShot=Time.time+.15f;
                var ray=eye.ScreenPointToRay(Input.mousePosition);
                Spawn(new Shot{origin=ray.origin,direction=ray.direction,power=seamPower});
            }
        }
        void DrawSeam(){
            GUI.Box(new Rect(12,12,670,84),$"S 墙接缝    {(runningBond?"错层接砖":seamBonded?"直缝":"无灰缝")}    剩余连接 {wall.LiveSeam}/{seamResult.initialLinks}    力度 {seamPower}");
            GUI.Label(new Rect(24,39,625,22),$"砖体已分裂 {wall.SplitBricks} 块    已失去承托 {wall.Free} 个碎件");
            GUI.Label(new Rect(24,63,625,25),"按住左键敲击 · 滚轮调力 · Tab 换组并复位 · 空格重放标准球序 · R 复位");
        }
    }
}
