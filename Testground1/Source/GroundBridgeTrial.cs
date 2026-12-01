using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        const float BridgeTop=1.25f, BridgeEnd=2.80f, BridgeGap=.036f, BridgeThickness=.26f;
        static readonly Vector3 BridgeSpawn=new(0,BridgeTop+.003f,-6.12f);
        readonly ConcreteWallRuntime[] bridgeSpans=new ConcreteWallRuntime[2];
        readonly ConcreteWallRuntime[] bridgePiers=new ConcreteWallRuntime[4];
        readonly Transform[] spanMarkers=new Transform[2];
        readonly DeckContacts[] spanSeats=new DeckContacts[2];
        ConcreteWallRuntime nearApproach,farApproach;
        int bridgeStep;
        bool bridgeTrial,bridgeOverview;
        string bridgeProof;
        float bridgeThrottle,bridgeSteer,bridgeNextStrike,bridgeLoadN;
        bool bridgeBrake,bridgeFire;
        Vector3 bridgeAim;

        [Serializable] sealed class BridgeRun
        {
            public string name,blocker;
            public int ticks,exitTick,leftShoes,rightShoes,airborneTicks,maxConsecutiveAirborneTicks,deckLoadTicks,firstDeckLoadTick;
            public float spawnZ,speedCapMps,finishLineZ,hullTailZ,leftTailZ,rightTailZ;
            public float minRoadHeightM,maxCrossTrackM,maxBodyOverlapM,maxTrackLoadN,peakRollDeg,nearDeckDriftM,farDeckDriftM;
            public bool allTailsClear,exitBankSupported,passed;
        }

        [Serializable] sealed class BridgeFailure
        {
            public string pier="near-span-inner-pier",firstFallingSpan;
            public int hits,firstLoosePierTick,firstNearFallTick,firstFarFallTick,nearPierSamples,otherNearPierSamples;
            public int farOuterSamples,farInnerSamples,loosePierParts;
            public float brokenPierBond,nearDropM,farDropM;
            public bool otherPiersIntact,passed;
        }

        [Serializable] sealed class BridgeReport
        {
            public string vehicle,digest,material="Testground 1 plain concrete";
            public int renderers;
            public float roadY,roadWidth,seamM;
            public BridgeRun intact,afterDamage;
            public BridgeFailure failure;
            public BridgeCannonReport cannon;
            public MovingBridgeReport movingCut;
            public bool passed;
        }

        void EnterBridgeTrial(string proofPath)
        {
            bridgeProof=proofPath;
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            vehicle.EnableMomentum();
            if(proofPath==null){ResetBridge();Look();}
            else StartCoroutine(VerifyBridgeTrial());
            Debug.Log("TESTGROUND_BRIDGE_READY TG1 concrete, full T-34");
        }

        void ResetBridge()
        {
            ClearPush();
            if(field){field.gameObject.SetActive(false);Destroy(field.gameObject);}
            field=new GameObject("Testground 2 / Bridge").transform;
            fixtures.Clear();
            AssembleBridge(Vector3.zero);
            vehicle.WallContactGeometry=IsDriveTarget;
            StartBridgeRoute();
        }

        void AssembleBridge(Vector3 origin){
            bridgeStep=0;
            bridgeNextStrike=0;
            movingBridgeCut=null;
            var approach=new Vector3(4.5f,BridgeTop,5.80f);
            float bankZ=BridgeEnd+BridgeGap+approach.z*.5f;
            nearApproach=MountConcreteBox("near-approach",origin+new Vector3(0,BridgeTop*.5f,-bankZ),approach,Quaternion.identity);
            farApproach=MountConcreteBox("far-approach",origin+new Vector3(0,BridgeTop*.5f,bankZ),approach,Quaternion.identity);
            float seat=BridgeTop-BridgeThickness;
            var pierSize=new Vector3(.84f,seat,.40f);
            string[] pierNames={"near-span-outer-pier","near-span-inner-pier","far-span-inner-pier","far-span-outer-pier"};
            float[] pierZ={-2.44f,-.48f,.48f,2.44f};
            for(int i=0;i<pierZ.Length;i++){
                bridgePiers[i]=MountConcreteBox(pierNames[i],origin+new Vector3(0,seat*.5f,pierZ[i]),pierSize,Quaternion.identity);
            }
            var horizontal=Quaternion.Euler(90,0,0);
            float panelLength=BridgeEnd-BridgeGap*.5f;
            var panelSize=new Vector3(3.20f,panelLength,BridgeThickness);
            for(int i=0;i<bridgeSpans.Length;i++){
                var centre=origin+new Vector3(0,BridgeTop-BridgeThickness*.5f,(i==0?-1:1)*(BridgeEnd+BridgeGap*.5f)*.5f);
                var span=MountConcreteBox(i==0?"near-span":"far-span",centre,panelSize,horizontal);
                bridgeSpans[i]=span;
                var body=span.Wall.ReleaseWholeConcretePanel();
                spanMarkers[i]=span.Wall.ConcreteAtRest(centre).T;
                var witnesses=body.gameObject.AddComponent<DeckContacts>();
                witnesses.Left=bridgePiers[i*2];witnesses.Right=bridgePiers[i*2+1];witnesses.SeatY=seat;
                spanSeats[i]=witnesses;
            }
        }

        void StartBridgeRoute()
        {
            bridgeThrottle=bridgeSteer=0;
            bridgeBrake=bridgeFire=false;
            bridgeAim=new Vector3(0,BridgeTop,8);
            bridgeLoadN=0;
            vehicle.DriveCap=GroundVehicle.CrawlCap;
            vehicle.Driving=true;
            vehicle.ResetAt(BridgeSpawn,0);
            Physics.SyncTransforms();
        }

        void BridgeCamera(bool rear=false)
        {
            var position=rear?new Vector3(8.0f,5.5f,7.2f):new Vector3(9.4f,3.1f,-4.2f);
            eye.fieldOfView=52;
            eye.transform.SetPositionAndRotation(position,Quaternion.LookRotation(new Vector3(0,.7f,-.45f)-position));
        }

        void UpdateBridgeTrial()
        {
            if(bridgeProof!=null)return;
            if(Input.GetKeyDown(KeyCode.R))ResetBridge();
            if(Input.GetKeyDown(KeyCode.Tab))bridgeOverview=!bridgeOverview;
            if(Input.GetKeyDown(KeyCode.F))StartBridgeRoute();
            if(Input.GetKeyDown(KeyCode.G))ArmMovingBridgeCut();
            bridgeThrottle=bridgeOverview?0:(Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0);
            bridgeSteer=bridgeOverview?0:(Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0);
            bridgeBrake=bridgeOverview||Input.GetKey(KeyCode.Space);
            if(bridgeOverview)BridgeCamera();else Look();
            var ray=eye.ScreenPointToRay(Input.mousePosition);
            bridgeAim=AimPoint(ray);
            if(bridgeOverview){
                if(Input.GetMouseButton(0)&&Time.time>=bridgeNextStrike){
                    StrikeBridge(ray);
                    bridgeNextStrike=Time.time+.12f;
                }
            }else bridgeFire|=Input.GetMouseButtonDown(0);
        }

        bool StrikeBridge(Ray ray,ConcreteWallRuntime expected=null)
        {
            if(!Physics.Raycast(ray,out var hit,25,~(1<<2),QueryTriggerInteraction.Ignore)||!TryPiece(hit.collider,out var piece))return false;
            var owner=fixtures.First(runtime=>runtime.Wall==piece.Owner);
            return (!expected||expected==owner)&&StrikeConcretePatch(owner,hit,ray.direction);
        }

        float ApplyConcreteTreadLoad()
        {
            if(vehicle.Airborne||vehicle.DetachedSide>=0)return 0;
            float total=0;
            for(int patch=0;patch<4;patch++){
                if(!TryBridgeLoadProbe(patch,out var support,out var concrete))continue;
                var force=TreadLoad();
                concrete.Group.AddForceAtPosition(-support.normal*force,support.point,ForceMode.Force);
                total+=force;
            }
            return total;
        }

        bool TryBridgeLoadProbe(int patch,out RaycastHit support,out Specimen.Piece concrete)
        {
            concrete=null;
            support=vehicle.SupportProbe(patch);
            return !vehicle.Airborne&&vehicle.DetachedSide<0&&support.collider&&vehicle.IsActiveSupport(patch,PressGapLimit)&&
                TryPiece(support.collider,out concrete)&&concrete.Owner.IsConcrete&&concrete.Group&&!concrete.Group.isKinematic&&support.normal.y>=.34f;
        }

        void StepBridgeTrial(Action<float> afterSubstep=null)
        {
            tick++;bridgeStep++;
            Physics.SyncTransforms();
            vehicle.Input(bridgeThrottle,bridgeSteer,bridgeAim,bridgeFire,false,bridgeBrake);
            bridgeFire=false;
            vehicle.Fixed(Time.fixedDeltaTime,vehicle.IsSteelSurface);
            bridgeLoadN=ApplyConcreteTreadLoad();
            AdvanceMovingBridgeCut();
            foreach(var seat in spanSeats)seat.Step=bridgeStep;
            SimulateMasonryPhysics(Time.fixedDeltaTime,afterSubstep);
            ObserveMovingBridgeCut();
        }

        IEnumerator RunBridgeRoute(BridgeRun result)
        {
            StartBridgeRoute();
            for(int i=0;i<24;i++)StepBridgeTrial();
            var initial=spanMarkers.Select(marker=>marker.position).ToArray();
            result.spawnZ=BridgeSpawn.z;result.speedCapMps=vehicle.DriveCap;
            result.finishLineZ=BridgeEnd+.18f;result.minRoadHeightM=BridgeSpawn.y;
            bridgeThrottle=1;
            int lastBeat=vehicle.SupportBeat,stuck=0,air=0;
            var observer=vehicle.ObserveWallBodyMotion;
            vehicle.ObserveWallBodyMotion=MeasureOverlap;
            void MeasureOverlap(string phase,Vector3 position,Quaternion rotation){
                vehicle.FindBodyOverlap(position,rotation,IsDriveTarget,0,out float depth);
                result.maxBodyOverlapM=Mathf.Max(result.maxBodyOverlapM,depth);
            }
            for(int step=0;step<610;step++){
                StepBridgeTrial(_=>MeasureOverlap("physics",vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation));
                if(movingBridgeCut?.frames!=null){
                    if(movingBridgeCut.firstHitStep==bridgeStep)yield return CaptureBridge("07-moving-first-hit");
                    if(movingBridgeCut.firstFollowStep==bridgeStep)yield return CaptureBridge("08-moving-follow");
                }
                result.minRoadHeightM=Mathf.Min(result.minRoadHeightM,vehicle.Position.y);
                result.maxCrossTrackM=Mathf.Max(result.maxCrossTrackM,Mathf.Abs(vehicle.Position.x));
                result.peakRollDeg=Mathf.Max(result.peakRollDeg,Mathf.Asin(Mathf.Clamp(Mathf.Abs(vehicle.GroundUp.x),0,1))*Mathf.Rad2Deg);
                result.nearDeckDriftM=Mathf.Max(result.nearDeckDriftM,Vector3.Distance(initial[0],spanMarkers[0].position));
                result.farDeckDriftM=Mathf.Max(result.farDeckDriftM,Vector3.Distance(initial[1],spanMarkers[1].position));
                if(vehicle.SupportBeat==lastBeat)continue;
                lastBeat=vehicle.SupportBeat;
                if(vehicle.Airborne){result.airborneTicks++;air++;}else air=0;
                result.maxConsecutiveAirborneTicks=Mathf.Max(result.maxConsecutiveAirborneTicks,air);
                if(bridgeLoadN>0){
                    result.deckLoadTicks++;
                    if(result.firstDeckLoadTick==0)result.firstDeckLoadTick=lastBeat;
                    result.maxTrackLoadN=Mathf.Max(result.maxTrackLoadN,bridgeLoadN);
                }
                var tails=vehicle.WallTrialTails();
                result.hullTailZ=tails.x;result.leftTailZ=tails.y;result.rightTailZ=tails.z;
                result.allTailsClear=Mathf.Min(tails.x,tails.y,tails.z)>result.finishLineZ;
                if(result.allTailsClear&&result.exitTick==0)result.exitTick=lastBeat;
                result.exitBankSupported=vehicle.Position.y>BridgeTop-.05f&&vehicle.TouchingAssembly(farApproach.RenderRoot);
                if(result.allTailsClear&&result.exitBankSupported)break;
                if(vehicle.CurrentBodyBlock&&TryPiece(vehicle.CurrentBodyBlock,out var piece))result.blocker=piece.Owner.Root.parent.name;
                if(lastBeat>68&&Mathf.Abs(vehicle.RoadSpeed)<.02f)stuck++;else stuck=0;
                if(stuck>=50)break;
                if((lastBeat&7)==0)yield return null;
            }
            vehicle.ObserveWallBodyMotion=observer;
            result.ticks=lastBeat;
            result.leftShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(true));
            result.rightShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(false));
            bridgeThrottle=0;
            bridgeBrake=true;
        }

        IEnumerator BreakLoadedBridgePier(BridgeFailure result)
        {
            result.nearPierSamples=spanSeats[0].RightBearings;
            result.otherNearPierSamples=spanSeats[0].LeftBearings;
            result.farOuterSamples=spanSeats[1].RightBearings;
            result.farInnerSamples=spanSeats[1].LeftBearings;
            var initial=spanMarkers.Select(marker=>marker.position.y).ToArray();
            var pier=bridgePiers[1];
            float bonds=pier.Wall.TrialConcreteIntegrity();
            var wait=new WaitForFixedUpdate();
            bridgeBrake=true;
            for(int shot=0;shot<50;shot++){
                if(HitNearBridgePier(shot))result.hits++;
                for(int i=0;i<6;i++){yield return wait;StepBridgeTrial();Record();}
                if(result.nearDropM>.22f&&pier.Wall.Free>20)break;
            }
            for(int i=0;i<105;i++){
                StepBridgeTrial();Record();
                if((i&15)==0)yield return null;
            }
            void Record(){
                if(result.firstLoosePierTick==0&&pier.Wall.Free>0)result.firstLoosePierTick=bridgeStep;
                result.nearDropM=Mathf.Max(result.nearDropM,initial[0]-spanMarkers[0].position.y);
                result.farDropM=Mathf.Max(result.farDropM,initial[1]-spanMarkers[1].position.y);
                if(result.firstNearFallTick==0&&result.nearDropM>.12f){result.firstNearFallTick=bridgeStep;result.firstFallingSpan??="near-span";}
                if(result.firstFarFallTick==0&&result.farDropM>.12f){result.firstFarFallTick=bridgeStep;result.firstFallingSpan??="far-span";}
            }
            result.loosePierParts=pier.Wall.Free;
            result.brokenPierBond=bonds-pier.Wall.TrialConcreteIntegrity();
            result.otherPiersIntact=bridgePiers.Where(other=>other!=pier).All(other=>other.Wall.Free==0);
            result.passed=result.hits>0&&result.loosePierParts>20&&result.firstLoosePierTick>0&&result.brokenPierBond>0&&
                result.nearPierSamples>0&&result.otherNearPierSamples>0&&result.farOuterSamples>0&&result.farInnerSamples>0&&
                result.firstFallingSpan=="near-span"&&result.firstNearFallTick>=result.firstLoosePierTick&&result.nearDropM>.22f&&
                result.farDropM<.06f&&result.otherPiersIntact;
        }

        IEnumerator VerifyBridgeTrial()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(bridgeProof);
            var report=new BridgeReport{vehicle=vehicle.Version,digest=vehicle.Digest,renderers=vehicle.Renderers,
                roadY=BridgeTop,roadWidth=3.2f,seamM=BridgeGap,
                intact=new BridgeRun{name="intact"},afterDamage=new BridgeRun{name="after-pier-failure"},failure=new BridgeFailure()};
            ResetBridge();
            for(int i=0;i<52;i++)StepBridgeTrial();
            BridgeCamera();
            yield return CaptureBridge("01-intact");
            yield return RunBridgeRoute(report.intact);
            report.intact.passed=report.intact.allTailsClear&&report.intact.exitBankSupported&&report.intact.leftShoes==67&&
                report.intact.rightShoes==67&&report.intact.minRoadHeightM>BridgeTop-.07f&&report.intact.maxConsecutiveAirborneTicks<=3&&
                report.intact.nearDeckDriftM<.04f&&report.intact.farDeckDriftM<.04f&&report.intact.deckLoadTicks>0&&
                report.intact.maxBodyOverlapM<.006f;
            BridgeCamera(true);
            yield return CaptureBridge("02-full-crossing");

            ResetBridge();
            for(int i=0;i<52;i++)StepBridgeTrial();
            BridgeCamera();
            yield return BreakLoadedBridgePier(report.failure);
            Debug.Log("BRIDGE_FAILURE "+JsonUtility.ToJson(report.failure));
            yield return CaptureBridge("03-pier-and-span");
            yield return RunBridgeRoute(report.afterDamage);
            report.afterDamage.passed=report.afterDamage.ticks>0&&
                (report.afterDamage.allTailsClear&&report.afterDamage.exitBankSupported||
                 !report.afterDamage.allTailsClear&&(!string.IsNullOrEmpty(report.afterDamage.blocker)||
                 report.afterDamage.minRoadHeightM<BridgeTop-.18f))&&report.afterDamage.maxCrossTrackM<.01f;
            yield return CaptureBridge("04-same-route-after-damage");
            report.cannon=new BridgeCannonReport();
            yield return VerifyBridgeCannon(report.cannon);
            report.movingCut=new MovingBridgeReport();
            yield return VerifyMovingBridgeCut(report.movingCut);
            report.passed=report.vehicle=="t34-game-candidate-v2-8"&&report.renderers==203&&
                report.digest=="2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509"&&
                report.intact.passed&&report.failure.passed&&report.afterDamage.passed&&report.cannon.passed&&report.movingCut.passed;
            File.WriteAllText(Path.Combine(bridgeProof,"bridge.json"),JsonUtility.ToJson(report,true));
            Debug.Log("BRIDGE_INTACT "+JsonUtility.ToJson(report.intact));
            Debug.Log("BRIDGE_AFTER "+JsonUtility.ToJson(report.afterDamage));
            Debug.Log("BRIDGE_VERIFIED "+report.passed);
            Application.Quit(report.passed?0:1);
        }

        IEnumerator CaptureBridge(string name)
        {
            yield return new WaitForEndOfFrame();
            var shot=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(bridgeProof,name+".png"),shot.EncodeToPNG());
            Destroy(shot);
        }

        void DrawBridgeTrial()
        {
            GUI.skin.font=font;
            GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(12,12,650,116),"");
            GUI.Label(new Rect(24,20,620,24),"Testground 2 · 双跨混凝土短桥 · T‑34 v2‑8");
            GUI.Label(new Rect(24,45,620,24),bridgeOverview?"总览 · 按住左键敲柱    Tab 恢复驾驶":"WASD 驾驶    左键开炮    空格刹车    Tab 拆柱总览");
            GUI.Label(new Rect(24,69,620,22),$"实速 {Mathf.Abs(vehicle.RoadSpeed):F2} m/s    F 回到起点    R 恢复桥梁");
            GUI.Label(new Rect(24,94,620,22),MovingBridgeCutHint());
        }
    }
}
