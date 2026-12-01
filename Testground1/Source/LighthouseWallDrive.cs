using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool witnessFactoryDrive;
        int factoryLoadBeats;

        // Factory navigation switches off the standalone wall-trial loop.
        // Service the original track-load receiver from the ordinary scene's vehicle step.
        void AdvanceFactoryWallPressure()
        {
            if(!vehicle.Driving || wallDrive==null || wallLastBeat==vehicle.SupportBeat)return;
            wallLastBeat=vehicle.SupportBeat;
            if(factoryImpact)StepSteelBearing();
            ReadWallPressure(wallDrive);
            if(witnessFactoryDrive){
                factoryLoadBeats++;
                ReadWallDrive();
            }else wallDrive.pressure.Clear();
        }

        Action<float> ObserveFactoryWallSubstep()=>witnessFactoryDrive?RecordWallPhysicsStep:null;

        IEnumerator ExerciseFactoryWallDrive(string proofName)
        {
            bool slow=proofName=="factory-s-wall-crawl",reverse=proofName=="factory-s-wall-reverse";
            HouseRequire(slow || reverse || proofName=="factory-s-wall-fast","Unknown factory drive control");
            HouseRequire(factoryPlaster && !vehicleWallTrial && vehicleWallProof==null && ownsMasonryPhysics,
                "Expected the ordinary plaster factory driving loop");
            var mounted=collection.Entries.Single(e=>e.Id=="S").Structure.Wall;
            HouseRequire(mounted==wallDriveSample && wallDrive.startedIntact && mounted.Free==0,
                "Factory receiver differs from the pristine installed S wall");
            float cap=slow?GroundVehicle.CrawlCap:GroundVehicle.FastCap;
            Vector3 origin=mounted.Root.position,start=origin-Vector3.forward*9.5f;
            HouseRequire((vehicle.Position-start).magnitude<.05f,"Factory vehicle did not start on the accepted route");
            walker.Capsule.gameObject.SetActive(false);
            vehicle.Driving=true;
            vehicle.DriveCap=cap;
            vehicle.ObserveWallBodyMotion=RecordWallPose;
            witnessFactoryDrive=true;
            wallDrive.id=proofName;
            var row=wallDrive;
            Vector3 aim=origin+Vector3.up*.55f;
            ViewNext(origin+new Vector3(5.8f,2.3f,-5.2f),origin+Vector3.up*.55f);
            yield return new WaitForEndOfFrame();
            SaveHouseFrame("01-start");
            bool savedImpact=false;
            float throttle=1;
            int steps=0;
            while(!DriveProofFinished(slow,reverse) && steps++<650){
                if(reverse && row.firstImpactTick>0 && row.reverseCommandTick==0 &&
                    wallLastBeat-row.firstImpactTick>=8 && vehicle.LastBlock!=null && Mathf.Abs(vehicle.RoadSpeed)<.15f &&
                    row.contacts.Count>0 && row.contacts[^1].tick==wallLastBeat){
                    row.reverseCommandTick=wallLastBeat+1;
                    row.blockedBeforeReverse=true;
                    row.blockingZ=vehicle.Position.z;
                    throttle=-1;
                }
                vehicle.Input(throttle,0,aim,false,false,false);
                NextStep();
                if(!savedImpact && row.firstImpactTick>0){
                    yield return new WaitForEndOfFrame();
                    SaveHouseFrame("02-contact");
                    savedImpact=true;
                }else if(steps%32==0)yield return null;
            }
            yield return new WaitForEndOfFrame();
            SaveHouseFrame("03-final");
            bool routeResult=slow ? row.firstOffsetTick>row.firstImpactTick && row.offsetM>=.004f :
                reverse ? row.blockedBeforeReverse && row.backedAway && row.wholeExitTick==0 :
                row.wholeVehicleCleared && row.firstDetachedSeamCutTick>0;
            row.passed=vehicle.Version=="t34-game-candidate-v2-8" && vehicle.Renderers==203 &&
                vehicle.Digest=="2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509" &&
                row.initialHalves==104 && row.leftShoes==67 && row.rightShoes==67 && factoryLoadBeats==row.ticks &&
                row.firstImpactTick>0 && row.firstImpactBandCount==3 && row.firstImpactPointCount>1 &&
                Mathf.Abs(row.closingSpeedMps-cap)<.02f && Mathf.Abs(row.firstImpulseNs-(cap*1.8f+8.2f))<.001f &&
                row.maxChassisPenetrationM<WallPenetrationLimit && row.maxPhysicsSubstepPenetrationM<WallPenetrationLimit && routeResult;
            NextReport(new{passed=row.passed,entry="StartPlasterFactory/FixedUpdate",proof=proofName,material=SoftMasonryMaterial.Id,
                vehicle=vehicle.Version,digest=vehicle.Digest,cap,factoryLoadBeats,steps,start=new[]{start.x,start.y,start.z},
                collisionLimitM=WallPenetrationLimit,followupBeats=WallFollowupBeats,
                report=Newtonsoft.Json.Linq.JObject.Parse(JsonUtility.ToJson(row))});
            Application.Quit(row.passed?0:1);
        }
    }
}
