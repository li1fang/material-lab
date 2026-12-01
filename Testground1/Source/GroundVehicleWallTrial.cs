using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal int[] TrialBrokenMortar()=>joints.Where(j=>j.MortarNormal!=Vector3.zero&&!j.Live)
            .SelectMany(j=>new[]{j.A.Brick.Id,j.B.Brick.Id}).Distinct().OrderBy(id=>id).ToArray();
        internal int[] TrialSplitBrickIds()=>masonryUnits.Where(IsSplit).Select(unit=>unit.Id).ToArray();
        internal float TrialConcreteIntegrity()=>joints.Sum(joint=>joint.Concrete);
    }

    public sealed partial class GroundLab
    {
        const float WallBackLine=.14f, WallPenetrationLimit=.006f;
        const int WallFollowupBeats=150, WallMaxBeats=285;
        static readonly string[] WallProofCases={"s-fast-through","s-crawl","s-fast-through-after-reset","s-blocked-reverse"};
        static readonly string[] DriveSampleIds={"bare-steel","reinforced-concrete","plain-concrete","E","S"};
        bool vehicleWallTrial;
        string vehicleWallProof;
        Specimen wallDriveSample;
        WallDriveResult wallDrive;
        int wallLastBeat;
        float wallDriveZ;
        float wallThrottle,wallSteer;
        bool wallBrake,wallFire;
        Vector3 wallAim;

        [Serializable] sealed class WallContact
        {
            public int tick,brick,half;
            public Vector3 wallLocalPoint,impulse;
            public bool impact;
            public float urgency;
        }

        [Serializable] sealed class WallDriveResult
        {
            public string id,wall="S";
            public int initialHalves,ticks,firstImpactTick,firstImpactPointCount,firstImpactBandCount;
            public int firstOffsetTick,firstReleaseTick,firstDetachedSeamCutTick,detachedSeamsCut,firstPressureCrushTick;
            public int reverseCommandTick,wholeExitTick,leftShoes,rightShoes,nearStopTicks;
            public int lastContactHalf=-1;
            public float offsetM,firstImpulseNs,closingSpeedMps,peakHeightM,blockingZ,reverseDistanceM;
            public float maxChassisPenetrationM,maxPhysicsSubstepPenetrationM,peakContinuousPressureS;
            public float endHullTailZ,endLeftTailZ,endRightTailZ,referenceBackZ=WallBackLine;
            public bool blockedBeforeReverse,backedAway,wholeVehicleCleared,passed;
            public bool startedIntact;
            public bool lastContactDetached;
            public float lastContactMassKg,lastContactTopM,lastContactFoot;
            public Vector3 lastContactCentre,lastContactBodyVelocity;
            public string worstChassisPhase,worstPhysicsPhase;
            public int worstChassisTick,worstPhysicsTick,worstChassisHalf,worstPhysicsHalf;
            public bool worstPhysicsHalfLoose;
            public int[] firstImpactHalves;
            public List<WallContact> contacts=new();
            public List<WallPressureEvent> pressure=new();
        }

        [Serializable] sealed class WallDriveReport
        {
            public string version,digest,unity=Application.unityVersion,material="S";
            public string impactRule="three rows on the actual leading face; one shared impulse";
            public string pressureRule="continuous estimated wheel load on actual tread support";
            public bool pressureEnabled=true,passed;
            public float contactStepSeconds=GroundWalker.Step,penetrationLimitM=WallPenetrationLimit;
            public float pressureThresholdN=MinCrushN,pressureRequiredS=RequiredLoadS;
            public string[] activeSamples;
            public DriveSampleCheck[] fixtureChecks;
            public WallDriveResult[] runs;
        }

        [Serializable] sealed class DriveSampleCheck
        {
            public string id,collision,hittable;
            public Vector3 anchor,contactPoint,hitPoint;
            public float contactDistanceM,maxColliderShiftM,rodIntegrityLoss,concreteIntegrityLoss,chipVolumeM3;
            public int hitsAdded,fragmentsAdded,activeColliders;
            public bool hitApplied,targetResponded,passed;
        }

        IEnumerable<(string id,Transform root,Specimen specimen)> DriveSamples()
        {
            yield return (DriveSampleIds[0],steel.Root,steel);
            yield return (DriveSampleIds[1],wall.Root,wall);
            yield return (DriveSampleIds[2],concrete.Root,concrete);
            foreach(string id in DriveSampleIds.Skip(3)){
                var item=collection.Entries.Single(entry=>entry.Id==id);
                yield return (id,item.Root,item.Structure?item.Structure.Wall:null);
            }
        }

        void EnterVehicleWallTrial(string proofPath)
        {
            vehicleWallProof=proofPath;
            vehicle.EnableMomentum();
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            if(proofPath==null){
                ResetWallDrive(GroundVehicle.FastCap);
                Look();
                Debug.Log("TESTGROUND_READY five-sample free drive, three-row contact, crush enabled");
            }else{
                Directory.CreateDirectory(proofPath);
                StartCoroutine(VerifyVehicleWallTrial());
            }
        }

        void ResetWallDrive(float cap)
        {
            ResetWall();
            wallDriveSample=collection.Entries.Single(sample=>sample.Id=="S").Structure.Wall;
            wallDriveSample.MasonryPoseObstacle=vehicle.ChassisCollider;
            vehicle.WallContactGeometry=IsDriveTarget;
            vehicle.ObserveWallBodyMotion=vehicleWallProof==null?null:RecordWallPose;
            var origin=wallDriveSample.Root.position;
            wallDriveZ=origin.z;
            wallLastBeat=0;
            wallPressureTime.Clear();
            wallThrottle=wallSteer=0;
            wallBrake=wallFire=false;
            wallAim=origin+Vector3.up*.55f;
            vehicle.Driving=true;
            vehicle.DriveCap=cap;
            vehicle.ResetAt(origin-Vector3.forward*9.5f,0);
            Physics.SyncTransforms();
            wallDrive=new WallDriveResult{
                initialHalves=wallDriveSample.Pieces.Count,
                startedIntact=wallDriveSample.Free==0&&wallDriveSample.TrialBrokenMortar().Length==0
            };
        }

        bool IsDriveWall(Collider collider)=>TryPiece(collider,out var piece)&&piece.Owner==wallDriveSample;
        bool IsDriveTarget(Collider collider)=>(candidate&&candidatePier&&candidatePier.Owns(collider))||TryPiece(collider,out _)||TrySample(collider,out _)||
            vehicle.IsSteelSurface?.Invoke(collider)==true;

        void UpdateVehicleWallTrial()
        {
            if(vehicleWallProof!=null || wallDrive==null)return;
            if(Input.GetKeyDown(KeyCode.R))ResetWallDrive(vehicle.DriveCap);
            if(Input.GetKeyDown(KeyCode.Alpha1))vehicle.DriveCap=GroundVehicle.CrawlCap;
            if(Input.GetKeyDown(KeyCode.Alpha2))vehicle.DriveCap=GroundVehicle.FastCap;
            wallThrottle=(Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0);
            wallSteer=(Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0);
            wallBrake=Input.GetKey(KeyCode.Space);
            wallFire|=Input.GetMouseButtonDown(0);
            Look();
            wallAim=AimPoint(eye.ScreenPointToRay(Input.mousePosition));
        }

        void StepVehicleWallTrial(float seconds)
        {
            bool measuring=vehicleWallProof!=null;
            tick++;
            collection.Pose(FixtureTime,vehicle.Pushing);
            Physics.SyncTransforms();
            vehicle.Input(wallThrottle,wallSteer,wallAim,wallFire,false,wallBrake);
            wallFire=false;
            vehicle.Fixed(seconds,vehicle.IsSteelSurface);
            if(wallLastBeat!=vehicle.SupportBeat){
                wallLastBeat=vehicle.SupportBeat;
                ReadWallPressure(wallDrive);
                if(measuring)ReadWallDrive();
            }
            SimulateMasonryPhysics(seconds,measuring?RecordWallPhysicsStep:null);
            if(!measuring)wallDrive.pressure.Clear();
        }

        void ObserveWallTrialContact(GroundPushContact touch)
        {
            if((vehicleWallProof==null&&houseProof==null&&!witnessFactoryDrive)||wallDrive==null||!IsDriveWall(touch.Collider))return;
            TryPiece(touch.Collider,out var piece);
            var row=wallDrive;
            if(row.firstImpactTick==0&&touch.IsImpact){
                row.firstImpactTick=vehicle.SupportBeat+1;
                row.closingSpeedMps=vehicle.ImpactClosingSpeed;
                row.firstImpactPointCount=vehicle.LastImpactBatch.Count;
                row.firstImpulseNs=vehicle.LastImpactBatch.Aggregate(Vector3.zero,(sum,contact)=>sum+contact.Impulse).magnitude;
                row.firstImpactHalves=vehicle.LastImpactBatch.Select(contact=>{
                    TryPiece(contact.Collider,out var fragment);
                    return fragment.Id;
                }).ToArray();
                row.firstImpactBandCount=vehicle.FirstWallFace.Where(hit=>vehicle.LastImpactBatch.Any(contact=>
                    hit.hit.collider==contact.Collider&&(hit.hit.point-contact.Point).sqrMagnitude<1e-8f))
                    .Select(hit=>GroundVehicle.WallFaceBand(hit.slot)).Distinct().Count();
            }
            row.contacts.Add(new WallContact{tick=vehicle.SupportBeat+1,brick=piece.Brick.Id,half=piece.Id,
                wallLocalPoint=wallDriveSample.Root.InverseTransformPoint(touch.Point),impulse=touch.Impulse,impact=touch.IsImpact,
                urgency=touch.Urgency});
            row.lastContactHalf=piece.Id;
            row.lastContactDetached=piece.Group;
            row.lastContactMassKg=piece.Group?piece.Group.mass:0;
            row.lastContactBodyVelocity=piece.Group?piece.Group.linearVelocity:Vector3.zero;
            row.lastContactTopM=touch.Collider.bounds.max.y;
            row.lastContactCentre=touch.Collider.bounds.center;
            row.lastContactFoot=piece.Foot;
        }

        void ObserveDetachedMortarCut(Specimen.Piece piece,int count,float mass)
        {
            if((vehicleWallProof==null&&houseProof==null&&!witnessFactoryDrive)||wallDrive==null||piece.Owner!=wallDriveSample)return;
            wallDrive.detachedSeamsCut+=count;
            if(wallDrive.firstDetachedSeamCutTick==0)wallDrive.firstDetachedSeamCutTick=vehicle.SupportBeat+1;
        }

        void ReadWallDrive()
        {
            var row=wallDrive;
            row.ticks=wallLastBeat;
            row.peakHeightM=Mathf.Max(row.peakHeightM,vehicle.Position.y);
            if(row.firstImpactTick>0&&Mathf.Abs(vehicle.RoadSpeed)<.15f)row.nearStopTicks++;
            if(row.firstReleaseTick==0&&wallDriveSample.Free>0)row.firstReleaseTick=wallLastBeat;
            if(row.firstOffsetTick==0){
                foreach(var unit in wallDriveSample.Pieces.Select(piece=>piece.Brick).Distinct()){
                    var shift=unit.Motion.Offset.magnitude;
                    if(shift<.004f)continue;
                    row.offsetM=shift;
                    row.firstOffsetTick=wallLastBeat;
                    break;
                }
            }
            var tails=vehicle.WallTrialTails();
            row.endHullTailZ=tails.x-wallDriveZ;
            row.endLeftTailZ=tails.y-wallDriveZ;
            row.endRightTailZ=tails.z-wallDriveZ;
            row.leftShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(true));
            row.rightShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(false));
            row.wholeVehicleCleared=row.endHullTailZ>WallBackLine&&row.endLeftTailZ>WallBackLine&&
                row.endRightTailZ>WallBackLine&&row.leftShoes==67&&row.rightShoes==67;
            if(row.wholeVehicleCleared&&row.wholeExitTick==0)row.wholeExitTick=wallLastBeat;
            if(row.reverseCommandTick>0){
                row.reverseDistanceM=row.blockingZ-vehicle.Position.z;
                row.backedAway=row.reverseDistanceM>.65f&&vehicle.RoadSpeed<-.5f;
            }
        }

        void RecordWallPose(string phase,Vector3 position,Quaternion rotation)
        {
            if(wallDrive==null)return;
            var collider=vehicle.FindBodyOverlap(position,rotation,IsDriveWall,0,out float depth);
            if(depth<=wallDrive.maxChassisPenetrationM||!TryPiece(collider,out var piece))return;
            wallDrive.maxChassisPenetrationM=depth;
            wallDrive.worstChassisPhase=phase;
            wallDrive.worstChassisTick=vehicle.SupportBeat;
            wallDrive.worstChassisHalf=piece.Id;
        }

        void RecordWallPhysicsStep(float seconds)
        {
            var body=vehicle.ChassisCollider.attachedRigidbody;
            var collider=vehicle.FindBodyOverlap(body.position,body.rotation,IsDriveWall,0,out float depth);
            if(depth<=wallDrive.maxPhysicsSubstepPenetrationM||!TryPiece(collider,out var piece))return;
            wallDrive.maxPhysicsSubstepPenetrationM=depth;
            wallDrive.worstPhysicsPhase="after-physics";
            wallDrive.worstPhysicsTick=vehicle.SupportBeat;
            wallDrive.worstPhysicsHalf=piece.Id;
            wallDrive.worstPhysicsHalfLoose=piece.Group;
        }

        IEnumerator VerifyVehicleWallTrial()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            ResetWallDrive(GroundVehicle.FastCap);
            var samples=DriveSamples().ToArray();
            var checks=new List<DriveSampleCheck>();
            foreach(var sample in samples){
                var check=new DriveSampleCheck{id=sample.id,anchor=sample.root.position};
                checks.Add(check);
                yield return VerifyDriveSample(sample.root,sample.specimen,check);
            }
            var results=new List<WallDriveResult>(WallProofCases.Length);
            foreach(string id in WallProofCases){
                bool slow=id=="s-crawl",reverse=id=="s-blocked-reverse";
                float cap=slow?GroundVehicle.CrawlCap:GroundVehicle.FastCap;
                ResetWallDrive(cap);
                Look();
                wallDrive.id=id;
                wallThrottle=1;
                yield return null;
                while(!DriveProofFinished(slow,reverse)){
                    for(int i=0;i<22&&!DriveProofFinished(slow,reverse);i++){
                        if(reverse&&wallDrive.firstImpactTick>0&&wallDrive.reverseCommandTick==0&&
                            wallLastBeat-wallDrive.firstImpactTick>=8&&vehicle.LastBlock!=null&&
                            Mathf.Abs(vehicle.RoadSpeed)<.15f&&wallDrive.contacts[^1].tick==wallLastBeat){
                            wallDrive.reverseCommandTick=wallLastBeat+1;
                            wallDrive.blockedBeforeReverse=true;
                            wallDrive.blockingZ=vehicle.Position.z;
                            wallThrottle=-1;
                        }
                        StepVehicleWallTrial(Time.fixedDeltaTime);
                    }
                    Look();
                    yield return null;
                }
                FlushPush();
                var row=wallDrive;
                row.passed=row.startedIntact&&row.initialHalves>50&&row.firstImpactTick>0&&
                    row.firstImpactBandCount==3&&row.firstImpactPointCount>1&&
                    Mathf.Abs(row.closingSpeedMps-cap)<.02f&&Mathf.Abs(row.firstImpulseNs-(cap*1.8f+8.2f))<.001f&&
                    row.maxChassisPenetrationM<WallPenetrationLimit&&row.maxPhysicsSubstepPenetrationM<WallPenetrationLimit&&
                    (slow?row.firstOffsetTick>row.firstImpactTick&&row.offsetM>=.004f:
                        reverse?row.blockedBeforeReverse&&row.backedAway&&row.wholeExitTick==0:
                        row.wholeVehicleCleared&&row.firstDetachedSeamCutTick>0);
                results.Add(row);
                Debug.Log($"TESTGROUND_S_DRIVE {row.id} passed={row.passed} impact={row.firstImpactPointCount}/{row.firstImpactBandCount} " +
                    $"exit={row.wholeExitTick} reverse={row.reverseDistanceM:F3} depth={row.maxPhysicsSubstepPenetrationM:F4}");
                yield return new WaitForEndOfFrame();
                var screenshot=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(vehicleWallProof,row.id+".png"),screenshot.EncodeToPNG());
                Destroy(screenshot);
            }
            var report=new WallDriveReport{version=vehicle.Version,digest=vehicle.Digest,
                activeSamples=DriveSamples().Select(sample=>sample.id).ToArray(),fixtureChecks=checks.ToArray(),
                runs=results.ToArray()};
            report.passed=vehicle.Version=="t34-game-candidate-v2-8"&&vehicle.Renderers==203&&
                vehicle.Digest=="2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509"&&
                report.activeSamples.SequenceEqual(DriveSampleIds)&&fixtures.Count==3&&collection.Entries.Count==2&&
                courses.Count==0&&checks.All(row=>row.passed)&&results.All(row=>row.passed);
            File.WriteAllText(Path.Combine(vehicleWallProof,"vehicle-wall.json"),JsonUtility.ToJson(report,true));
            Debug.Log($"TESTGROUND_S_DRIVE_GATE {report.passed}");
            Application.Quit(report.passed?0:1);
        }

        IEnumerator VerifyDriveSample(Transform root,Specimen specimen,DriveSampleCheck result)
        {
            const int projectileMask=~((1<<2)|RegisteredTankBoarding.ContactMask);
            bool Owns(Collider collider)=>collider&&collider.transform.IsChildOf(root);
            var solid=root.GetComponentsInChildren<Collider>().Where(c=>c.enabled&&!c.isTrigger).ToArray();
            result.activeColliders=solid.Length;
            var sweep=vehicle.ProbeFixtureApproach(root.position-Vector3.forward*3.25f,3.25f);
            if(Owns(sweep.collider)){
                result.collision=sweep.collider.name;
                result.contactPoint=sweep.point;
                result.contactDistanceM=sweep.distance;
            }
            var centres=solid.Select(c=>c.bounds.center).ToArray();
            var hit=default(RaycastHit);
            foreach(var candidate in solid.OrderBy(c=>Mathf.Abs(c.bounds.center.y-.9f)+.3f*Mathf.Abs(c.bounds.center.x-root.position.x))){
                var point=candidate.bounds.center;
                var from=new Vector3(point.x,point.y,root.position.z-2.5f);
                if(point.y<.32f||!Physics.Raycast(from,Vector3.forward,out var observed,4,projectileMask,QueryTriggerInteraction.Ignore)||
                    !Owns(observed.collider))continue;
                hit=observed;
                break;
            }
            if(hit.collider){
                result.hittable=hit.collider.name;
                result.hitPoint=hit.point;
                int beforeHits=specimen?.Pieces.Sum(piece=>piece.Hits)??0;
                int beforeFree=specimen?.Free??0;
                float beforeSteel=specimen?.RodIntegrity??0;
                float beforeConcrete=specimen?.TrialConcreteIntegrity()??0;
                float beforeChipVolume=specimen?.Pieces.Sum(piece=>piece.ChipVolume)??0;
                result.hitApplied=ToyTap(hit.collider,hit.point,Vector3.forward,34);
                for(int i=0;i<24;i++)StepVehicleWallTrial(Time.fixedDeltaTime);
                result.hitsAdded=(specimen?.Pieces.Sum(piece=>piece.Hits)??0)-beforeHits;
                result.fragmentsAdded=(specimen?.Free??0)-beforeFree;
                result.rodIntegrityLoss=beforeSteel-(specimen?.RodIntegrity??0);
                result.concreteIntegrityLoss=beforeConcrete-(specimen?.TrialConcreteIntegrity()??0);
                result.chipVolumeM3=(specimen?.Pieces.Sum(piece=>piece.ChipVolume)??0)-beforeChipVolume;
                for(int i=0;i<solid.Length;i++){
                    if(solid[i]&&solid[i].enabled)
                        result.maxColliderShiftM=Mathf.Max(result.maxColliderShiftM,Vector3.Distance(centres[i],solid[i].bounds.center));
                }
                result.targetResponded=result.maxColliderShiftM>.001f||result.fragmentsAdded>0||result.rodIntegrityLoss>.001f||
                    result.concreteIntegrityLoss>.001f||result.chipVolumeM3>1e-6f;
            }
            result.passed=result.collision!=null&&result.hitApplied&&result.targetResponded;
            Debug.Log($"TESTGROUND_FIXTURE {result.id} passed={result.passed} collision={result.collision} " +
                $"hit={result.hittable} shift={result.maxColliderShiftM:F4} rods={result.rodIntegrityLoss:F3} " +
                $"concrete={result.concreteIntegrityLoss:F3} chip={result.chipVolumeM3:F5}");
            yield return null;
        }

        bool DriveProofFinished(bool slow,bool reverse)=>wallLastBeat>=WallMaxBeats||
            wallDrive.firstImpactTick>0&&wallLastBeat-wallDrive.firstImpactTick>=WallFollowupBeats||
            !slow&&!reverse&&wallDrive.wholeVehicleCleared||reverse&&wallDrive.backedAway||
            slow&&wallDrive.firstImpactTick>0&&wallLastBeat-wallDrive.firstImpactTick>=65;

        void DrawVehicleWallTrial()
        {
            if(wallDrive==null)return;
            GUI.skin.font=font;
            GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(12,12,646,89),GUIContent.none);
            GUI.Label(new Rect(24,20,620,23),$"T‑34 v2‑8  ·  材料试车场    实速 {Mathf.Abs(vehicle.RoadSpeed):F2} m/s    限速 {vehicle.DriveCap:F1} m/s");
            GUI.Label(new Rect(24,47,620,23),"WASD 驾驶    空格 刹车    1 慢速    2 高速    R 复位");
            GUI.Label(new Rect(24,72,620,23),"履带压碎已开启    左键开火");
            DrawFixtureLabels();
        }
    }

    internal sealed partial class GroundVehicle
    {
        internal Func<Collider,bool> WallContactGeometry {get;set;}
        bool LockFirstWallNose=>WallContactGeometry!=null&&!FirstImpactReswept;
        internal readonly List<(int slot,RaycastHit hit,bool routed)> FirstWallFace=new();
        readonly RaycastHit[] wallFaceHits=new RaycastHit[24];
        static readonly float[] WallFaceX={0,-.31f,.31f,-.53f,.53f};
        static readonly float[] WallFaceY={.34f,.16f,.52f};

        internal static int WallFaceBand(int slot)=>slot/WallFaceX.Length;

        IReadOnlyList<GroundPushContact> BuildImpactContacts(Collider centreCollider,Vector3 centrePoint,Vector3 impulse)
        {
            if(FirstWallFace.Count<2)
                return new[]{new GroundPushContact(centreCollider,centrePoint,impulse)};
            var forward=impulse.normalized;
            var right=Quaternion.Euler(0,Heading,0)*Vector3.right;
            float nearest=FirstWallFace.Min(p=>Vector3.Dot(p.hit.point-centrePoint,forward));
            var face=FirstWallFace.Where(p=>Vector3.Dot(p.hit.point-centrePoint,forward)-nearest<=.002f&&
                Vector3.Dot(p.hit.normal,forward)<=-.9f).OrderBy(p=>Vector3.Dot(p.hit.point-centrePoint,right)).ToArray();
            if(face.Length<2)return new[]{new GroundPushContact(centreCollider,centrePoint,impulse)};
            var bands=face.GroupBy(p=>WallFaceBand(p.slot)).ToArray();
            var bandImpulse=impulse/bands.Length;
            var remainingArea=impulse;
            var contactsArea=new List<GroundPushContact>(face.Length);
            for(int i=0;i<bands.Length;i++){
                var share=i==bands.Length-1?remainingArea:bandImpulse;
                contactsArea.AddRange(DistributeWallBand(bands[i].ToArray(),centrePoint,right,share));
                remainingArea-=share;
            }
            return contactsArea;
        }

        static IReadOnlyList<GroundPushContact> DistributeWallBand((int slot,RaycastHit hit,bool routed)[] face,
            Vector3 centrePoint,Vector3 right,Vector3 impulse)
        {
            var xs=face.Select(p=>Vector3.Dot(p.hit.point-centrePoint,right)).ToArray();
            float width=xs[^1]-xs[0];
            if(width<.001f)return new[]{new GroundPushContact(face[0].hit.collider,face[0].hit.point,impulse)};
            var contacts=new GroundPushContact[face.Length];
            Vector3 remaining=impulse;
            float left=xs[0];
            for(int i=0;i<face.Length;i++)
            {
                float edge=i==face.Length-1?xs[^1]:(xs[i]+xs[i+1])*.5f;
                Vector3 share=i==face.Length-1?remaining:impulse*((edge-left)/width);
                remaining-=share;
                left=edge;
                contacts[i]=new GroundPushContact(face[i].hit.collider,face[i].hit.point,share);
            }
            return contacts;
        }

        RaycastHit SampleWallFace(RaycastHit fallback,Quaternion rotation,Vector3 forward)
        {
            FirstWallFace.Clear();
            if(WallContactGeometry?.Invoke(fallback.collider)!=true)
                return fallback;
            const float inset=.15f;
            float sign=Vector3.Dot(forward,rotation*Vector3.forward)<0?-1:1;
            var result=fallback;
            int slots=WallFaceX.Length*WallFaceY.Length;
            for(int slot=0;slot<slots;slot++)
            {
                var local=new Vector3(centre.x+WallFaceX[slot%WallFaceX.Length],WallFaceY[WallFaceBand(slot)],centre.z+sign*(half.z-inset));
                var start=Position+rotation*local;
                int count=Physics.RaycastNonAlloc(start,forward,wallFaceHits,inset+fallback.distance+.010f,~0,QueryTriggerInteraction.Ignore);
                RaycastHit candidate=default;
                for(int i=0;i<count;i++)
                {
                    var hit=wallFaceHits[i];
                    if(!WallContactGeometry(hit.collider)||Vector3.Dot(hit.normal,forward)>-.45f)continue;
                    if(!candidate.collider||hit.distance<candidate.distance)candidate=hit;
                }
                if(!candidate.collider)continue;
                FirstWallFace.Add((slot,candidate,slot==0));
                if(slot==0)result=candidate;
            }
            return result;
        }

        // Sweep the actual vehicle triangles against supplied solid box envelopes.
        internal BoxCollider UpperClearanceBox {get;set;}
        internal IReadOnlyList<BoxCollider> UpperClearanceBoxes {get;set;}
        internal Collider UpperStopCollider {get;private set;}
        bool HasUpperClearance=>UpperClearanceBox||UpperClearanceBoxes?.Count>0;
        internal string UpperStopPart {get;private set;}
        internal string UpperStopMesh {get;private set;}
        internal Vector3 UpperStopPoint {get;private set;}
        (MeshRenderer mesh,string part)[] upperMeshes;
        readonly Dictionary<Mesh,int[]> upperIndices=new();
        readonly RaycastHit[] upperCapsuleHits=new RaycastHit[32];
        CapsuleCollider testDeckRider;

        internal void SetTrialHatch(bool open)
        {
            hatchOpen=open;hatch=open?1:0;
            Pose();
        }

        internal void SetTrialDeckRider(bool mounted,Material paint)
        {
            if(!testDeckRider&&mounted)
            {
                const float radius=.32f,height=1.12f;
                // Deck height from the locked v2-8 hull at this test anchor.
                var root=RangeTankModel.Node("test-deck-capsule",suspendedBody,new Vector3(.43f,.505f-.25f,-.48f));
                root.gameObject.layer=RegisteredTankBoarding.ContactLayer;
                testDeckRider=root.gameObject.AddComponent<CapsuleCollider>();
                testDeckRider.radius=radius;testDeckRider.height=height;
                testDeckRider.center=Vector3.up*(height*.5f);
                var visual=GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visual.name="Test contact proxy visual";
                var provisional=visual.GetComponent<Collider>();
                provisional.enabled=false;
                UnityEngine.Object.Destroy(provisional);
                visual.transform.SetParent(root,false);
                visual.transform.localPosition=testDeckRider.center;
                visual.transform.localScale=new Vector3(radius*2,height*.5f,radius*2);
                visual.GetComponent<MeshRenderer>().sharedMaterial=paint;
            }
            if(testDeckRider)testDeckRider.gameObject.SetActive(mounted);
        }

        (MeshRenderer mesh,string part)[] UpperMeshes()=>upperMeshes??=suspendedBody.GetComponentsInChildren<MeshRenderer>()
            .Select(mesh=>(mesh,mesh.transform.IsChildOf(model.Hatch)?"hatch":mesh.transform.IsChildOf(model.Barrel)?"barrel":
                mesh.transform.IsChildOf(model.Turret)?"turret":"hull")).ToArray();

        internal float MeasureUpperHeight()=>Mathf.Max(UpperMeshes().Max(x=>x.mesh.bounds.max.y),
            testDeckRider&&testDeckRider.gameObject.activeInHierarchy?testDeckRider.bounds.max.y:0);

        bool SweepUpperClearance(Vector3 delta,out float limit)
        {
            limit=1;
            UpperStopCollider=null;
            if(UpperClearanceBox)SweepUpperBox(UpperClearanceBox,delta,ref limit);
            if(UpperClearanceBoxes!=null)
                foreach(var box in UpperClearanceBoxes)SweepUpperBox(box,delta,ref limit);
            return UpperStopCollider;
        }

        void SweepUpperBox(BoxCollider box,Vector3 delta,ref float limit)
        {
            if(!box||!box.gameObject.activeInHierarchy)return;
            var toBox=box.transform.worldToLocalMatrix;
            var shift=toBox.MultiplyVector(delta);
            var halfSize=box.size*.5f;
            var matrixFromBox=box.transform.localToWorldMatrix;
            var x=matrixFromBox.MultiplyVector(Vector3.right*halfSize.x);
            var y=matrixFromBox.MultiplyVector(Vector3.up*halfSize.y);
            var z=matrixFromBox.MultiplyVector(Vector3.forward*halfSize.z);
            var radius=new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),
                Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));
            var bounds=new Bounds(matrixFromBox.MultiplyPoint3x4(box.center),radius*2);
            foreach(var shape in UpperMeshes())
            {
                var sweep=shape.mesh.bounds;
                sweep.Encapsulate(sweep.min+delta);
                sweep.Encapsulate(shape.mesh.bounds.max+delta);
                if(!sweep.Intersects(bounds))continue;
                var mesh=shape.mesh.GetComponent<MeshFilter>().sharedMesh;
                if(!fleetGearVertices.TryGetValue(mesh,out var points))fleetGearVertices.Add(mesh,points=mesh.vertices);
                if(!upperIndices.TryGetValue(mesh,out var faces))upperIndices.Add(mesh,faces=mesh.triangles);
                var matrix=toBox*shape.mesh.localToWorldMatrix;
                var local=new Vector3[points.Length];
                for(int i=0;i<local.Length;i++)local[i]=matrix.MultiplyPoint3x4(points[i])-box.center;
                for(int i=0;i<faces.Length;i+=3)
                {
                    var a=local[faces[i]];var b=local[faces[i+1]];var c=local[faces[i+2]];
                    if(!TriangleEntry(a,b,c,shift,box.size*.5f,limit,out float at))continue;
                    limit=at;
                    UpperStopPart=shape.part;UpperStopMesh=shape.mesh.name+" / "+shape.mesh.transform.GetSiblingIndex();
                    UpperStopCollider=box;
                    var point=(a+b+c)/3+shift*at;
                    var half=box.size*.5f;
                    UpperStopPoint=box.transform.TransformPoint(Vector3.Min(half,Vector3.Max(-half,point))+box.center);
                }
            }
            if(box.enabled&&testDeckRider&&testDeckRider.gameObject.activeInHierarchy&&delta.sqrMagnitude>1e-9f)
            {
                var centre=testDeckRider.transform.TransformPoint(testDeckRider.center);
                var axis=testDeckRider.transform.up*(testDeckRider.height*.5f-testDeckRider.radius);
                float length=delta.magnitude;
                int count=Physics.CapsuleCastNonAlloc(centre-axis,centre+axis,testDeckRider.radius,delta/length,
                    upperCapsuleHits,length,1<<box.gameObject.layer,QueryTriggerInteraction.Ignore);
                for(int i=0;i<count;i++)
                {
                    var hit=upperCapsuleHits[i];
                    if(hit.collider!=box||hit.distance/length>limit)continue;
                    limit=hit.distance/length;
                    UpperStopPart="rider-capsule";UpperStopMesh=testDeckRider.name;UpperStopPoint=hit.point;
                    UpperStopCollider=box;
                }
            }
        }

        static bool TriangleEntry(Vector3 a,Vector3 b,Vector3 c,Vector3 direction,Vector3 half,float cap,out float entry)
        {
            float start=0,end=cap;
            var ab=b-a;var bc=c-b;var ca=a-c;
            bool overlaps=Test(Vector3.right)&&Test(Vector3.up)&&Test(Vector3.forward)&&Test(Vector3.Cross(ab,bc))&&
                TestEdge(ab)&&TestEdge(bc)&&TestEdge(ca);
            entry=start;
            return overlaps;

            bool TestEdge(Vector3 e)=>Test(Vector3.Cross(e,Vector3.right))&&Test(Vector3.Cross(e,Vector3.up))&&
                Test(Vector3.Cross(e,Vector3.forward));
            bool Test(Vector3 axis)
            {
                if(axis.sqrMagnitude<1e-14f)return true;
                float aa=Vector3.Dot(a,axis),bb=Vector3.Dot(b,axis),cc=Vector3.Dot(c,axis);
                float lo=Mathf.Min(aa,Mathf.Min(bb,cc)),hi=Mathf.Max(aa,Mathf.Max(bb,cc));
                float radius=Vector3.Dot(half,new Vector3(Mathf.Abs(axis.x),Mathf.Abs(axis.y),Mathf.Abs(axis.z)));
                float speed=Vector3.Dot(axis,direction);
                if(Mathf.Abs(speed)<1e-9f)return lo<=radius&&hi>=-radius;
                float from=(-radius-hi)/speed,to=(radius-lo)/speed;
                start=Mathf.Max(start,Mathf.Min(from,to));
                end=Mathf.Min(end,Mathf.Max(from,to));
                return start<=end;
            }
        }

        internal Vector3 WallTrialTails()
        {
            float Tail(int side)=>ActiveSide(side).Min(part=>part.bounds.min.z);
            int left=TrackSideIndex(true);
            return new Vector3(hull.bounds.min.z,Tail(left),Tail(1-left));
        }
    }
}
