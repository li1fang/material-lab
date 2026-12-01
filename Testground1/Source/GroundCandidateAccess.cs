using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool accessProof,accessStepping;
        [Serializable] sealed class AccessRun {
            public string vehicle,blocker,blockerOwner,build;
            public int shots,steps,parts,stalledFrames;
            public float recoilM,peakY,lastZ,blockerTop,maxRampFragmentM,finishZ;
            public Vector3 stopPoint,tailZ;
            public bool crossed,passed;
            public float recoilReturnedM,nosePeakDeg,maxLoosePartM,maxLooseBodyM;
            public int groundToBankStep,nearDeckStep,farDeckStep,downToGradeStep;
            public int releasedRampGroups,releasedRampPieces,surfaceProbesLaunched,surfaceProbesHit;
            public bool raisedEntryCrossed;
            public bool intactRoute;
            public int[] wallParts;
            public bool[] openings;
        }

        void StartAccessProof(string path){
            accessProof=true;
            StartCoroutine(RunCandidateAccess(path));
        }

        IEnumerator RunCandidateAccess(string path){
            yield return null;
            var run=new AccessRun {vehicle=vehicle.Version,parts=vehicle.Renderers,
                build=Directory.GetParent(Path.GetFullPath(Application.dataPath+"/..")).Name};
            run.finishZ=bridgeOrigin.z+15;
            run.maxRampFragmentM=courses.SelectMany(c=>c.Wall.Pieces).Max(p=>FractureDiameter(p.Cell));
            run.wallParts=comparisonWalls.Select(c=>c.Wall.Pieces.Count).ToArray();
            run.openings=comparisonWalls.Select(c=>{
                Vector3 hole=c.transform.TransformPoint(new Vector3(.96f,.12f,-.7f));
                return !Physics.Raycast(hole,c.transform.forward,.95f,~(1<<2),QueryTriggerInteraction.Ignore);
            }).ToArray();
            var originalBonds=courses.Concat(new[]{nearApproach,farApproach,bridgeSpans[0],bridgeSpans[1]})
                .ToDictionary(c=>c,c=>c.Wall.IntactConcreteBonds);
            // Look directly through all three as built, before any comparison input.
            var centre=comparisonPositions[1]+Vector3.up*.92f;
            eye.transform.SetPositionAndRotation(centre+new Vector3(0,1.0f,-18.6f),Quaternion.LookRotation(new Vector3(0,-1f,18.6f)));
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            yield return new WaitForSecondsRealtime(.45f);
            yield return new WaitForEndOfFrame();
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path),"initial-wall-openings.png"),frame.EncodeToPNG());Destroy(frame);
            vehicle.ResetAt(bridgeOrigin+new Vector3(0,.003f,-17f),0);
            vehicle.Driving=true;vehicle.DriveCap=GroundVehicle.CrawlCap;
            walker.Capsule.gameObject.SetActive(false);
            Physics.SyncTransforms();
            float furthest=vehicle.Position.z;
            for(int step=0;step<1900;step++){
                bool driving=step>=120;
                vehicle.Input(driving?1:0,0,vehicle.Position+new Vector3(-48,2,0),step==65,false,!driving);
                accessStepping=true;
                try{FixedUpdate();}finally{accessStepping=false;}
                run.steps=step+1;run.shots=vehicle.Shots;run.peakY=Mathf.Max(run.peakY,vehicle.Position.y);
                run.recoilM=Mathf.Max(run.recoilM,vehicle.BarrelTravel);
                if(!driving)run.nosePeakDeg=Mathf.Max(run.nosePeakDeg,vehicle.NoseUp);
                if(step==119)run.recoilReturnedM=vehicle.BarrelTravel;
                for(int patch=0;patch<4;patch++){
                    var surface=vehicle.SupportProbe(patch).collider;
                    if(!surface||!vehicle.IsActiveSupport(patch,PressGapLimit))continue;
                    if(run.groundToBankStep==0&&nearApproach.Targets.ContainsKey(surface))run.groundToBankStep=step;
                    if(run.nearDeckStep==0&&bridgeSpans[0].Targets.ContainsKey(surface))run.nearDeckStep=step;
                    if(run.farDeckStep==0&&bridgeSpans[1].Targets.ContainsKey(surface))run.farDeckStep=step;
                    if(run.downToGradeStep==0&&run.farDeckStep>0&&surface.name=="地面")run.downToGradeStep=step;
                }
                run.tailZ=vehicle.WallTrialTails();run.lastZ=vehicle.Position.z;
                if(driving&&run.lastZ>furthest+.015f){furthest=run.lastZ;run.stalledFrames=0;}
                else if(driving)run.stalledFrames++;
                if(run.stalledFrames>170){
                    run.blocker=vehicle.LastBlock;run.blockerTop=vehicle.LastBlockTop;run.stopPoint=vehicle.LastBlockPoint;
                    var nearest=Physics.OverlapSphere(run.stopPoint,.08f).OrderBy(c=>(c.ClosestPoint(run.stopPoint)-run.stopPoint).sqrMagnitude)
                        .FirstOrDefault(c=>TryPiece(c,out _));
                    if(nearest&&TryPiece(nearest,out var piece))run.blockerOwner=piece.Owner.Root.parent.name;
                    break;
                }
                if(Mathf.Min(run.tailZ.x,Mathf.Min(run.tailZ.y,run.tailZ.z))>run.finishZ){
                    run.crossed=true;break;
                }
                if(step%12==0)yield return null;
            }
            // Also start on the original raised approach, as in Testground 2's reference run.
            vehicle.ResetAt(bridgeOrigin+BridgeSpawn,0);vehicle.Driving=true;vehicle.DriveCap=GroundVehicle.CrawlCap;
            Physics.SyncTransforms();
            for(int step=0;step<700;step++){
                vehicle.Input(1,0,vehicle.Position+Vector3.forward*40,false,false);
                accessStepping=true;
                try{FixedUpdate();}finally{accessStepping=false;}
                Vector3 tails=vehicle.WallTrialTails();
                if(Mathf.Min(tails.x,Mathf.Min(tails.y,tails.z))>bridgeOrigin.z+BridgeEnd+.18f){run.raisedEntryCrossed=true;break;}
                if(step%12==0)yield return null;
            }
            run.intactRoute=originalBonds.All(pair=>pair.Value==pair.Key.Wall.IntactConcreteBonds);
            // Probe the real collision and the same damage dispatch as manual play, after driving.
            var ramp=courses[0];var rampWall=ramp.Wall;
            var inputs=new GroundVehicleEffects(shader,(hit,direction)=>{
                if(ramp.Targets.ContainsKey(hit.collider))run.surfaceProbesHit++;
                ApplyVehicleShellImpact(hit,direction);
            });
            for(int i=0;i<12;i++){
                Vector3 from=ramp.transform.TransformPoint(new Vector3(3f,.72f,-1.5f+.06f*i));
                Vector3 towards=-ramp.transform.right;
                if(inputs.Fire(from-towards*.01f,from,from,towards))run.surfaceProbesLaunched++;
                for(int k=0;k<90;k++){
                    inputs.Advance(Time.fixedDeltaTime);
                    SimulateMasonryPhysics(Time.fixedDeltaTime);
                    if(k%18==0)yield return null;
                }
                yield return null;
            }
            foreach(var group in rampWall.Pieces.Where(p=>p.Group).GroupBy(p=>p.Group)){
                run.releasedRampGroups++;run.releasedRampPieces+=group.Count();
                var bounds=new Bounds();bool first=true;
                foreach(var part in group){
                    run.maxLoosePartM=Mathf.Max(run.maxLoosePartM,FractureDiameter(part.Cell));
                    foreach(var vertex in part.Cell.Points){
                        var local=group.Key.transform.InverseTransformPoint(part.T.TransformPoint(vertex-part.Cell.Centre));
                        if(first){bounds=new Bounds(local,Vector3.zero);first=false;}else bounds.Encapsulate(local);
                    }
                }
                run.maxLooseBodyM=Mathf.Max(run.maxLooseBodyM,bounds.size.magnitude);
            }
            run.passed=run.surfaceProbesLaunched==12&&run.surfaceProbesHit>0&&run.raisedEntryCrossed&&run.intactRoute&&run.groundToBankStep>0&&run.nearDeckStep>0&&run.farDeckStep>0&&
                run.downToGradeStep>0&&run.recoilReturnedM<.001f&&run.releasedRampPieces>0&&run.maxLooseBodyM<1.30f&&run.crossed&&run.peakY>BridgeTop-.08f&&run.maxRampFragmentM<1.30f&&
                run.parts==203&&run.shots==1&&run.recoilM>.08f&&run.openings.All(value=>value);
            File.WriteAllText(path,JsonUtility.ToJson(run,true));Application.Quit(run.passed?0:1);
        }
    }
}
