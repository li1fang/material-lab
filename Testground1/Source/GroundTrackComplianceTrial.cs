using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        static readonly string[] FlexCourseNames={"两级台阶","左履带 · S 墙整砖","高台离地与落地"};
        static readonly string[] FlexCourseIds={"steps","s-brick","high-drop"};
        static readonly Vector3 StepsStart=new(-12,0,-11.0f);
        const float StepsCentre=-6.2f, StepsFinish=-2.3f;
        readonly Collider[] steps=new Collider[2];
        readonly ComplianceRun[] trackRuns=new ComplianceRun[6];
        bool trackComparison,trackFlexible,trackFollow,trackAuto,trackDone,trackPaused,trackCapture;
        int trackCourse,trackBeat;
        float trackNext;
        string trackProof;
        ComplianceRun currentTracks;
        const float StepDriveContactAllowance=.018f;
        bool stepDriveProof;
        StepDriveRun stepDriveRun;

        [Serializable] sealed class StepDriveContact
        {
            public string patch,body;
            public Vector3 point,normal;
            public bool bearing;
        }

        [Serializable] sealed class StepDriveFrame
        {
            public int tick;
            public Vector3 position,physicsPosition,up,brick;
            public Quaternion physicsRotation,brickRotation;
            public float speed,requestedSpeed,forwardM,pitch,roll,rearZ,climbM,penetrationM,brickDriftM;
            public double simulationMs;
            public bool airborne;
            public string bodyBlock,upperBlock;
            public StepDriveContact[] support;
        }

        [Serializable] sealed class StepDriveRun
        {
            public string route;
            public Vector3 start,brickStart;
            public Quaternion brickStartRotation;
            public float finishZ;
            public bool finished;
            public List<StepDriveFrame> frames=new();
        }

        [Serializable] sealed class StepDriveReport
        {
            public string build,version,sha,unity=Application.unityVersion,rubbleVersion=SPackage,rubbleSha=SGeometrySha;
            public float stepSeconds=GroundWalker.Step,capMps=GroundVehicle.CrawlCap;
            public int renderers,leftShoes,rightShoes,rubbleSourceBeat;
            public List<StepDriveRun> routes=new();
        }

        [Serializable] sealed class ComplianceFrame
        {
            public int tick,probes,exactRubbleQueries,fallbackSides;
            public Vector3 position,up,brick;
            public float speed,droopM,compressionM,gapM,leftGapM,rightGapM;
            public double contactMs;
            public bool gapMeasured,leftGapMeasured,rightGapMeasured,airborne;
        }

        [Serializable] sealed class ComplianceRun
        {
            public string route,mode,blocked;
            public int ticks,gapSamples,contactSamples,airborneTicks,airBeat,landingBeat,releaseBeat,detachedSide;
            public int stairsSupportMask,leftShoes,rightShoes,maxProbes,fallbackSideTicks;
            public bool finished;
            public float minGapM,maxDroopM,maxCompressionM,landingMps,brickDriftM;
            public double contactMedianMs,contactP95Ms,contactPeakMs,obstacleMedianMs,obstacleP95Ms,obstaclePeakMs;
            public List<ComplianceFrame> frames=new();
        }

        [Serializable] sealed class CompliancePair
        {
            public string route;
            public int baselineTight,candidateTight,lostContactSideTicks,gainedContactSideTicks;
            public float positionDeltaM,upDeltaDegrees;
            public bool sameLanding,sameRoute;
        }

        [Serializable] sealed class TrackComplianceReport
        {
            public string version,sha,rubbleVersion=SPackage,rubbleSha=SGeometrySha,unity=Application.unityVersion;
            public int renderers,initialLeftShoes,initialRightShoes;
            public bool passed;
            public ComplianceRun[] trials;
            public CompliancePair[] comparisons;
        }

        void EnterTrackComparison(string proofPath)
        {
            trackComparison=trackAuto=true;
            trackProof=proofPath;
            if(proofPath!=null)Directory.CreateDirectory(proofPath);
            EnterVehicleRubble(null);
            var stepPaint=Paint("BCA484");
            for(int i=0;i<steps.Length;i++)
            {
                float length=4.2f-i*2.0f, height=.080f;
                var fixture=Shape(PrimitiveType.Cube,new Vector3(StepsStart.x,height*(i+.5f),StepsCentre),
                    new Vector3(2.10f,height,length),stepPaint,true);
                fixture.name=$"履带对照 · 第 {i+1} 级";
                steps[i]=fixture.GetComponent<Collider>();
            }
            vehicle.MeasureCompliance=true;
            StartTrackRun(0,false);
            if(proofPath==null)return;
            stepDriveProof=Environment.GetCommandLineArgs().Contains("--step-drive");
            if(stepDriveProof)StartCoroutine(RunStepDriveProof());
            else StartCoroutine(RunTrackProof());
        }

        IEnumerator RunStepDriveProof()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Physics.simulationMode=SimulationMode.Script;
            vehicle.EnableMomentum();
            vehicle.DriveCap=GroundVehicle.CrawlCap;
            vehicle.WallContactGeometry=c=>IsDriveTarget(c)||steps.Contains(c)||crossingShapes.ContainsKey(c);
            var report=new StepDriveReport{
                build=Directory.GetParent(Path.GetFullPath(Application.dataPath+"/..")).Name,
                version=vehicle.Version,sha=vehicle.Digest,renderers=vehicle.Renderers,
                leftShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(true)),rightShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(false))
            };
            Debug.Log($"TESTGROUND_STEP_DRIVE build={report.build} vehicle={report.version} cap={report.capMps} routes=steps,s-brick");
            for(int route=0;route<2;route++)
            {
                StartTrackRun(route,true);
                var obstacles=route==0?steps:crossingShapes.Keys.ToArray();
                stepDriveRun=new StepDriveRun{route=FlexCourseIds[route],start=vehicle.Position,
                    finishZ=route==0?StepsFinish:FinishZ};
                if(crossingBody){
                    stepDriveRun.brickStart=crossingBrickStart;
                    stepDriveRun.brickStartRotation=crossingBody.rotation;
                    report.rubbleSourceBeat=crossingCase.sourceBeat;
                }
                report.routes.Add(stepDriveRun);
                var frameDir=Path.Combine(trackProof,stepDriveRun.route);
                Directory.CreateDirectory(frameDir);
                yield return SaveStepDriveFrame(frameDir,0);
                float rise=0,penetration=0;
                vehicle.ObserveWallBodyMotion=(phase,position,rotation)=>{
                    if(phase=="step-up")rise=Mathf.Max(rise,position.y-vehicle.PhysicsBodyPosition.y);
                };
                for(int beat=1;beat<=240;beat++)
                {
                    var before=vehicle.Position;
                    bool finish=before.z>=stepDriveRun.finishZ;
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    vehicle.Input(finish?0:1,0,stepDriveRun.start+Vector3.forward*30,false,false,finish);
                    rise=penetration=0;
                    for(int i=0;i<2;i++){
                        tick++;
                        vehicle.Fixed(GroundWalker.Step*.5f,_=>false);
                        SimulateMasonryPhysics(GroundWalker.Step*.5f,dt=>{
                            foreach(var obstacle in obstacles){
                                if(Physics.ComputePenetration(vehicle.ChassisCollider,vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation,
                                    obstacle,obstacle.transform.position,obstacle.transform.rotation,out _,out float depth))
                                    penetration=Mathf.Max(penetration,depth);
                            }
                        });
                    }
                    timer.Stop();
                    trackBeat=vehicle.SupportBeat;
                    var up=vehicle.GroundUp;
                    var support=new StepDriveContact[4];
                    for(int patch=0;patch<support.Length;patch++){
                        var hit=vehicle.SupportProbe(patch);
                        bool left=patch/2==vehicle.TrackSideIndex(true);
                        string body=hit.collider&&crossingShapes.TryGetValue(hit.collider,out var shape)?shape.shape:hit.collider?hit.collider.name:null;
                        support[patch]=new StepDriveContact{patch=(left?"left-":"right-")+(patch%2==0?"front":"rear"),
                            body=body,point=hit.point,normal=hit.normal,bearing=vehicle.IsActiveSupport(patch,StepDriveContactAllowance)};
                    }
                    stepDriveRun.frames.Add(new StepDriveFrame{tick=beat,position=vehicle.Position,physicsPosition=vehicle.PhysicsBodyPosition,
                        physicsRotation=vehicle.PhysicsBodyRotation,up=up,speed=vehicle.RoadSpeed,requestedSpeed=vehicle.Speed,
                        forwardM=vehicle.Position.z-before.z,pitch=Mathf.Atan2(-up.z,up.y)*Mathf.Rad2Deg,
                        roll=Mathf.Atan2(-up.x,up.y)*Mathf.Rad2Deg,rearZ=vehicle.RearRunningGearZ(),climbM=rise,
                        penetrationM=penetration,airborne=vehicle.Airborne,bodyBlock=vehicle.CurrentBodyBlock?vehicle.CurrentBodyBlock.name:null,
                        upperBlock=vehicle.UpperStopPart,support=support,simulationMs=timer.Elapsed.TotalMilliseconds,
                        brick=crossingBody?crossingBody.position:Vector3.zero,brickRotation=crossingBody?crossingBody.rotation:Quaternion.identity,
                        brickDriftM=crossingBody?Vector3.Distance(crossingBody.position,crossingBrickStart):0});
                    if(beat%2==0)yield return SaveStepDriveFrame(frameDir,beat);
                    if(finish&&Mathf.Abs(vehicle.Speed)<.005f){stepDriveRun.finished=true;break;}
                }
                vehicle.ObserveWallBodyMotion=null;
                Debug.Log($"TESTGROUND_STEP_DRIVE {stepDriveRun.route} finished={stepDriveRun.finished} tick={trackBeat} position={vehicle.Position}");
            }
            File.WriteAllText(Path.Combine(trackProof,"step-drive.json"),JsonUtility.ToJson(report,true));
            Application.Quit();
        }

        IEnumerator SaveStepDriveFrame(string directory,int beat)
        {
            yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(directory,$"{beat/2:D4}.png"),image.EncodeToPNG());
            Destroy(image);
        }

        void StartTrackRun(int course,bool flexible)
        {
            trackCourse=course;trackFlexible=flexible;
            trackDone=trackPaused=trackCapture=false;
            vehicle.FlexibleTracks=flexible;
            StartCrossing(course==1?1:0);
            foreach(var step in steps)step.gameObject.SetActive(course==0);
            vehicle.TrackDetailSurfaces=course==0?steps:crossingShapes.Keys.ToArray();
            if(course==0)vehicle.ResetAt(StepsStart,0);
            if(course==2)vehicle.ResetAt(new Vector3(CourseStartX-1.60f,0,HighCourseZ),90);
            trackBeat=0;
            currentTracks=new ComplianceRun{route=FlexCourseIds[course],mode=flexible?"flexible":"rigid"};
            trackRuns[course*2+(flexible?1:0)]=currentTracks;
            Physics.SyncTransforms();
            TrackCamera();
        }

        void UpdateTrackComparison()
        {
            TrackCamera();
            if(Input.GetKeyDown(KeyCode.Space)&&!trackDone)trackPaused=!trackPaused;
            if(Input.GetKeyDown(KeyCode.V))trackFollow=!trackFollow;
            if(Input.GetKeyDown(KeyCode.Return)){trackAuto=true;StartTrackRun(0,false);return;}
            for(int i=0;i<FlexCourseIds.Length;i++)
                if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i))){Pick(i,trackFlexible);return;}
            if(Input.GetKeyDown(KeyCode.A))Pick(trackCourse,false);
            if(Input.GetKeyDown(KeyCode.B))Pick(trackCourse,true);
            if(Input.GetKeyDown(KeyCode.R))Pick(trackCourse,trackFlexible);
            void Pick(int course,bool flexible){trackAuto=false;StartTrackRun(course,flexible);}
        }

        void TrackCamera()
        {
            if(stepDriveProof){
                float z=trackCourse==0?(StepsStart.z+StepsFinish)*.5f:(RubbleStart.z+FinishZ)*.5f;
                Vector3 focus=new(StepsStart.x,.56f,z);
                Vector3 ray=new(-8,.85f,0);
                eye.orthographic=true;
                eye.orthographicSize=trackCourse==0?2.76f:1.99f;
                eye.transform.SetPositionAndRotation(focus+ray,Quaternion.LookRotation(-ray));
                return;
            }
            Vector3 center=trackCourse switch{
                0=>new Vector3(StepsStart.x,.28f,StepsCentre),
                1=>new Vector3(RubbleStart.x,.25f,BrickZ),
                _=>new Vector3(CourseDropX+.7f,.85f,HighCourseZ)
            };
            if(trackFollow)center=vehicle.Position+Vector3.up*.27f;
            var offset=trackCourse switch{0=>new Vector3(-4.85f,1.62f,-1.75f),1=>new Vector3(-3.15f,1.25f,-1.60f),
                _=>new Vector3(-.75f,2.40f,-6.60f)};
            eye.fieldOfView=43;
            eye.transform.SetPositionAndRotation(center+offset,Quaternion.LookRotation(-offset));
        }

        IEnumerator RunTrackProof()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Physics.simulationMode=SimulationMode.Script;
            while(trackAuto)
            {
                for(int i=0;i<10&&!trackCapture&&trackAuto;i++)
                {
                    AdvanceTrackComparison();
                    ConcreteContactPhysics.Step(Time.fixedDeltaTime);
                }
                yield return null;
            }
        }

        void AdvanceTrackComparison()
        {
            if(trackPaused)return;
            if(trackDone)
            {
                if(!trackAuto||trackCapture||(trackProof==null&&Time.time<trackNext))return;
                if(!trackFlexible){StartTrackRun(trackCourse,true);return;}
                if(trackCourse+1<FlexCourseIds.Length){StartTrackRun(trackCourse+1,false);return;}
                trackAuto=false;
                if(trackProof!=null)FinishTrackComparison();
                return;
            }
            var position=vehicle.Position;
            bool finished=trackCourse switch{0=>position.z>=StepsFinish,1=>position.z>=FinishZ,_=>position.x>=5.35f};
            float throttle=finished?0:trackCourse==2?1:Throttle;
            var aim=position+(trackCourse==2?Vector3.right:Vector3.forward)*20;
            vehicle.Input(throttle,0,aim,false,false);
            vehicle.Fixed(Time.fixedDeltaTime,_=>false);
            if(vehicle.SupportBeat==trackBeat)return;
            trackBeat=vehicle.SupportBeat;
            var row=MeasureTrackFrame();
            currentTracks.frames.Add(row);
            bool capture=trackCourse switch{0=>position.z>=StepsCentre-1.37f,1=>position.z>=BrickZ-.30f,_=>row.airborne&&position.x>=CourseDropX};
            if(trackProof!=null&&capture&&!trackCapture&&!File.Exists(TrackFramePath()))StartCoroutine(CaptureTrackFrame());
            if(!((finished&&vehicle.Speed<.01f)||trackBeat>=235))return;
            trackDone=true;
            trackNext=Time.time+(trackProof==null?1.15f:.28f);
            CollectTrackRun(finished);
        }

        ComplianceFrame MeasureTrackFrame()
        {
            var row=new ComplianceFrame{
                tick=trackBeat,position=vehicle.Position,up=vehicle.GroundUp,airborne=vehicle.Airborne,speed=vehicle.Speed,
                droopM=vehicle.MaxTrackDroop,compressionM=vehicle.MaxTrackCompression,probes=vehicle.TrackContactProbes,
                exactRubbleQueries=vehicle.TrackExactRubbleQueries,
                fallbackSides=vehicle.TrackFallbackSides,
                contactMs=vehicle.TrackContactTicks*1000.0/System.Diagnostics.Stopwatch.Frequency,
                brick=crossingBody?crossingBody.position:Vector3.zero
            };
            float leftGap=float.PositiveInfinity,rightGap=float.PositiveInfinity;
            var left=vehicle.TrackSideIndex(true);
            if(trackCourse==0){
                // Independently measure actual rigid shoe vertices against each stair top.
                foreach(var step in steps)
                {
                    float l=vehicle.ActualRubbleGap(step,left,out _,true),r=vehicle.ActualRubbleGap(step,1-left,out _,true);
                    leftGap=Mathf.Min(leftGap,l);rightGap=Mathf.Min(rightGap,r);
                    if(!row.airborne&&Mathf.Abs(Mathf.Min(l,r))<=.025f)
                        currentTracks.stairsSupportMask|=step==steps[0]?1:2;
                }
            }else if(trackCourse==1){
                foreach(var shape in crossingShapes.Keys)
                    leftGap=Mathf.Min(leftGap,vehicle.ActualRubbleGap(shape,left,out _,true));
            }
            row.leftGapMeasured=float.IsFinite(leftGap);row.rightGapMeasured=float.IsFinite(rightGap);
            row.leftGapM=row.leftGapMeasured?leftGap:0;row.rightGapM=row.rightGapMeasured?rightGap:0;
            row.gapMeasured=row.leftGapMeasured||row.rightGapMeasured;
            row.gapM=row.gapMeasured?Mathf.Min(leftGap,rightGap):0;
            return row;
        }

        void CollectTrackRun(bool finished)
        {
            var run=currentTracks;
            run.ticks=trackBeat;run.finished=finished;run.blocked=vehicle.LastBlock;
            var measured=run.frames.Where(f=>f.gapMeasured).ToArray();
            run.gapSamples=measured.Length;
            run.contactSamples=measured.Count(f=>Mathf.Abs(f.gapM)<=.018f);
            run.minGapM=measured.Length>0?measured.Min(f=>f.gapM):0;
            run.maxDroopM=run.frames.Max(f=>f.droopM);run.maxCompressionM=run.frames.Max(f=>f.compressionM);
            run.maxProbes=run.frames.Max(f=>f.probes);
            run.fallbackSideTicks=run.frames.Sum(f=>f.fallbackSides);
            run.airborneTicks=run.frames.Count(f=>f.airborne);run.airBeat=vehicle.AirborneBeat;run.landingBeat=vehicle.LandingBeat;
            run.releaseBeat=vehicle.ReleaseBeat;run.detachedSide=vehicle.DetachedSide;run.landingMps=vehicle.LandingSpeed;
            int left=vehicle.TrackSideIndex(true);
            run.leftShoes=vehicle.RetainedShoes(left);run.rightShoes=vehicle.RetainedShoes(1-left);
            if(crossingBody)run.brickDriftM=run.frames.Max(f=>Vector2.Distance(new Vector2(f.brick.x,f.brick.z),
                new Vector2(crossingBrickStart.x,crossingBrickStart.z)));
            (run.contactMedianMs,run.contactP95Ms,run.contactPeakMs)=TrackTiming(run.frames);
            if(measured.Length>0)
                (run.obstacleMedianMs,run.obstacleP95Ms,run.obstaclePeakMs)=TrackTiming(measured);
            Debug.Log($"TRACK_COMPLIANCE {run.route}/{run.mode} finished={run.finished} pos={vehicle.Position} block={run.blocked} steps={run.stairsSupportMask} gap={run.minGapM:F4} p95={run.obstacleP95Ms:F3} drop={run.maxDroopM:F4} landing={run.landingBeat} release={run.releaseBeat}");
        }

        static (double,double,double) TrackTiming(IEnumerable<ComplianceFrame> frames)
        {
            var values=frames.Select(f=>f.contactMs).OrderBy(value=>value).ToArray();
            return (values[values.Length/2],values[(int)Math.Ceiling(values.Length*.95)-1],values[values.Length-1]);
        }

        void FinishTrackComparison()
        {
            var report=new TrackComplianceReport{
                version=vehicle.Version,sha=vehicle.Digest,renderers=vehicle.Renderers,initialLeftShoes=trackRuns[0].leftShoes,
                initialRightShoes=trackRuns[0].rightShoes,trials=trackRuns,comparisons=new CompliancePair[3]
            };
            for(int i=0;i<3;i++)
            {
                var a=trackRuns[2*i];var b=trackRuns[2*i+1];
                var pair=report.comparisons[i]=new CompliancePair{route=a.route,baselineTight=a.contactSamples,
                    candidateTight=b.contactSamples,sameRoute=a.finished&&b.finished&&a.ticks==b.ticks,
                    sameLanding=a.airBeat==b.airBeat&&a.landingBeat==b.landingBeat&&a.releaseBeat==b.releaseBeat&&
                        a.detachedSide==b.detachedSide&&Mathf.Abs(a.landingMps-b.landingMps)<.001f};
                for(int j=0;j<Mathf.Min(a.frames.Count,b.frames.Count);j++)
                {
                    var before=a.frames[j];var after=b.frames[j];
                    pair.positionDeltaM=Mathf.Max(pair.positionDeltaM,Vector3.Distance(before.position,after.position));
                    pair.upDeltaDegrees=Mathf.Max(pair.upDeltaDegrees,Vector3.Angle(before.up,after.up));
                    CompareSupport(before.leftGapMeasured,before.leftGapM,after.leftGapMeasured,after.leftGapM);
                    CompareSupport(before.rightGapMeasured,before.rightGapM,after.rightGapMeasured,after.rightGapM);
                }
                void CompareSupport(bool measuredA,float gapA,bool measuredB,float gapB)
                {
                    bool tightA=measuredA&&Mathf.Abs(gapA)<=.018f,tightB=measuredB&&Mathf.Abs(gapB)<=.018f;
                    if(tightA&&!tightB)pair.lostContactSideTicks++;
                    if(tightB&&!tightA)pair.gainedContactSideTicks++;
                }
            }
            report.passed=report.version=="t34-game-candidate-v2-8"&&report.renderers==203&&
                report.initialLeftShoes==67&&report.initialRightShoes==67&&trackRuns.All(run=>run.finished)&&
                trackRuns.Take(2).All(run=>run.stairsSupportMask==3)&&
                trackRuns.Skip(2).Take(2).All(run=>run.contactSamples>=3&&run.brickDriftM<.02f)&&
                trackRuns.Skip(4).All(run=>run.landingBeat>run.airBeat&&run.releaseBeat>0&&run.leftShoes+run.rightShoes==67)&&
                report.comparisons.All(pair=>pair.sameRoute&&pair.sameLanding&&pair.positionDeltaM<.001f&&pair.upDeltaDegrees<.05f)&&
                trackRuns[1].minGapM>=-.008f&&trackRuns[3].minGapM>=-.008f&&
                trackRuns[5].maxDroopM>=.045f&&trackRuns[1].maxProbes==14&&trackRuns[3].maxProbes==14&&
                Directory.GetFiles(trackProof,"*.png").Length==6;
            File.WriteAllText(Path.Combine(trackProof,"vehicle-track-compliance.json"),JsonUtility.ToJson(report,true));
            Debug.Log("TESTGROUND_TRACK_COMPLIANCE "+report.passed);
            Application.Quit(report.passed?0:1);
        }

        string TrackFramePath()=>Path.Combine(trackProof,currentTracks.route+"-"+currentTracks.mode+".png");
        IEnumerator CaptureTrackFrame()
        {
            trackCapture=true;
            yield return new WaitForEndOfFrame();
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(TrackFramePath(),frame.EncodeToPNG());
            Destroy(frame);
            trackCapture=false;
        }

        void DrawTrackComparison()
        {
            if(stepDriveProof){
                GUI.Box(new Rect(16,15,505,64),GUIContent.none);
                GUI.Label(new Rect(26,22,485,24),$"T‑34 v2‑8  ·  {FlexCourseNames[trackCourse]}  ·  慢档 1.6 m/s");
                GUI.Label(new Rect(26,48,485,23),$"{trackBeat*GroundWalker.Step:F2} s    {vehicle.RoadSpeed:F2} m/s");
                return;
            }
            GUI.Box(new Rect(12,12,590,103),GUIContent.none);
            GUI.Label(new Rect(25,21,560,25),$"T‑34 v2‑8 履带对照   {FlexCourseNames[trackCourse]}   {(trackFlexible?"B · 局部贴合与下垂":"A · 固定带形")}");
            GUI.Label(new Rect(25,45,560,23),$"拍 {trackBeat}   下垂 {vehicle.MaxTrackDroop*1000:F0} mm   上抬 {vehicle.MaxTrackCompression*1000:F0} mm   探点 {vehicle.TrackContactProbes}   {(vehicle.Airborne?"已离地":"有车身支撑")}");
            for(int i=0;i<3;i++)if(GUI.Button(new Rect(25+i*115,76,108,25),$"{i+1}  {FlexCourseNames[i]}"))
            {trackAuto=false;StartTrackRun(i,trackFlexible);}
            if(GUI.Button(new Rect(370,76,75,25),"A  固定")){trackAuto=false;StartTrackRun(trackCourse,false);}
            if(GUI.Button(new Rect(450,76,75,25),"B  柔性")){trackAuto=false;StartTrackRun(trackCourse,true);}
            GUI.Label(new Rect(24,120,580,24),"空格暂停   V 切镜头   R 重跑   Enter 依次播放六组");
        }
    }
}
