using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        int proofFrame;
        void NextStep(){
            accessStepping=true;
            try{FixedUpdate();}
            finally{accessStepping=false;}
        }
        void NextReport(object report)=>File.WriteAllText(Path.Combine(villageOutput,"witness.json"),JsonConvert.SerializeObject(report,Formatting.Indented));
        void ViewNext(Vector3 eyeAt,Vector3 target)
            =>eye.transform.SetPositionAndRotation(eyeAt,Quaternion.LookRotation(target-eyeAt));
        IEnumerator ExerciseMaterialNext(string proof){
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(villageOutput);
#if LIGHTHOUSE
            if(proof=="factory-closeout"){var r=VerifyFactoryCloseout();while(r.MoveNext())yield return r.Current;yield break;}
            if(proof.StartsWith("mounted-impact-",StringComparison.Ordinal)){
                yield return MeasureFactoryContact(proof); yield break;
            }
            if(proof.StartsWith("factory-s-wall-",StringComparison.Ordinal)){
                var drive=ExerciseFactoryWallDrive(proof);
                while(drive.MoveNext())yield return drive.Current;
                yield break;
            }
            if(proof=="lighthouse-rim"){
                var rimTrial=ExerciseLighthouseRim();
                while(rimTrial.MoveNext())yield return rimTrial.Current;
                yield break;
            }
#endif
            if(proof.StartsWith("vehicle-plaster-",StringComparison.Ordinal)){
                var vehicleRun=ExerciseVehiclePlaster(proof);
                while(vehicleRun.MoveNext())yield return vehicleRun.Current;
                yield break;
            }
            if(proof=="material-suite"){
                var combined=ExerciseMaterialSuite();
                while(combined.MoveNext())yield return combined.Current;
                yield break;
            }
            if(proof.StartsWith("ornament-column",StringComparison.Ordinal)){
                var column=WitnessOrnamentColumn(proof);
                while(column.MoveNext())yield return column.Current;
                yield break;
            }
            if(proof.StartsWith("curve-",StringComparison.Ordinal)){
                var curve=ExerciseCurvedPlaster(proof);
                while(curve.MoveNext())yield return curve.Current;
                yield break;
            }
            if(proof=="glass-ball"||proof=="glass-steel-release"){
                var glass=ExerciseGlassPane(proof=="glass-steel-release");
                while(glass.MoveNext())yield return glass.Current;
                yield break;
            }
            if(proof.StartsWith("foundation-",StringComparison.Ordinal)||proof=="sheet-fall"){
                var check=proof=="sheet-fall"?ExerciseSheetFall():ExerciseFoundation(proof);
                while(check.MoveNext())yield return check.Current;
                yield break;
            }
            if(proof=="flat-plaster"){
                var walls=ExerciseFlatPlaster();
                while(walls.MoveNext())yield return walls.Current;
                yield break;
            }
            if(proof=="plaster-sheet-matrix"){
                var matrix=ExerciseFlatSheetMatrix();
                while(matrix.MoveNext())yield return matrix.Current;
                yield break;
            }
            if(proof=="tank-proxy"){
                var tank=ExerciseFactoryTank();
                while(tank.MoveNext())yield return tank.Current;
                yield break;
            }
            if(proof=="live-bearing"||proof=="live-bearing-control"||proof=="reinforced-bearing"||proof=="reinforced-bearing-control"){
                var bearing=WitnessLiveBearing(proof.EndsWith("-control"),proof.StartsWith("reinforced-"));
                while(bearing.MoveNext())yield return bearing.Current;
                yield break;
            }
            if(proof=="bearing"){
                var bearing=BearingWitness();
                while(bearing.MoveNext())yield return bearing.Current;
                yield break;
            }
            var results=new List<object>();
            var shotTape=new List<object>();
            var origin=village[0].root.position;
            bool sculpt=proof=="sculpture";
            var art=sculpt?sculptures[1]:sculptures[0];
            bool tap=proof=="soft";
            bool frames=proof=="volume"||proof=="volume-coarse"||proof=="old"||proof=="effects"&&feedbackSound&&feedbackDust;
            int firstFrameTick=0;
            var centre=origin+(sculpt?new Vector3(16,0,-6):new Vector3(7,0,-7));
            Vector3 target=centre+(sculpt?new Vector3(0,1.05f,.32f):new Vector3(proof=="border"?.024f:.095f,.82f,0));
            var dir=sculpt?Vector3.right:Vector3.forward;
            int lastCoreContacts=contacts.Count;
            float Depth(Ray r){
                float max=12;PlasterVolume.Cell seen=null;art.Query(r,ref max,ref seen);return max;
            }
            for(int side=0;side<(sculpt?2:1);side++){
                float sign=side==0?1:-1;
                var ray=new Ray(target-dir*sign*(sculpt?4.8f:2.1f),dir*sign);
                Physics.SyncTransforms();
                HouseRequire(Physics.Raycast(ray,out var initialCore,12f)&&TryPiece(initialCore.collider,out _),"Probe misses initial core");
                string core=initialCore.collider.name;
                TryPiece(initialCore.collider,out var corePiece);
                HouseRequire(!sculpt||(side==0?corePiece.Brick!=null:corePiece.Owner.IsConcrete),"Unexpected material beneath art");
                string coreMaterial=corePiece.Brick!=null?"S砖":"混凝土";
                string coreTarget=corePiece.Owner.Root.name;
                ViewNext(!sculpt?centre+new Vector3(1.25f,1.38f,-3.15f):
                    target-dir*sign*5.5f+new Vector3(0,.78f,-3.1f),target);
                for(int step=0;step<15;step++)NextStep();
                firstFrameTick=connectionStep+1;
                float start=Depth(ray);
                yield return new WaitForEndOfFrame();SaveHouseFrame("intact-"+side);
                int limit=sculpt?16:proof=="soft"||proof=="hard"?1:3;
                var measurements=new List<float>{start};
                var active=new List<double>();
                int coreContacts=contacts.Count;
                for(int hit=0;hit<limit;hit++){
                    int powerLevel=proof=="hard"?7:3;
                    if(tap)powerLevel=1;
                    shotTape.Add(new{tick=connectionStep,side,power=powerLevel,
                        from=new[]{ray.origin.x,ray.origin.y,ray.origin.z},
                        direction=new[]{ray.direction.x,ray.direction.y,ray.direction.z}});
                    AimAction(ray,powerLevel,0);
                    for(int t=0;t<30;t++){
                        long clock=System.Diagnostics.Stopwatch.GetTimestamp();NextStep();
                        active.Add((System.Diagnostics.Stopwatch.GetTimestamp()-clock)*1000d/System.Diagnostics.Stopwatch.Frequency);
                        if(frames){
                            yield return new WaitForEndOfFrame();
                            SaveHouseFrame("frame-"+(proofFrame++).ToString("D4"));
                        }
                    }
                    measurements.Add(Depth(ray));
                    if(hit==0){
                        yield return new WaitForEndOfFrame();SaveHouseFrame("first-"+side);
                    }
                    if(sculpt&&contacts.Skip(coreContacts).Any(c=>c.piece>=0&&c.target==coreTarget))break;
                }
                bool reachedCore=contacts.Skip(coreContacts).Any(c=>c.piece>=0&&c.target==coreTarget);
                lastCoreContacts=contacts.Count-lastCoreContacts;
                results.Add(new{core,coreMaterial,side,measurements,art.Cuts,art.Count,art.ArtworkMeshes,art.ArtworkTriangles,art.TextureSlots,lastCoreContacts,reachedCore,
                    stepP95Ms=active.OrderBy(x=>x).ElementAt((int)Math.Ceiling(active.Count*.95)-1)});
                yield return new WaitForEndOfFrame();SaveHouseFrame("latest-"+side);
                File.WriteAllText(Path.Combine(villageOutput,"measurement.json"),JsonConvert.SerializeObject(new{results,materialCues},Formatting.Indented));
                HouseRequire(!sculpt||reachedCore,"No core hit on sculpture side "+side);
                if(!sculpt&&proof!="old")HouseRequire(measurements.Zip(measurements.Skip(1),(a,b)=>b-a).All(d=>d>.018f&&d<.22f),
                    "Repeated hits didn't deepen a local crater");
            }
            string reportPath=Path.Combine(villageOutput,"measurement.json");
            File.WriteAllText(reportPath,JsonConvert.SerializeObject(new{results,materialCues},Formatting.Indented));
            HouseRequire(proof=="old"||(art.Cuts.Count>0&&art.Cuts.All(c=>c.removedM3>0&&c.conservationErrorM3<.000025f)),"No valid volumetric fracture");
            if(sculpt)HouseRequire(lastCoreContacts>0&&art.ArtworkMeshes==203&&art.TextureSlots>0,"No far-side core contact");
            if(!sculpt&&proof!="old")HouseRequire(art.Cuts.Any(c=>c.remainingM3>0&&c.landedTick>0&&c.peakFlip>=40),"Missing visible chip or landing");
            if(frames)SaveCueTrack(firstFrameTick,proofFrame);
            NextReport(new{passed=true,proof,rimEnabled=plasterRim,shotTape,results,materialCues,stepSeconds=Time.fixedDeltaTime,sounds=witnessSounds.Count,
                sound=feedbackSound,dust=feedbackDust,particles=particleCount,frames=proofFrame});
            Application.Quit(0);
        }
    }
}
