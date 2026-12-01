using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class HouseWall
        {
            public string id;
            public float x,z,yaw,width,height,depth;
        }

        [Serializable] sealed class HouseRoute
        {
            public string name,lastBlockingMember,upperStopPart;
            public int firstContactTick,wholeExitTick,leftShoes,rightShoes,lastBlockingPiece=-1;
            public float laneX,requestedSpeedMps,firstContactSpeedMps,frontWallExitZ,rearLeftZ,rearRightZ,rearHullZ;
            public float initialRoofDriftM,leftRoofDropM,rightRoofDropM,maxConcretePenetrationM;
            public int detachedWallParts,brokenMortar,initialRods,retainedRods;
            public bool clearedWall,clearedHouse,lastBlockingPieceDetached,passed;
            public SpliceResult[] rods;
        }

        [Serializable] sealed class HouseCollapse
        {
            public int hits,firstDetachedTick,looseColumnParts,initialRods,retainedRods;
            public int leftTiltTick,rightTiltTick,firstRodFailureTick,retainedLoadedSteps;
            public float leftDropM,rightDropM,leftTiltDeg,rightTiltDeg,peakRodForceN,lostConcreteBond;
            public string[] rodStates;
            public bool sideColumnsIntact,passed;
        }

        [Serializable] sealed class HouseReport
        {
            public string vehicle,vehicleDigest,layoutSha256;
            public int vehicleRenderers;
            public HouseRoute breach,openLane,postCollapseLane;
            public WallDriveResult wallTrace;
            public HouseCollapse collapse;
            public HouseDetourRun detour;
            public bool overviewBrickImpact,passed;
        }

        readonly List<ConcreteWallRuntime> houseWalls=new();
        readonly List<BoxCollider> houseRoofBoxes=new();
        readonly int[] houseRoofBonds=new int[2];
        CampusKit houseKit;
        bool houseTrial,houseOverview;
        string houseProof;
        int houseRearClearTick;
        float houseNextStrike;
        int houseBrickLevel=8;

        void EnterHouseTrial(string proofPath)
        {
            houseProof=proofPath;
            LoadConnectionLayout("house","material-testground-house.v1");
            if(connectionLayout.masonry==null||connectionLayout.frontM>=connectionLayout.rearM||
                connectionLayout.leftLaneX>=connectionLayout.rightLaneX)
                throw new InvalidDataException("Incomplete house geometry.");
            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            vehicle.EnableMomentum();
            if(proofPath==null){ResetHouseTrial();Look();}
            else StartCoroutine(VerifyHouseTrial());
            Debug.Log("TESTGROUND_HOUSE_READY two bays, S infill, full T-34");
        }

        void ResetHouseTrial()
        {
            ClearPush();
            ResetConnectionTrial(SingleHooked);
            fixtures.Clear();
            fixtures.AddRange(connectionMembers.Values);
            houseWalls.Clear();
            houseKit?.Dispose();
            houseKit=new CampusKit();
            AssembleHouseShell(Vector3.zero);
            wallDriveSample=houseWalls.Single(wall=>wall.name=="front-s").Wall;
            ResetHouseDetour();
            StartHouseRoute(connectionLayout.rightLaneX,GroundVehicle.CrawlCap);
        }

        void AssembleHouseShell(Vector3 origin,float heading=0)
        {
            houseRoofBoxes.Clear();
            for(int i=0;i<connectionDecks.Length;i++){
                var roof=connectionLayout.members.Single(member=>member.id==(i==0?"left-deck":"right-deck"));
                var piece=connectionDecks[i];
                var envelope=new GameObject(roof.id);
                var rotation=Quaternion.Euler(0,heading,0);
                envelope.transform.SetPositionAndRotation(origin+rotation*roof.Centre,rotation);
                envelope.transform.SetParent(piece.Group.transform,true);
                var box=envelope.AddComponent<BoxCollider>();
                box.enabled=false;
                box.size=roof.Size;
                houseRoofBoxes.Add(box);
                houseRoofBonds[i]=piece.Owner.IntactConcreteBonds;
            }
            vehicle.UpperClearanceBoxes=houseRoofBoxes;
            foreach(var runtime in AssembleSWalls(connectionLayout.masonry,field,houseKit,origin:origin,heading:heading)){
                runtime.Wall.MasonryPoseObstacle=vehicle.ChassisCollider;
                houseWalls.Add(runtime);
                fixtures.Add(runtime);
            }
        }

        void StartHouseRoute(float x,float speed)
        {
            wallDriveZ=wallDriveSample.Root.position.z;
            wallLastBeat=0;
            houseRearClearTick=0;
            wallPressureTime.Clear();
            wallThrottle=wallSteer=0;
            wallBrake=wallFire=false;
            wallAim=new Vector3(x,.55f,wallDriveZ);
            vehicle.WallContactGeometry=IsDriveTarget;
            vehicle.ObserveWallBodyMotion=houseProof==null?null:RecordWallPose;
            vehicle.Driving=true;
            vehicle.DriveCap=speed;
            vehicle.ResetAt(new Vector3(x,0,wallDriveZ-9.5f),0);
            Physics.SyncTransforms();
            BeginHouseRouteObservation();
        }

        void BeginHouseRouteObservation()
        {
            houseRearClearTick=0;
            wallDrive=new WallDriveResult{initialHalves=wallDriveSample.Pieces.Count,
                startedIntact=wallDriveSample.Free==0&&wallDriveSample.TrialBrokenMortar().Length==0};
        }

        void HouseCamera()
        {
            var position=new Vector3(9.8f,7.6f,-11.8f);
            eye.fieldOfView=43;
            eye.transform.SetPositionAndRotation(position,Quaternion.LookRotation(new Vector3(0,.96f,1.3f)-position));
        }

        void HouseRearCamera()
        {
            var position=new Vector3(8.2f,6.5f,11.1f);
            eye.transform.SetPositionAndRotation(position,Quaternion.LookRotation(new Vector3(-.4f,.8f,3.1f)-position));
        }

        void UpdateHouseTrial()
        {
            if(houseProof!=null)return;
            if(Input.GetKeyDown(KeyCode.R))ResetHouseTrial();
            if(Input.GetKeyDown(KeyCode.Tab))houseOverview=!houseOverview;
            if(Input.GetKeyDown(KeyCode.Alpha1))vehicle.DriveCap=GroundVehicle.CrawlCap;
            if(Input.GetKeyDown(KeyCode.Alpha2))vehicle.DriveCap=GroundVehicle.FastCap;
            if(Input.GetKeyDown(KeyCode.G))ArmHouseDetourCut();
            wallThrottle=houseOverview?0:(Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0);
            wallSteer=houseOverview?0:(Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0);
            wallBrake=houseOverview||Input.GetKey(KeyCode.Space);
            if(houseOverview)HouseCamera();else Look();
            var ray=eye.ScreenPointToRay(Input.mousePosition);
            wallAim=AimPoint(ray);
            if(houseOverview){
                houseBrickLevel=Mathf.Clamp(houseBrickLevel+Math.Sign(Input.mouseScrollDelta.y),1,10);
                if(Input.GetMouseButton(0)&&Time.time>=houseNextStrike){
                    StrikeHouse(ray);
                    houseNextStrike=Time.time+.12f;
                }
            }else wallFire|=Input.GetMouseButtonDown(0);
        }

        bool StrikeHouse(Ray ray,ConcreteWallRuntime expected=null)
        {
            if(!Physics.Raycast(ray,out var hit,24,~(1<<2),QueryTriggerInteraction.Ignore))return false;
            var member=connectionMembers.Values.FirstOrDefault(owner=>owner.Targets.ContainsKey(hit.collider));
            if(member)return (!expected||member==expected)&&StrikeConcretePatch(member,hit,ray.direction);
            if(expected)return false;
            var brick=houseWalls.FirstOrDefault(owner=>owner.Targets.ContainsKey(hit.collider));
            return brick&&brick.TryImpact(hit,ray.direction,Dial(houseBrickLevel));
        }

        void StepHouseTrial(Action<float> sample=null)
        {
            tick++;
            AdvanceHouseDetourCut();
            foreach(var wall in houseWalls)wall.Wall.SettleMasonry(Time.fixedDeltaTime,FixtureTime,vehicle.Pushing);
            RefreshRoofEnvelopes();
            Physics.SyncTransforms();
            vehicle.Input(wallThrottle,wallSteer,wallAim,wallFire,false,wallBrake);
            wallFire=false;
            vehicle.Fixed(Time.fixedDeltaTime,vehicle.IsSteelSurface);
            if(wallLastBeat!=vehicle.SupportBeat){
                wallLastBeat=vehicle.SupportBeat;
                ReadWallPressure(wallDrive);
                if(houseProof!=null)ReadWallDrive();
            }
            foreach(var rod in connectionRods)rod.Prepare(connectionStep);
            SimulateMasonryPhysics(Time.fixedDeltaTime,seconds=>{
                foreach(var rod in connectionRods)rod.AccumulateReaction(seconds);
                if(houseProof!=null)RecordWallPhysicsStep(seconds);
                sample?.Invoke(seconds);
            });
            foreach(var rod in connectionRods){rod.FinishReaction(connectionStep,Time.fixedDeltaTime);rod.Draw();}
            connectionStep++;
            if(houseRearClearTick==0&&PastHouse())houseRearClearTick=wallLastBeat;
            ObserveHouseDetour();
            if(houseProof==null)wallDrive.pressure.Clear();
        }

        void RefreshRoofEnvelopes()=>RefreshRoofEnvelopes(houseRoofBoxes,connectionDecks,houseRoofBonds);

        static void RefreshRoofEnvelopes(IReadOnlyList<BoxCollider> boxes,IReadOnlyList<Specimen.Piece> decks,IReadOnlyList<int> intactBonds)
        {
            for(int i=0;i<boxes.Count;i++){
                var box=boxes[i];
                var piece=decks[i];
                // Unbroken roof pieces tile the exact cuboid. Drop its envelope after material damage.
                if(box&&box.gameObject.activeSelf&&(!piece.Group||box.transform.parent!=piece.Group.transform||
                    piece.Owner.IntactConcreteBonds!=intactBonds[i]||piece.Owner.Pieces.Any(part=>part.ChipVolume>0)))
                    box.gameObject.SetActive(false);
            }
        }

        bool PastHouse()
        {
            var tail=vehicle.WallTrialTails();
            float rear=HouseGoalZ;
            return tail.x>rear&&tail.y>rear&&tail.z>rear;
        }

        static float RoofHeight(Specimen.Piece marker)=>marker.T.position.y;

        IEnumerator CheckHouseRoute(HouseRoute result,bool confirmRoofStop=false)
        {
            var initial=connectionDecks.Select(piece=>piece.T.position).ToArray();
            result.requestedSpeedMps=vehicle.DriveCap;
            result.laneX=vehicle.Position.x;
            result.initialRods=connectionRods.Count(rod=>rod.Connected);
            wallThrottle=1;
            wallBrake=false;
            var observer=vehicle.ObserveWallBodyMotion;
            vehicle.ObserveWallBodyMotion=(phase,position,rotation)=>{
                observer?.Invoke(phase,position,rotation);
                MeasureClearance(position,rotation);
            };
            void MeasureClearance(Vector3 position,Quaternion rotation){
                vehicle.FindBodyOverlap(position,rotation,collider=>
                    TryPiece(collider,out var piece)&&piece.Brick==null,0,out float penetration);
                result.maxConcretePenetrationM=Mathf.Max(result.maxConcretePenetrationM,penetration);
            }
            Assessment();
            for(int tickIndex=0;tickIndex<780&&!PastHouse();tickIndex++){
                StepHouseTrial(_=>{
                    var body=vehicle.ChassisCollider.attachedRigidbody;
                    MeasureClearance(body.position,body.rotation);
                });
                Assessment();
                if(vehicle.CurrentBodyBlock&&TryPiece(vehicle.CurrentBodyBlock,out var blocker)){
                    result.lastBlockingMember=blocker.Owner.Root.parent.name;
                    result.lastBlockingPiece=blocker.Id;
                    result.lastBlockingPieceDetached=blocker.Group;
                }
                if(vehicle.UpperStopCollider){
                    result.lastBlockingMember=vehicle.UpperStopCollider.name;
                    result.lastBlockingPiece=-1;
                    result.lastBlockingPieceDetached=false;
                    result.upperStopPart=vehicle.UpperStopPart;
                }
                if((tickIndex&15)==0)yield return null;
                if(tickIndex>250&&(!string.IsNullOrEmpty(result.lastBlockingMember)||!string.IsNullOrEmpty(result.upperStopPart))&&
                    Mathf.Abs(vehicle.RoadSpeed)<.01f&&result.name=="right-after-collapse"&&
                    (!confirmRoofStop||HouseRoofStopConfirmed()))break;
            }
            vehicle.ObserveWallBodyMotion=observer;
            // Read the actual rear lines at the clearance boundary before visual braking and settling.
            var tails=vehicle.WallTrialTails();
            result.rearHullZ=tails.x;result.rearLeftZ=tails.y;result.rearRightZ=tails.z;
            result.leftShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(true));
            result.rightShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(false));
            result.frontWallExitZ=wallDriveZ+WallBackLine;
            result.firstContactTick=wallDrive.firstImpactTick;
            result.firstContactSpeedMps=wallDrive.closingSpeedMps;
            result.wholeExitTick=houseRearClearTick;
            result.clearedWall=wallDrive.wholeVehicleCleared;
            result.clearedHouse=PastHouse()&&result.leftShoes==67&&result.rightShoes==67;
            result.detachedWallParts=wallDriveSample.Free;
            result.brokenMortar=wallDriveSample.TrialBrokenMortar().Length;
            result.retainedRods=connectionRods.Count(rod=>rod.Connected);
            result.rods=connectionRods.Select(DescribeSplice).ToArray();
            wallThrottle=0;
            wallBrake=true;
            void Assessment(){
                var left=connectionDecks[0].T.position;
                var right=connectionDecks[1].T.position;
                result.leftRoofDropM=Mathf.Max(result.leftRoofDropM,initial[0].y-left.y);
                result.rightRoofDropM=Mathf.Max(result.rightRoofDropM,initial[1].y-right.y);
                result.initialRoofDriftM=Mathf.Max(result.initialRoofDriftM,
                    Vector3.Distance(initial[0],left),Vector3.Distance(initial[1],right));
            }
        }

        IEnumerator CheckHouseCollapse(HouseCollapse result)
        {
            var column=connectionMembers["centre"];
            var original=connectionDecks.Select(RoofHeight).ToArray();
            var rotations=connectionDecks.Select(piece=>piece.Group.rotation).ToArray();
            float originalBonds=column.Wall.TrialConcreteIntegrity();
            result.initialRods=connectionRods.Count;
            var wait=new WaitForFixedUpdate();
            for(int shot=0;shot<42;shot++){
                if(StrikeHouseCentre(shot))result.hits++;
                for(int i=0;i<6;i++){yield return wait;StepHouseTrial();Sample();}
                if(column.Wall.Free>35&&Mathf.Max(result.leftDropM,result.rightDropM)>.25f)break;
            }
            for(int i=0;i<110;i++){
                StepHouseTrial();Sample();
                if((i&7)==0)yield return null;
            }
            void Sample(){
                if(result.firstDetachedTick==0&&column.Wall.Free>0)result.firstDetachedTick=connectionStep;
                result.leftDropM=Mathf.Max(result.leftDropM,original[0]-RoofHeight(connectionDecks[0]));
                result.rightDropM=Mathf.Max(result.rightDropM,original[1]-RoofHeight(connectionDecks[1]));
                float left=Quaternion.Angle(rotations[0],connectionDecks[0].Group.rotation);
                float right=Quaternion.Angle(rotations[1],connectionDecks[1].Group.rotation);
                result.leftTiltDeg=Mathf.Max(result.leftTiltDeg,left);
                result.rightTiltDeg=Mathf.Max(result.rightTiltDeg,right);
                if(result.leftTiltTick==0&&left>=3)result.leftTiltTick=connectionStep;
                if(result.rightTiltTick==0&&right>=3)result.rightTiltTick=connectionStep;
                if(result.firstRodFailureTick==0&&connectionRods.Any(rod=>rod.Failure!=null))result.firstRodFailureTick=connectionStep;
                if((left>=3||right>=3)&&connectionRods.Any(rod=>rod.Connected&&rod.Force>100))result.retainedLoadedSteps++;
            }
            result.looseColumnParts=column.Wall.Free;
            result.lostConcreteBond=originalBonds-column.Wall.TrialConcreteIntegrity();
            result.retainedRods=connectionRods.Count(rod=>rod.Connected);
            result.peakRodForceN=connectionRods.Max(rod=>rod.PeakForce);
            result.rodStates=connectionRods.Select(rod=>$"{rod.Id}: {rod.Failure??"connected"}").ToArray();
            result.sideColumnsIntact=connectionMembers["outer-left"].Wall.Free==0&&connectionMembers["outer-right"].Wall.Free==0;
            result.passed=result.hits>0&&result.firstDetachedTick>0&&result.looseColumnParts>35&&result.lostConcreteBond>0&&
                Mathf.Max(result.leftDropM,result.rightDropM)>.25f&&result.peakRodForceN>100&&result.sideColumnsIntact;
        }

        IEnumerator VerifyHouseTrial()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(houseProof);
            HouseCamera();
            var report=new HouseReport{vehicle=vehicle.Version,vehicleDigest=vehicle.Digest,vehicleRenderers=vehicle.Renderers,
                layoutSha256=connectionLayoutSha,breach=new HouseRoute{name="left-s-breach"},openLane=new HouseRoute{name="right-open"},
                postCollapseLane=new HouseRoute{name="right-after-collapse"},collapse=new HouseCollapse()};
            ResetHouseTrial();
            StartHouseRoute(connectionLayout.leftLaneX,GroundVehicle.FastCap);
            for(int i=0;i<40;i++)StepHouseTrial();
            yield return CaptureHouse("01-intact");
            yield return CheckHouseRoute(report.breach);
            report.wallTrace=wallDrive;
            report.breach.passed=report.breach.clearedHouse&&report.breach.firstContactTick>0&&report.breach.detachedWallParts>0&&
                report.breach.brokenMortar>0&&report.breach.initialRoofDriftM<.025f&&
                report.breach.initialRods==connectionRods.Count&&report.breach.retainedRods==report.breach.initialRods&&
                Mathf.Abs(report.breach.firstContactSpeedMps-GroundVehicle.FastCap)<.02f&&
                wallDrive.maxPhysicsSubstepPenetrationM<WallPenetrationLimit&&wallDrive.maxChassisPenetrationM<WallPenetrationLimit;
            yield return CaptureHouse("02-wall-breached");
            HouseRearCamera();
            yield return CaptureHouse("02-full-vehicle-out");
            HouseCamera();

            ResetHouseTrial();
            for(int i=0;i<40;i++)StepHouseTrial();
            StartHouseRoute(connectionLayout.rightLaneX,GroundVehicle.CrawlCap);
            yield return CheckHouseRoute(report.openLane);
            report.openLane.passed=report.openLane.clearedHouse&&report.openLane.firstContactTick==0&&
                report.openLane.detachedWallParts==0&&report.openLane.initialRoofDriftM<.025f&&
                report.openLane.retainedRods==connectionRods.Count;

            ResetHouseTrial();
            for(int i=0;i<40;i++)StepHouseTrial();
            yield return CheckHouseCollapse(report.collapse);
            yield return CaptureHouse("03-column-damaged");
            StartHouseRoute(connectionLayout.rightLaneX,GroundVehicle.CrawlCap);
            yield return CheckHouseRoute(report.postCollapseLane);
            report.postCollapseLane.passed=report.postCollapseLane.clearedHouse||
                !string.IsNullOrEmpty(report.postCollapseLane.lastBlockingMember)||
                !string.IsNullOrEmpty(report.postCollapseLane.upperStopPart);
            yield return CaptureHouse("04-after-collapse-route");
            report.detour=new HouseDetourRun();
            yield return VerifyHouseDetour(report.detour);
            ResetHouseTrial();
            var front=houseWalls.Single(w=>w.name=="front-s").transform;
            report.overviewBrickImpact=StrikeHouse(new Ray(front.TransformPoint(new Vector3(.11f,.83f,-2)),front.forward))
                &&wallDriveSample.Free>0;
            report.passed=report.overviewBrickImpact&&vehicle.Version=="t34-game-candidate-v2-8"&&vehicle.Renderers==203&&
                vehicle.Digest=="2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509"&&
                report.breach.passed&&report.openLane.passed&&report.collapse.passed&&report.postCollapseLane.passed&&report.detour.passed;
            File.WriteAllText(Path.Combine(houseProof,"house.json"),JsonUtility.ToJson(report,true));
            Debug.Log($"HOUSE_VERIFIED {report.passed} breach={report.breach.clearedHouse} right={report.openLane.clearedHouse} " +
                $"collapse={report.collapse.passed} after={report.postCollapseLane.clearedHouse} "+
                $"drop={report.collapse.leftDropM:F3}/{report.collapse.rightDropM:F3}");
            Application.Quit(report.passed?0:1);
        }

        IEnumerator CaptureHouse(string name)
        {
            yield return new WaitForEndOfFrame();
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(houseProof,name+".png"),frame.EncodeToPNG());
            Destroy(frame);
        }

        void DrawHouseTrial()
        {
            GUI.skin.font=font;
            GUI.skin.label.fontSize=16;
            GUI.Box(new Rect(12,12,690,116),"");
            GUI.Label(new Rect(24,20,605,24),"Testground 2 · 一层双开间 · T‑34 v2‑8");
            GUI.Label(new Rect(24,45,605,25),houseOverview?$"总览 · 按住敲砖或混凝土 · 滚轮砖击 {houseBrickLevel} 档 · Tab 驾驶":
                "WASD 驾驶    左键开炮    空格刹车    Tab 拆柱总览    R 复位");
            GUI.Label(new Rect(24,69,605,22),$"实速 {Mathf.Abs(vehicle.RoadSpeed):F2} m/s   1 / 2 慢档和快档   插筋 {connectionRods.Count(rod=>rod.Connected)} / {connectionRods.Count}");
            GUI.Label(new Rect(24,94,665,22),HouseDetourHint());
        }
    }
}
