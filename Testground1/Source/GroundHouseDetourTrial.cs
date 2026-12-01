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
        float HouseGoalZ=>connectionLayout.rearM+.14f;
        float HouseApronZ=>wallDriveZ-9.5f;
        bool houseIntactGoalSeen,houseDetourGoalSeen;
        int houseCutAttempts,houseCutNextStep;
        float[] houseCutStartRoofs;
        HouseDetourTrace houseDetourTrace;
        string houseDetourStage;

        [Serializable] sealed class HouseDamageState
        {
            public int step;
            public string houseInstance,vehicleInstance,columnInstance,leftRoofInstance,rightRoofInstance,wallInstance;
            public int looseColumn,looseWall,intactRods,brokenMortar;
            public float columnBonds,leftRoofY,rightRoofY;
        }

        [Serializable] sealed class HouseDetourRun
        {
            public HouseRoute intact=new(){name="right-intact-continuous"};
            public HouseRoute blocked=new(){name="right-after-collapse"};
            public HouseRoute left=new(){name="left-after-collapse"};
            public HouseCollapse collapse=new();
            public HouseDamageState initial,atRightStop,atApron,atLeftStart,final;
            public Vector3 rightStart,blockedStart,blockedEnd,reverseEnd,leftStart;
            public float targetZ,reverseDistanceM,minReverseSpeedMps,maxStepTravelM;
            public bool returnedFromIntact,reversedClear,laneChanged,sameActors,retainedDamage,passed;
            public string outcome;
        }

        [Serializable] sealed class HouseDetourFrame
        {
            public int step,beat;
            public string stage,blocker;
            public Vector3 position,tails;
            public float speedMps,heading;
        }

        [Serializable] sealed class HouseDetourTrace
        {
            public float stepSeconds;
            public List<HouseDetourFrame> frames=new();
        }

        void ResetHouseDetour()
        {
            houseIntactGoalSeen=houseDetourGoalSeen=false;
            houseCutAttempts=houseCutNextStep=0;
            houseCutStartRoofs=null;
            houseDetourTrace=null;
            float width=connectionLayout.rightLaneX-connectionLayout.leftLaneX+2f;
            float centre=(connectionLayout.leftLaneX+connectionLayout.rightLaneX)*.5f;
            Shape(PrimitiveType.Cube,new Vector3(centre,.002f,HouseGoalZ),new Vector3(width,.004f,.055f),
                lampPaint,false,field).name="House exit goal line";
        }

        bool StrikeHouseCentre(int shot)
        {
            var member=connectionLayout.members.Single(entry=>entry.id=="centre");
            float front=member.cz-member.depth*.5f;
            var origin=new Vector3(0,1.28f,front-4.7f);
            var aim=new Vector3((shot%5-2)*.126f,.48f+(shot/5%4)*.20f,front);
            return StrikeHouse(new Ray(origin,(aim-origin).normalized),connectionMembers["centre"]);
        }

        void ArmHouseDetourCut()
        {
            if(!houseIntactGoalSeen||houseCutStartRoofs!=null||vehicle.HouseFrontZ()>connectionLayout.frontM-.35f)return;
            houseCutStartRoofs=connectionDecks.Select(RoofHeight).ToArray();
            houseCutNextStep=connectionStep;
        }

        void AdvanceHouseDetourCut()
        {
            if(houseCutStartRoofs==null||houseCutAttempts>=42||connectionStep<houseCutNextStep)return;
            float drop=Mathf.Max(houseCutStartRoofs[0]-RoofHeight(connectionDecks[0]),houseCutStartRoofs[1]-RoofHeight(connectionDecks[1]));
            if(connectionMembers["centre"].Wall.Free>35&&drop>.25f)return;
            StrikeHouseCentre(houseCutAttempts++);
            houseCutNextStep=connectionStep+6;
        }

        void ObserveHouseDetour()
        {
            if(houseDetourTrace!=null){
                var blocker=vehicle.CurrentBodyBlock;
                string member=vehicle.UpperStopCollider?vehicle.UpperStopCollider.name:
                    blocker&&TryPiece(blocker,out var piece)?piece.Owner.Root.parent.name:null;
                houseDetourTrace.frames.Add(new HouseDetourFrame{step=connectionStep,beat=vehicle.SupportBeat,
                    stage=houseDetourStage,blocker=member,position=vehicle.Position,tails=vehicle.WallTrialTails(),
                    speedMps=vehicle.RoadSpeed,heading=vehicle.Heading});
            }
            if(houseProof!=null||houseDetourGoalSeen)return;
            if(houseCutStartRoofs!=null){
                if(PastHouse()&&Mathf.Abs(vehicle.Position.x-connectionLayout.leftLaneX)<1f&&
                    vehicle.RetainedShoes(0)==67&&vehicle.RetainedShoes(1)==67)houseDetourGoalSeen=true;
            }else if(!houseIntactGoalSeen&&Mathf.Abs(vehicle.Position.x-connectionLayout.rightLaneX)<1f&&PastHouse()){
                houseIntactGoalSeen=true;
            }
        }

        string HouseDetourHint()
        {
            if(houseDetourGoalSeen)return "已从左路抵达屋后目标线    R 重开";
            if(houseCutStartRoofs!=null)return "共用柱已开始受击 · 先试右路，再倒出换左路，按 2 加速撞 S 墙";
            if(!houseIntactGoalSeen)return "先沿右路开到屋后绿色目标线，再沿原路倒回屋前";
            if(vehicle.Position.z>connectionLayout.frontM-2f)return "已到过目标线 · 按住 S 沿右路倒回屋前";
            return "停在屋前按 G 敲共用柱，等屋盖落下后再试右路";
        }

        HouseDamageState ReadHouseDamage()
        {
            var column=connectionMembers["centre"];
            return new HouseDamageState{step=connectionStep,houseInstance=field.GetEntityId().ToString(),vehicleInstance=vehicle.Root.GetEntityId().ToString(),
                columnInstance=column.GetEntityId().ToString(),leftRoofInstance=connectionDecks[0].T.GetEntityId().ToString(),
                rightRoofInstance=connectionDecks[1].T.GetEntityId().ToString(),wallInstance=wallDriveSample.Root.GetEntityId().ToString(),
                looseColumn=column.Wall.Free,looseWall=wallDriveSample.Free,
                intactRods=connectionRods.Count(rod=>rod.Connected),brokenMortar=wallDriveSample.TrialBrokenMortar().Length,
                columnBonds=column.Wall.TrialConcreteIntegrity(),leftRoofY=RoofHeight(connectionDecks[0]),rightRoofY=RoofHeight(connectionDecks[1])};
        }

        IEnumerator BrakeHouse()
        {
            wallThrottle=wallSteer=0;wallBrake=true;
            for(int i=0;i<20;i++){
                StepHouseTrial();
                if((i&7)==0)yield return null;
            }
        }

        IEnumerator DriveHouseTo(float target,Vector3 axis,float throttle)
        {
            // Brake at the same stopping distance as the manual driving model.
            wallThrottle=throttle;wallSteer=0;wallBrake=false;
            for(int i=0;i<880;i++){
                float speed=Mathf.Abs(vehicle.RoadSpeed);
                if(Vector3.Dot(vehicle.Position,axis)+speed*speed/22f>=target)break;
                StepHouseTrial();
                if((i&15)==0)yield return null;
            }
            yield return BrakeHouse();
        }

        IEnumerator TurnHouseTo(float heading)
        {
            wallThrottle=0;wallBrake=true;
            for(int i=0;i<95;i++){
                float delta=Mathf.DeltaAngle(vehicle.Heading,heading);
                if(Mathf.Abs(delta)<.1f)break;
                wallSteer=Mathf.Clamp(delta/(75f*GroundWalker.Step),-1,1);
                StepHouseTrial();
                if((i&7)==0)yield return null;
            }
            wallSteer=0;
        }

        bool HouseRoofStopConfirmed()
        {
            var frames=houseDetourTrace.frames;
            if(frames.Count<20||frames[^1].blocker!="right-deck")return false;
            return frames[^20].stage==houseDetourStage&&frames[^1].position.z-frames[^20].position.z<.22f;
        }

        IEnumerator VerifyHouseDetour(HouseDetourRun result)
        {
            ResetHouseTrial();
            result.targetZ=HouseGoalZ;
            houseDetourTrace=new HouseDetourTrace{stepSeconds=Time.fixedDeltaTime};
            houseDetourStage="right-intact";
            for(int i=0;i<40;i++)StepHouseTrial();
            result.initial=ReadHouseDamage();
            result.rightStart=vehicle.Position;
            HouseCamera();
            yield return CheckHouseRoute(result.intact);
            result.intact.passed=result.intact.clearedHouse&&result.intact.detachedWallParts==0&&result.intact.initialRoofDriftM<.025f;
            yield return CaptureHouse("05-detour-right-intact");

            houseDetourStage="return-from-intact";
            yield return DriveHouseTo(-HouseApronZ,Vector3.back,-1);
            result.returnedFromIntact=vehicle.HouseFrontZ()<connectionLayout.frontM-.35f&&
                Vector3.Distance(vehicle.Position,result.rightStart)<.18f;
            houseDetourStage="cut-centre";
            yield return CheckHouseCollapse(result.collapse);
            result.blockedStart=vehicle.Position;
            BeginHouseRouteObservation();
            houseDetourStage="right-blocked";
            yield return CheckHouseRoute(result.blocked,confirmRoofStop:true);
            result.blockedEnd=vehicle.Position;
            result.blocked.passed=!result.blocked.clearedHouse&&result.blocked.lastBlockingMember=="right-deck"&&
                Mathf.Abs(vehicle.RoadSpeed)<.03f&&result.blockedEnd.z-result.blockedStart.z>2&&HouseRoofStopConfirmed();
            result.atRightStop=ReadHouseDamage();
            yield return CaptureHouse("06-detour-right-blocked");

            houseDetourStage="reverse-from-roof";
            yield return DriveHouseTo(-HouseApronZ,Vector3.back,-1);
            result.reverseEnd=vehicle.Position;
            result.reverseDistanceM=result.blockedEnd.z-result.reverseEnd.z;
            result.minReverseSpeedMps=houseDetourTrace.frames.Where(frame=>frame.stage==houseDetourStage).Min(frame=>frame.speedMps);
            result.reversedClear=vehicle.HouseFrontZ()<connectionLayout.frontM-.35f&&result.reverseDistanceM>2&&
                result.minReverseSpeedMps<-.5f&&Mathf.Abs(vehicle.Position.z-HouseApronZ)<.18f;
            result.atApron=ReadHouseDamage();

            houseDetourStage="cross-apron";
            yield return TurnHouseTo(270);
            yield return DriveHouseTo(-connectionLayout.leftLaneX,Vector3.left,1);
            yield return TurnHouseTo(0);
            result.leftStart=vehicle.Position;
            result.laneChanged=Mathf.Abs(vehicle.Position.x-connectionLayout.leftLaneX)<.15f&&
                Mathf.Abs(Mathf.DeltaAngle(vehicle.Heading,0))<.1f&&vehicle.HouseFrontZ()<connectionLayout.frontM-.35f;
            result.atLeftStart=ReadHouseDamage();
            BeginHouseRouteObservation();
            vehicle.DriveCap=GroundVehicle.FastCap;
            houseDetourStage="left-breach";
            yield return CheckHouseRoute(result.left);
            result.final=ReadHouseDamage();
            HouseRearCamera();
            yield return CaptureHouse("07-detour-left-outcome");

            var frames=houseDetourTrace.frames;
            for(int i=1;i<frames.Count;i++)
                result.maxStepTravelM=Mathf.Max(result.maxStepTravelM,Vector3.Distance(frames[i-1].position,frames[i].position));
            var states=new[]{result.atRightStop,result.atApron,result.atLeftStart,result.final};
            var initial=result.initial;
            result.sameActors=states.All(state=>state.houseInstance==initial.houseInstance&&state.vehicleInstance==initial.vehicleInstance&&
                state.columnInstance==initial.columnInstance&&state.leftRoofInstance==initial.leftRoofInstance&&
                state.rightRoofInstance==initial.rightRoofInstance&&state.wallInstance==initial.wallInstance)&&result.maxStepTravelM<.40f;
            result.retainedDamage=states.All(state=>state.columnBonds<=result.atRightStop.columnBonds+.001f&&
                state.intactRods<=result.atRightStop.intactRods&&state.looseColumn>=result.atRightStop.looseColumn)&&
                result.atLeftStart.rightRoofY<initial.rightRoofY-.20f&&result.final.rightRoofY<initial.rightRoofY-.20f;
            result.left.passed=result.left.firstContactTick>0&&result.final.brokenMortar>result.atLeftStart.brokenMortar&&
                result.final.looseWall>result.atLeftStart.looseWall&&(result.left.clearedHouse||
                    !string.IsNullOrEmpty(result.left.lastBlockingMember)&&Mathf.Abs(vehicle.RoadSpeed)<.05f);
            result.outcome=result.left.clearedHouse?"left-detour-reached-goal":
                result.left.passed?"left-detour-blocked-by-material":"left-detour-unresolved";
            result.passed=result.intact.passed&&result.returnedFromIntact&&result.collapse.passed&&result.blocked.passed&&
                Vector3.Distance(result.blockedStart,result.rightStart)<.18f&&result.blocked.requestedSpeedMps==result.intact.requestedSpeedMps&&
                result.reversedClear&&result.laneChanged&&result.sameActors&&result.retainedDamage&&result.left.passed&&
                result.left.maxConcretePenetrationM<WallPenetrationLimit;
            File.WriteAllText(Path.Combine(houseProof,"detour-trace.json"),JsonUtility.ToJson(houseDetourTrace,true));
            houseDetourTrace=null;
            Debug.Log("HOUSE_DETOUR "+JsonUtility.ToJson(result));
        }
    }

    internal sealed partial class GroundVehicle
    {
        internal float HouseFrontZ()
        {
            float front=hull.bounds.max.z;
            for(int side=0;side<2;side++)
                foreach(var part in ActiveSide(side))front=Mathf.Max(front,part.bounds.max.z);
            return front;
        }
    }
}
