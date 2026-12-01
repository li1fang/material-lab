using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal string[] BrokenFinishBackingSeams()=>joints.Where(j=>j.MortarNormal!=Vector3.zero&&!j.Live)
            .Select(j=>$"{Math.Min(j.A.Id,j.B.Id)}/{Math.Max(j.A.Id,j.B.Id)}").OrderBy(id=>id,StringComparer.Ordinal).ToArray();
    }
    public sealed partial class GroundLab
    {
        IEnumerator ExerciseFacade()
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(villageOutput);
            var h=village.Single();var w=h.Front;var door=h.walls.Single(r=>r.name=="door-s");
            var shots=new List<object>();var quiet=new List<double>();var active=new List<double>();
            var events=new List<object>();string priorState=null;
            var sheet=beamSheets.TryGetValue(w.Wall,out var surface)?surface:null;
            var fallFrames=new List<double>();
            int firstTilt=-1;
            int step=0;
            void Advance(int n,List<double> times=null){
                accessStepping=true;
                try{for(int i=0;i<n;i++){
                    long start=Stopwatch.GetTimestamp();FixedUpdate();step++;
                    times?.Add((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
                    if(brickField){
                        if(firstTilt<0 && w.Wall.Pieces.Any(p=>p.Group && Vector3.Dot(p.T.up,Vector3.up)<.99863f))firstTilt=step;
                        var broken=w.Wall.BrokenFinishBackingSeams();
                        var free=w.Wall.Pieces.Where(p=>p.Group).Select(p=>p.Id).ToArray();
                        var split=w.Wall.TrialSplitBrickIds();
                        string state=string.Join(",",broken)+"|"+string.Join(",",free)+"|"+string.Join(",",split);
                        if(state!=priorState){events.Add(new{step,broken,free,split});priorState=state;}
                    }
                }}finally{accessStepping=false;}
                Physics.SyncTransforms();
            }
            void FrameView(bool inside=false,bool close=false){
                var p=inside?new Vector3(-.88f,1.36f,1.55f):close?new Vector3(-1.36f,1.30f,-3.35f):new Vector3(-1.45f,2.78f,-7.6f);
                var at=inside?new Vector3(-1.75f,.96f,0):close?new Vector3(-1.75f,.98f,.16f):new Vector3(0,1.14f,1.05f);
                var cam=h.root.TransformPoint(p);
                eye.transform.SetPositionAndRotation(cam,Quaternion.LookRotation(h.root.TransformPoint(at)-cam));
            }
            bool Solid(ConcreteWallRuntime wall,float x,float y,int sign){
                var ray=new Ray(wall.transform.TransformPoint(new Vector3(x,y,sign*.48f)),wall.transform.forward*(-sign));
                return Physics.Raycast(ray,.96f,~(1<<2),QueryTriggerInteraction.Ignore);
            }
            bool Coated(float x,float y,int sign){
                var ray=new Ray(w.transform.TransformPoint(new Vector3(x,y,sign*.48f)),w.transform.forward*(-sign));
                return RenderedCover(finish.Where(t=>t.mesh.gameObject.activeInHierarchy).Select(t=>t.mesh.GetComponent<MeshFilter>()),ray,.96f);
            }
            int Released()=>finish.Count(t=>t.release>=0);
            int AttachedFront()=>finish.Count(t=>t.release<0&&t.mesh.name.StartsWith("front-s/face/",StringComparison.Ordinal));
            var ids=w.Wall.Pieces.Select(p=>p.Id).ToArray();
            string mountedRules=w.Wall.BrickRuleSignature();
            var roofBefore=h.decks.Select(p=>p.Group.worldCenterOfMass.y).ToArray();
            var headPoints=headers.ToDictionary(k=>k.Key,k=>k.Value.Wall.Pieces.First().T.position);
            Advance(60,quiet);
            var headerDrift=headers.ToDictionary(k=>k.Key,k=>Vector3.Distance(headPoints[k.Key],k.Value.Wall.Pieces.First().T.position));
            HouseRequire(headerDrift.Values.Max()<.045,"Header moved before play "+JsonConvert.SerializeObject(headerDrift));
            HouseRequire(Released()==0 && w.Wall.Free==0 && door.Wall.Free==0,"Initial wall or finish unstable");
            HouseRequire(coatRoot.GetComponentsInChildren<Collider>(true).Length==0 && (finishMode=="bare" || finish.Count>100),"Surface coverage/collider contract");
            HouseRequire(!Solid(w,0,.97f,-1)&&!Solid(w,0,.97f,1)&&Solid(w,0,.60f,-1)&&Solid(w,0,.60f,1)
                && !Coated(0,.97f,-1) && !Coated(0,.97f,1),"Initial window must be open above a physical sill");
            var bearings=new List<object>();
            foreach(var receiver in new[]{w,door})foreach(int side in new[]{-1,1}){
                var seat=receiver.Wall.Pieces.Select(p=>p.Brick).Distinct().Where(u=>u.Row==7 && u.Rest.center.x*side>0)
                    .OrderByDescending(u=>u.Rest.size.x).First();
                var axis=receiver.transform.TransformPoint(seat.Rest.center+Vector3.forward*.041f);
                var top=Physics.RaycastAll(axis+Vector3.up*.22f,Vector3.down,.24f).Where(hit=>receiver.Targets.ContainsKey(hit.collider)).OrderBy(hit=>hit.distance).FirstOrDefault();
                var head=headers[receiver.name];
                var underside=Physics.RaycastAll(axis,Vector3.up,.28f).Where(hit=>head.Targets.ContainsKey(hit.collider)).OrderBy(hit=>hit.distance).FirstOrDefault();
                HouseRequire(top.collider && underside.collider && Mathf.Abs(underside.point.y-top.point.y)<.018f,
                    receiver.name+" bearing "+seat.Id+" at "+axis+" top="+top.point+" underside="+underside.point);
                bearings.Add(new{wall=receiver.name,side,brick=seat.Id,gap=underside.point.y-top.point.y});
            }
            FrameView();yield return new WaitForEndOfFrame();SaveHouseFrame("outside-intact");
            var presentation=new List<double>();
            for(int i=0;i<32;i++){
                long start=Stopwatch.GetTimestamp();Advance(1);
                yield return new WaitForEndOfFrame();
                presentation.Add((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
            }
            FrameView(false,true);yield return new WaitForEndOfFrame();SaveHouseFrame("window-intact");

            var walk=new List<object>();
            void Walk(Vector3 goal){
                int moves=0;
                while(moves++<240){
                    var delta=new Vector2(goal.x-walker.Foot.x,goal.z-walker.Foot.z);
                    if(delta.magnitude<.16f)break;
                    walker.Input(delta.normalized,false);Advance(1);
                }
                walker.Input(Vector2.zero,false);walk.Add(new{moves,x=walker.Foot.x,z=walker.Foot.z});
                HouseRequire(moves<240,"Door route stopped at "+walker.Foot+" towards "+goal);
            }
            Walk(door.transform.TransformPoint(new Vector3(0,0,-1.05f)));
            Walk(door.transform.TransformPoint(new Vector3(0,0,1.08f)));
            Walk(door.transform.TransformPoint(new Vector3(0,0,-1.05f)));
            void Ball(float x,float y,int power,int wait){
                var ray=new Ray(w.transform.TransformPoint(new Vector3(x,y,-.78f)),w.transform.forward);
                shots.Add(new{tick=step,x,y,power,wait});
                AimAction(ray,power,0);Advance(wait,active);
            }
            int BrickAtTap(){
                var ray=new Ray(w.transform.TransformPoint(new Vector3(-1.5f,1.31f,-.78f)),w.transform.forward);
                return Physics.Raycast(ray,out var hit,.98f) && w.Targets.TryGetValue(hit.collider,out var p)?p.Brick.Id:-1;
            }
            int initialBrick=BrickAtTap();
            Ball(-1.5f,1.31f,1,35);
            int afterTap=Released();
            bool tappedBrick=initialBrick>=0 && BrickAtTap()==initialBrick;
            bool tapExposed=!Coated(-1.5f,1.31f,-1);
            if(brickField)HouseRequire(tappedBrick && tapExposed,"Tap at window did not reveal original brick");
            HouseRequire(finishMode=="bare" || afterTap>0 && afterTap<10 && AttachedFront()>10,"First tap was not local; peeled "+afterTap);
            HouseRequire(Solid(w,0,.60f,-1),"Light tap removed distant sill");
            FrameView(false,true);yield return new WaitForEndOfFrame();SaveHouseFrame("light-tap");
            foreach(float y in new[]{.60f,.36f,.125f})foreach(float x in new[]{-.25f,.04f,.27f,.04f}){
                Ball(x,y,8,8);
            }
            for(int i=0;i<80;i++){
                long start=Stopwatch.GetTimestamp();Advance(1,active);
                yield return new WaitForEndOfFrame();
                fallFrames.Add((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
            }
            bool outClear=!Solid(w,.04f,.60f,-1)&&!Coated(.04f,.60f,-1);
            bool inClear=!Solid(w,.04f,.60f,1)&&!Coated(.04f,.60f,1);
            int afterRest=Released(),front=AttachedFront();
            int broken=w.Wall.TrialBrokenMortar().Length;
            HouseRequire(broken>0 && outClear && inClear && (finishMode=="bare"||front>0&&afterRest>afterTap),"Window enlargement failed "+outClear+"/"+inClear+" released="+afterRest+" front="+front+" mortar="+broken);
            var retained=finish.Where(t=>t.release>=0).ToArray();
            HouseRequire(retained.All(t=>!t.mesh.gameObject.activeSelf),"Released finish still obstructs the scene");
            FrameView(false,true);yield return new WaitForEndOfFrame();SaveHouseFrame("outside-open");
            Walk(door.transform.TransformPoint(new Vector3(0,0,-1.05f)));
            Walk(door.transform.TransformPoint(new Vector3(0,0,1.08f)));
            FrameView(true);yield return new WaitForEndOfFrame();SaveHouseFrame("inside-open");
            Advance(32);
            HouseRequire(!Solid(w,.04f,.60f,-1)&&!Solid(w,.04f,.60f,1)&&retained.All(t=>!t.mesh.gameObject.activeSelf),"Opening closed again");
            // An undisturbed standard panel in the same ordinary scene must still answer the acceptance strike.
            var refWall=h.walls.Single(r=>r.name=="rear-east");
            var referenceRay=new Ray(refWall.transform.TransformPoint(new Vector3(.11f,.83f,-.80f)),refWall.transform.forward);
            HouseRequire(Physics.Raycast(referenceRay,out var refHit,1.5f) && refWall.Targets.TryGetValue(refHit.collider,out var refPiece)
                && refPiece.Id==45 && refWall.TryImpact(refHit,referenceRay.direction,10) && refWall.Wall.TrialBrokenMortar().Length==7 && refWall.Wall.Free==2,"S reference response differs");
            int referenceFree=refWall.Wall.Free;
            // Exercise the ordinary player dispatcher on the remaining complete flank modules.
            var sideWall=h.walls.Single(r=>r.name=="east-s");
            int startContacts=contacts.Count;
            void SideShot(ConcreteWallRuntime panel,float x,float y,int level,int tool){
                AimAction(new Ray(panel.transform.TransformPoint(new Vector3(x,y,-.75f)),panel.transform.forward),level,tool);
            }
            for(int level=1;level<=10;level++){SideShot(sideWall,(level%4-1.5f)*.6f,1f,level,0);Advance(10);}
            int levelsHit=contacts.Skip(startContacts).Where(c=>c.piece>=0).Select(c=>c.shot).Distinct().Count(),through=lastThroughCount;
            var west=h.walls.Single(r=>r.name=="west-s");
            SideShot(west,.1f,1.1f,6,1);Advance(155);int pulse=lastPulseCount;
            SideShot(west,-.64f,.78f,6,2);Advance(8);bool placed=charge;
            SideShot(west,-.64f,.78f,6,2);Advance(10);int patched=lastPulseCount;
            HouseRequire(levelsHit==10 && through>0 && pulse>0 && placed && !charge && patched>0,
                $"Tool continuity {levelsHit}/{through}/{pulse}/{placed}/{patched}");
            var collapseFrames=new List<double>();var collapseSteps=new List<double>();var stressShots=new List<object>();
            int stressLoose=0,stressPeakMoving=0,firstStressRelease=-1;
            int[] releasedRear=Array.Empty<int>();
            if(brickField){
                // A fresh, full-height rear S panel in the same house. Measure rendered frames during loss of support.
                var panel=h.walls.Single(r=>r.name=="rear-west");var parts=panel.Wall.Pieces;
                HouseRequire(parts.All(p=>!p.Group),"Stress panel was already damaged");
                var look=panel.transform.TransformPoint(new Vector3(0,.85f,0));
                var camera=panel.transform.TransformPoint(new Vector3(.8f,1.5f,4.2f));
                eye.transform.SetPositionAndRotation(camera,Quaternion.LookRotation(look-camera));
                for(int t=0;t<160;t++){
                    long start=Stopwatch.GetTimestamp();
                    if(t<96 && t%4==0){
                        int shot=t/4;
                        float x=-1.54f+shot%8*.44f,y=.12f+shot/8*.245f;
                        stressShots.Add(new{t,x,y,power=10});
                        AimAction(new Ray(panel.transform.TransformPoint(new Vector3(x,y,.8f)),-panel.transform.forward),10,0);
                    }
                    Advance(1,collapseSteps);
                    stressLoose=Math.Max(stressLoose,parts.Count(p=>p.Group));
                    if(firstStressRelease<0 && stressLoose>0)firstStressRelease=t;
                    stressPeakMoving=Math.Max(stressPeakMoving,parts.Count(p=>p.Group &&
                        p.Group.GetPointVelocity(p.T.position).sqrMagnitude>.01f));
                    yield return new WaitForEndOfFrame();
                    collapseFrames.Add((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
                    if(t==58)SaveHouseFrame("falling-wall");
                }
                releasedRear=parts.Where(p=>p.Group).Select(p=>p.Id).OrderBy(id=>id).ToArray();
                HouseRequire(stressLoose>=parts.Count/2 && stressPeakMoving>=12,
                    $"Whole-wall load not exercised: {stressLoose} loose, {stressPeakMoving} moving");
            }
            double P95(List<double> values)=>values.OrderBy(v=>v).ElementAt((int)Math.Ceiling(values.Count*.95)-1);
            object Courses(ConcreteWallRuntime wall)=>wall.Wall.Pieces.Select(p=>p.Brick).Distinct().GroupBy(u=>u.Row).Select(g=>new{
                row=g.Key, bricks=g.OrderBy(u=>u.Id).Select(u=>new {u.Id,left=u.Rest.min.x,right=u.Rest.max.x,bottom=u.Rest.min.y,top=u.Rest.max.y})
            }).ToArray();
            var result=new{passed=true,finishMode,material=SoftMasonryMaterial.Id,sourceMaterialGeometry=SoftMasonryMaterial.Geometry,sourceRules=SoftMasonryMaterial.Rules,mountedRules,omitted,
                windowHalves=ids,doorHalves=door.Wall.Pieces.Count,windowBindings=w.Targets.Count,doorBindings=door.Targets.Count,
                courses=Courses(w),doorCourses=Courses(door),walk,bearings,headerDrift,roofDrift=h.decks.Select((p,i)=>p.Group.worldCenterOfMass.y-roofBefore[i]).ToArray(),
                referenceFree,tools=new{levelsHit,through,pulse,placed,patched},
                shots,finishPieces=finish.Count,afterTap,afterRest,frontRetained=front,windowMortarBroken=broken,outClear,inClear,
                brickField,events,firstTilt,tappedBrick,tapExposed,fallFrameP95Ms=P95(fallFrames),
                stress=brickField?new{shots=stressShots,loose=stressLoose,peakMoving=stressPeakMoving,firstStressRelease,releasedRear,
                    frameP95Ms=P95(collapseFrames),stepP95Ms=P95(collapseSteps)}:null,
                brickPlaster=sheet==null?null:new{sheet.Total,sheet.CrossBrick,sheet.Sheared,sheet.Carried,sheet.Torn,sheet.Exits,sheet.Attached},
                outsideAndInsideAfterStop=true,physicsIdleP95Ms=P95(quiet),physicsDamageP95Ms=P95(active),
                frames=presentation.Count,frameP95Ms=P95(presentation),step};
            File.WriteAllText(Path.Combine(villageOutput,"witness.json"),JsonConvert.SerializeObject(result,Formatting.Indented));
            Application.Quit(0);
        }
    }
}

