using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        const float BridgeFollowDrop=.08f;
        const int PierStrikeSpacing=6;
        MovingBridgeCut movingBridgeCut;

        [Serializable] sealed class MovingBridgeReport
        {
            public BridgeRun route=new(){name="pier-cut-while-crossing"};
            public MovingBridgeCut cut;
            public string outcome;
            public bool passed;
        }

        [Serializable] sealed class MovingBridgeCut
        {
            public string pier="near-span-inner-pier";
            public int firstHitStep,firstReleaseStep,firstNearDropStep,firstVehicleDropStep,firstFollowStep,firstAirborneStep;
            public int nearProbesAtHit,innerBearingAgeAtHit,outerBearingAgeAtHit,hits,loosePierPieces;
            public int outerBearingSamplesAfterRelease,firstFarSupportStep;
            public float firstHitZ,firstHitSpeedMps,nearLoadAtHitN,bondLoss,nearDropM,farDropM,vehicleDropM,vehicleDropOnNearM;
            public bool otherPiersIntact;
            internal int attempts,nextStrikeStep,nearProbes,farProbes,outerBearingsAtRelease;
            internal float initialNearY,initialFarY,initialVehicleY,initialBonds;
            internal List<MovingBridgeFrame> frames;
        }

        [Serializable] sealed class MovingBridgeFrame
        {
            public int step,nearProbes,farProbes,innerBearingAge,outerBearingAge,loosePierPieces,leftShoes,rightShoes;
            public float speedMps,nearY,farY;
            public Vector3 vehiclePosition;
            public string blocker;
            public bool airborne;
        }

        [Serializable] sealed class MovingBridgeTrace
        {
            public float stepSeconds;
            public List<MovingBridgeFrame> frames;
        }

        void ArmMovingBridgeCut(bool record=false)
        {
            if(movingBridgeCut!=null)return;
            movingBridgeCut=new MovingBridgeCut{frames=record?new List<MovingBridgeFrame>():null};
        }

        bool HitNearBridgePier(int shot)
        {
            float x=(shot%5-2)*.154f;
            var basePosition=candidate?bridgeOrigin:Vector3.zero;
            var origin=basePosition+new Vector3(x,.56f,-1.86f);
            var aim=basePosition+new Vector3(x,.32f+(shot/5%3)*.17f,-.68f);
            return StrikeBridge(new Ray(origin,(aim-origin).normalized),bridgePiers[1]);
        }

        void AdvanceMovingBridgeCut()
        {
            var cut=movingBridgeCut;
            if(cut==null)return;
            cut.nearProbes=cut.farProbes=0;
            for(int i=0;i<4;i++){
                if(!TryBridgeLoadProbe(i,out _,out var piece))continue;
                if(piece.Owner==bridgeSpans[0].Wall)cut.nearProbes++;
                if(piece.Owner==bridgeSpans[1].Wall)cut.farProbes++;
            }
            var seat=spanSeats[0];
            if(cut.attempts>=50||bridgeStep<cut.nextStrikeStep||(cut.nearDropM>.22f&&cut.loosePierPieces>20))return;
            if(cut.firstHitStep==0){
                if(cut.nearProbes!=4||vehicle.RoadSpeed<=.20f||bridgeStep-seat.LastRightBearingStep>3)return;
                cut.nearProbesAtHit=cut.nearProbes;
                cut.innerBearingAgeAtHit=bridgeStep-seat.LastRightBearingStep;
                cut.outerBearingAgeAtHit=bridgeStep-seat.LastLeftBearingStep;
                cut.nearLoadAtHitN=bridgeLoadN;
                cut.firstHitZ=vehicle.Position.z;cut.firstHitSpeedMps=vehicle.RoadSpeed;
                cut.initialNearY=spanMarkers[0].position.y;cut.initialFarY=spanMarkers[1].position.y;
                cut.initialVehicleY=vehicle.Position.y;cut.initialBonds=bridgePiers[1].Wall.TrialConcreteIntegrity();
            }
            if(HitNearBridgePier(cut.attempts++)){
                cut.hits++;
                if(cut.firstHitStep==0)cut.firstHitStep=bridgeStep;
            }
            cut.nextStrikeStep=bridgeStep+PierStrikeSpacing;
        }

        void ObserveMovingBridgeCut()
        {
            var cut=movingBridgeCut;
            if(cut==null||cut.firstHitStep==0)return;
            var seat=spanSeats[0];
            var nearY=spanMarkers[0].position.y;
            var farY=spanMarkers[1].position.y;
            var pier=bridgePiers[1].Wall;
            cut.loosePierPieces=pier.Free;
            if(cut.firstReleaseStep==0&&cut.loosePierPieces>0){
                cut.firstReleaseStep=bridgeStep;
                cut.outerBearingsAtRelease=seat.LeftBearings;
            }
            if(cut.firstReleaseStep>0)cut.outerBearingSamplesAfterRelease=seat.LeftBearings-cut.outerBearingsAtRelease;
            cut.nearDropM=Mathf.Max(cut.nearDropM,cut.initialNearY-nearY);
            cut.farDropM=Mathf.Max(cut.farDropM,cut.initialFarY-farY);
            float vehicleDrop=cut.initialVehicleY-vehicle.Position.y;
            cut.vehicleDropM=Mathf.Max(cut.vehicleDropM,vehicleDrop);
            if(cut.nearProbes>0){
                cut.vehicleDropOnNearM=Mathf.Max(cut.vehicleDropOnNearM,vehicleDrop);
                if(cut.firstFollowStep==0&&vehicleDrop>=BridgeFollowDrop&&cut.initialNearY-nearY>=BridgeFollowDrop)
                    cut.firstFollowStep=bridgeStep;
            }
            if(cut.firstNearDropStep==0&&cut.nearDropM>=BridgeFollowDrop)cut.firstNearDropStep=bridgeStep;
            if(cut.firstVehicleDropStep==0&&cut.vehicleDropM>=BridgeFollowDrop)cut.firstVehicleDropStep=bridgeStep;
            if(cut.firstAirborneStep==0&&vehicle.Airborne)cut.firstAirborneStep=bridgeStep;
            if(cut.firstFarSupportStep==0&&cut.farProbes>0)cut.firstFarSupportStep=bridgeStep;
            if(cut.frames==null)return;
            var blocker=vehicle.CurrentBodyBlock;
            cut.frames.Add(new MovingBridgeFrame{step=bridgeStep,nearProbes=cut.nearProbes,farProbes=cut.farProbes,
                innerBearingAge=bridgeStep-seat.LastRightBearingStep,outerBearingAge=bridgeStep-seat.LastLeftBearingStep,
                loosePierPieces=cut.loosePierPieces,vehiclePosition=vehicle.Position,nearY=nearY,farY=farY,
                leftShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(true)),rightShoes=vehicle.RetainedShoes(vehicle.TrackSideIndex(false)),
                speedMps=vehicle.RoadSpeed,airborne=vehicle.Airborne,
                blocker=blocker&&TryPiece(blocker,out var piece)?piece.Owner.Root.parent.name:null});
        }

        IEnumerator VerifyMovingBridgeCut(MovingBridgeReport result)
        {
            ResetBridge();
            for(int i=0;i<52;i++)StepBridgeTrial();
            BridgeCamera();
            ArmMovingBridgeCut(record:true);
            yield return RunBridgeRoute(result.route);
            yield return CaptureBridge("09-moving-route-outcome");
            var cut=result.cut=movingBridgeCut;
            for(int i=0;i<65;i++)StepBridgeTrial();
            var pier=bridgePiers[1].Wall;
            cut.bondLoss=cut.initialBonds-pier.TrialConcreteIntegrity();
            cut.otherPiersIntact=bridgePiers[0].Wall.Free==0&&bridgePiers[2].Wall.Free==0&&bridgePiers[3].Wall.Free==0;
            var route=result.route;
            bool crossed=route.allTailsClear&&route.exitBankSupported;
            bool stopped=!route.allTailsClear&&(route.minRoadHeightM<BridgeTop-.12f||!string.IsNullOrEmpty(route.blocker));
            route.passed=route.maxCrossTrackM<.01f&&(crossed||stopped);
            bool followed=cut.firstFollowStep>0;
            result.outcome=crossed?(followed?"followed-then-crossed":"crossed"):
                stopped?(followed?"followed-and-stopped":"stopped"):"unresolved";
            result.passed=route.passed&&cut.firstHitStep>0&&cut.nearProbesAtHit==4&&cut.nearLoadAtHitN>0&&
                cut.innerBearingAgeAtHit<=3&&cut.firstHitSpeedMps>.20f&&cut.firstReleaseStep>=cut.firstHitStep&&
                cut.firstNearDropStep>=cut.firstReleaseStep&&cut.nearDropM>.12f&&cut.farDropM<.06f&&
                cut.bondLoss>0&&cut.otherPiersIntact&&cut.outerBearingSamplesAfterRelease>0;
            File.WriteAllText(Path.Combine(bridgeProof,"moving-cut-trace.json"),
                JsonUtility.ToJson(new MovingBridgeTrace{stepSeconds=Time.fixedDeltaTime,frames=cut.frames},true));
            Debug.Log("BRIDGE_MOVING_CUT "+JsonUtility.ToJson(result));
        }

        string MovingBridgeCutHint()
        {
            var cut=movingBridgeCut;
            if(cut==null)return "G 准备行驶中拆墩";
            if(cut.firstHitStep==0)return "已待命 · 保持前进，四个履带测点压上近跨后敲内墩";
            return "近跨已触发拆墩 · 继续驾驶    R 重开";
        }
    }
}
