using System;
using System.IO;
using System.Linq;
using MaterialDestruction.Campus;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        // Both lanes are approached on +Z; the accepted S specimen keeps its original mounting.
        static readonly Vector3 ImpactBrickMount=new(7.5f,0,8.8f);
        static readonly Vector3 ImpactSteelMount=new(-4.5f,0,8.8f);
        const float ImpactRunUp=9.5f;
        static bool impactRestart, impactRestartSteel, impactRestartSide;
        static bool impactRestartPreviousWall;
        static float impactRestartCap;
        bool impactYard,impactSteelLane,impactSideView,impactOriginal,impactPrevious;
        bool previousWallContact;
        bool impactPointPressure;
        Action<float> impactPhysicsObserved;
        Transform ImpactLane=>impactSteelLane?steel.Root:wallDriveSample.Root;

        void EnterImpactYard(string[] args)
        {
            vehicleWallTrial=false;
            string output=GetHouseArg(args,"--impact-proof");
            bool legacyContact=Array.Exists(args, option=>option=="--impact-original"||option=="--impact-previous"
                ||option=="--steel-point-pressure"||option=="--steel-old-debris");
            if(legacyContact&&(output==null||Array.IndexOf(args,"--ai-rts-isolated-capture")<0))
                throw new ArgumentException("Historical contact modes require an isolated comparison.");
            impactOriginal=Array.IndexOf(args,"--impact-original")>=0;
            impactPrevious=Array.IndexOf(args,"--impact-previous")>=0;
            previousWallContact=impactRestart?impactRestartPreviousWall:Array.IndexOf(args,"--s-wall-previous")>=0;
            impactPointPressure=Array.IndexOf(args,"--steel-point-pressure")>=0;
            field=new GameObject("撞击试场").transform;
            houseKit=new CampusKit();
            var brickHost=new GameObject("撞击试场 / S 墙").transform;
            brickHost.SetParent(field,false);
            wallRuntime=brickHost.gameObject.AddComponent<ConcreteWallRuntime>();
            wallRuntime.Mount(ImpactBrickMount,Quaternion.identity,0,shader,Specimen.Fill.Masonry,
                houseKit,Specimen.MasonryForm.SoftWall);
            fixtures.Add(wallRuntime);
            wallDriveSample=wallRuntime.Wall;
            wallDriveSample.MasonryPoseObstacle=vehicle.ChassisCollider;
            steel=MountFixture(ImpactSteelMount,Specimen.Fill.Steel);
            steel.UseLooseRodResistance=!impactOriginal&&!impactPrevious&&!impactPointPressure&&
                Array.IndexOf(args,"--steel-old-debris")<0;
            steel.AdmitBareRodShotColliders();
            steel.RebarFloorY=0;
            if(!wallDriveSample.IsSoftMasonry || wallDriveSample.Pieces.Count!=104 || steel.LiveRodCount==0)
                throw new InvalidDataException("Impact yard requires the full S wall and bare steel network");
            var lanePaint=Paint("E0B26D");
            foreach(var origin in new[]{ImpactBrickMount,ImpactSteelMount})
                foreach(int sign in new[]{-1,1})
                    Shape(PrimitiveType.Cube,origin+new Vector3(sign*1.56f,.005f,-ImpactRunUp/2),
                        new Vector3(.04f,.005f,ImpactRunUp),lanePaint,false,field);

            previousSimulationMode=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            ownsMasonryPhysics=true;
            vehicle.EnableMomentum();
            vehicle.WallContactGeometry=IsDriveTarget;
            vehicle.UseSteelBearing=()=>!impactOriginal&&!impactPrevious&&!holdBaseState;
            vehicle.ImpactPatch=RouteImpactYardPatch;
            if(!impactOriginal){
                steel.ImpactSteelVehicle=vehicle;
                vehicle.ImpactSteelAssembly=steel.Root;
            }
            string target=GetHouseArg(args,"--impact-target")??"s";
            string speed=GetHouseArg(args,"--impact-speed")??"fast";
            if((target!="s"&&target!="steel")||(speed!="slow"&&speed!="fast"))
                throw new ArgumentException("Expected --impact-target s|steel and --impact-speed slow|fast");
            impactSteelLane=impactRestart?impactRestartSteel:target=="steel";
            impactSideView=impactRestart?impactRestartSide:true;
            vehicle.DriveCap=impactRestart?impactRestartCap:speed=="slow"?GroundVehicle.CrawlCap:GroundVehicle.FastCap;
            impactRestart=false;
            walker.WalkingBounds=vehicle.TravelBounds=Rect.MinMaxRect(-15.1f,-11.4f,15.1f,21f);
            ReturnImpactVehicle();
            Debug.Log($"IMPACT_YARD_READY vehicle={vehicle.Version} s={SoftMasonryMaterial.Id} halves={wallDrive.initialHalves} steel={steel.LiveRodCount} original={impactOriginal} target={target} cap={vehicle.DriveCap:F2}");
            if(output==null)return;
            accessProof=true;
            witnessFactoryDrive=true;
            villageOutput=output;
            Directory.CreateDirectory(output);
            vehicle.ObserveWallBodyMotion=RecordWallPose;
            StartCoroutine(RunImpactProof(output,!impactSteelLane,speed=="slow",Array.IndexOf(args,"--impact-reverse")>=0));
        }

        void ReturnImpactVehicle()
        {
            FlushPush();
            walker.Capsule.gameObject.SetActive(false);
            rider.Hide();
            firstPerson=false;
            boardingElapsed=-1;
            vehicle.Driving=riderSeated=true;
            wallDriveZ=ImpactBrickMount.z;
            wallPressureTime.Clear();
            vehicle.ResetAt(ImpactLane.position-Vector3.forward*ImpactRunUp,0);
            wallLastBeat=vehicle.SupportBeat;
            wallDrive=new WallDriveResult{
                initialHalves=wallDriveSample.Pieces.Count,
                startedIntact=wallDriveSample.Free==0 && wallDriveSample.TrialBrokenMortar().Length==0
            };
            Physics.SyncTransforms();
            Look();
        }

        bool ImpactYardInput()
        {
            bool compareWall=!impactSteelLane&&Input.GetKeyDown(KeyCode.V);
            if(Input.GetKeyDown(KeyCode.R)||compareWall){
                impactRestart=true;
                impactRestartSteel=impactSteelLane;
                impactRestartCap=vehicle.DriveCap;
                impactRestartSide=impactSideView;
                impactRestartPreviousWall=compareWall?!previousWallContact:previousWallContact;
                SceneManager.LoadScene(gameObject.scene.name);
                return true;
            }
            if(Input.GetKeyDown(KeyCode.Tab)){
                impactSteelLane=!impactSteelLane;
                ReturnImpactVehicle();
                return true;
            }
            if(Input.GetKeyDown(KeyCode.C) && vehicle.Driving)impactSideView=!impactSideView;
            return false;
        }

        void LookAtImpactLane()
        {
            var centre=ImpactLane.position+Vector3.up*.65f;
            centre.z=Mathf.Lerp(centre.z,vehicle.Position.z,.60f);
            var cameraPosition=centre+new Vector3(7.9f,2.5f,-2.0f);
            eye.transform.SetPositionAndRotation(cameraPosition,Quaternion.LookRotation(centre-cameraPosition));
        }

        void StepImpactTrackPressure()
        {
            if(wallLastBeat==vehicle.SupportBeat)return;
            wallLastBeat=vehicle.SupportBeat;
            StepSteelBearing();
            if(!vehicle.Driving)return;
            ReadWallPressure(wallDrive);
            if(accessProof)ReadWallDrive();
            else wallDrive.pressure.Clear();
        }

        void ObserveImpactSubstep(float seconds)
        {
            RecordWallPhysicsStep(seconds);
            impactPhysicsObserved?.Invoke(seconds);
        }

        void DrawImpactYard()
        {
            GUI.skin.font=font;
            var heading=impactSteelLane?"裸钢筋":"S 砖墙";
            var mode=impactSteelLane?"整片承压":"连续接触";
            if(impactOriginal)mode="早期对照";
            else if(impactPrevious||(!impactSteelLane&&previousWallContact))mode="上一版";
            else if(impactPointPressure)mode="逐点承压对照";
            float width=Mathf.Min(800,Screen.width-24);
            GUI.Box(new Rect(12,12,width,72),"");
            GUI.Label(new Rect(24,16,width-20,27),$"撞击试场   ·   {heading}   ·   {mode}      T-34 v2-8      实速 {Mathf.Abs(vehicle.RoadSpeed):F1} / {vehicle.DriveCap:F1} m/s");
            string keys=vehicle.Driving?"WASD 驾驶　1 慢档 / 2 快档　空格刹车　C 侧视　E 下车":
                "WASD 步行　右键转向　左键发球　滚轮调力　G 灯泡　1 放置　H 开舱";
            GUI.Label(new Rect(24,47,width-20,27),keys+"　Tab 换道　R 重开"+(impactSteelLane?"":"　V 砖墙对照"));
        }
    }
}
