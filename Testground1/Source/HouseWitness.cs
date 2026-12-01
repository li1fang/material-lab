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
    internal sealed partial class Specimen {
        internal int ObservedGravityReleases,ObservedFootCount,ObservedGravityPieces;
        internal void ObserveGravityRelease(int feet,int released){ObservedGravityReleases++;ObservedFootCount=feet;ObservedGravityPieces=released;}
    }
    public sealed partial class GroundLab
    {
        IEnumerator WitnessVillage(){
#if HOUSE_FACADE
            var args=Environment.GetCommandLineArgs();
            var proof=GetHouseArg(args,"--material-proof");
            var run=proof!=null?ExerciseMaterialNext(proof):
                factoryPlaster||Array.IndexOf(args,"--plaster-proof")>=0?ExercisePlasterGallery():
                Array.IndexOf(args,"--beam-proof")>=0?ExerciseBeam():ExerciseFacade();
#else
            var run=ExerciseHouses();
#endif
            while(true){
                object next;
                try{if(!run.MoveNext())yield break;next=run.Current;}
                catch(Exception e){RejectVillage(e);yield break;}
                yield return next;
            }
        }
        void SaveHouseFrame(string label){
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            try{File.WriteAllBytes(Path.Combine(villageOutput,label+".png"),image.EncodeToPNG());}
            finally{Destroy(image);}
        }
        IEnumerator ExerciseHouses(){
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(villageOutput);
            var a=village[0];var b=village.Last();
            var timer=new Stopwatch();
            int steps=0;
            double Advance(int n){
                timer.Restart();
                accessStepping=true;
                try{for(int i=0;i<n;i++){FixedUpdate();steps++;}}
                finally{accessStepping=false;timer.Stop();}
                return timer.Elapsed.TotalMilliseconds;
            }
            void View(InstalledHouse h){
                var target=h.root.TransformPoint(new Vector3(0,1,1.8f));
                var camera=h.root.TransformPoint(new Vector3(-5,4.1f,-7.5f));
                eye.transform.SetPositionAndRotation(camera,Quaternion.LookRotation(target-camera));
            }
            var audit=new List<object>();var samples=new List<double>();var playback=new List<object>();
            void Save(object value){File.WriteAllText(Path.Combine(villageOutput,"witness.json"),JsonConvert.SerializeObject(value,Formatting.Indented));}
            string Damage(Specimen s)=>string.Join(",",s.TrialBrokenMortar().OrderBy(v=>v));
            var rest=village.SelectMany(h=>h.decks).Select(p=>p.Group.worldCenterOfMass.y).ToArray();
            Advance(40);
            var drift=village.SelectMany(h=>h.decks).Select((p,i)=>Math.Abs(rest[i]-p.Group.worldCenterOfMass.y)).Max();
            HouseRequire(drift<.08,"Unexpected initial roof drift "+drift);
            View(a);yield return new WaitForEndOfFrame();SaveHouseFrame("intact");
            // One completed rendered frame per sample; keep physics tick timings separate.
            var frameWatch=Stopwatch.StartNew();
            var frames=new List<double>();
            for(int i=0;i<32;i++){
                frameWatch.Restart();samples.Add(Advance(1));yield return new WaitForEndOfFrame();frames.Add(frameWatch.Elapsed.TotalMilliseconds);
            }
            var refs=new Dictionary<string,string>();
            var firstMs=new List<double>();
            void Ball(ConcreteWallRuntime w,Vector3 at,int level,int tool=0){
                var ray=new Ray(w.transform.TransformPoint(at),w.transform.forward);
                AimAction(ray,level,tool);
            }
            foreach(var h in village){
                var w=h.Front;var origin=w.transform.TransformPoint(new Vector3(.11f,.83f,-.8f));var dir=w.transform.forward;
                HouseRequire(Physics.Raycast(origin,dir,out var hit,1.5f)&&w.Targets.TryGetValue(hit.collider,out _),h.plan.id+" reference strike missed");
                int half=w.Targets[hit.collider].Id;
                timer.Restart();HouseRequire(w.TryImpact(hit,dir,10),"Reference receiver");timer.Stop();
                firstMs.Add(timer.Elapsed.TotalMilliseconds);
                int opened=w.Wall.TrialBrokenMortar().Length,detached=w.Wall.Free;
                audit.Add(new{id=h.plan.id,half,opened,detached});
                HouseRequire(half==45&&opened==7&&detached==2,h.plan.id+" differs from Testground 1 reference: "+half+"/"+opened+"/"+detached);
                refs[h.plan.id]=Damage(w.Wall);
            }
            Advance(15);
            // Local front-face locations and beats are identical for both orientations.
            var lower=a.Front.Wall.Pieces.Select(p=>p.Brick).Distinct().Where(u=>u.Row==0).OrderByDescending(u=>u.Rest.center.x).ToArray();
            var schedule=lower.Take(lower.Length-1).SelectMany(u=>new[]{u.Rest.center.x,u.Rest.center.x+.045f}).ToArray();
            foreach(var h in village){
                var w=h.Front;
                int gravityBefore=w.Wall.ObservedGravityReleases;
                var beforeY=w.Wall.Pieces.ToDictionary(p=>p.Id,p=>p.T.position.y);
                for(int round=0;round<3;round++){
                    foreach(var x in schedule){
                        float y=round==0?.125f:round==1?.36f:.60f;
                        Ball(w,new Vector3(x,y,-.85f),8);playback.Add(new{house=h.plan.id,round,x,y,level=8,step=steps});
                        Advance(7);
                    }
                    yield return null;
                }
                var beforeWait=w.Wall.Pieces.Select(p=>p.T.position.y).ToArray();
                Advance(75);
                var drop=w.Wall.Pieces.Select((p,i)=>beforeY[p.Id]-p.T.position.y).Max();
                var restDrop=w.Wall.Pieces.Select((p,i)=>beforeWait[i]-p.T.position.y).Max();
                audit.Add(new{id=h.plan.id,afterShots=w.Wall.TrialBrokenMortar().Length,gravity=w.Wall.ObservedGravityReleases,feet=w.Wall.ObservedFootCount,released=w.Wall.ObservedGravityPieces,drop,restDrop});
                Save(new{audit,playback});
                HouseRequire(w.Wall.ObservedGravityReleases>gravityBefore && w.Wall.ObservedFootCount>0 &&
                    w.Wall.ObservedFootCount<=lower.Length && w.Wall.ObservedGravityPieces>0 && drop>.01f,
                    h.plan.id+" gravity release on a narrow footing was not observed");
                if(h==a && village.Count>1)HouseRequire(Damage(b.Front.Wall)==refs[b.plan.id],"First house changed the second front");
            }
            var preserved=Damage(a.Front.Wall);
            var walkProof=new List<object>();
            var initialFoot=walker.Foot;
            void WalkTo(Vector3 goal){
                var initial=walker.Foot;int moves=0;
                for(;moves<320;moves++){
                    var delta=new Vector2(goal.x-walker.Foot.x,goal.z-walker.Foot.z);
                    if(delta.magnitude<.26f)break;
                    walker.Input(delta.normalized,false);Advance(1);
                }
                walker.Input(Vector2.zero,false);
                walkProof.Add(new{from=new[]{initial.x,initial.z},to=new[]{walker.Foot.x,walker.Foot.z},moves});
                HouseRequire(moves<320,"No walking route to "+goal+" reached "+walker.Foot);
            }
            if(village.Count>1)WalkTo(b.root.TransformPoint(new Vector3(-2,0,-3)));
            var centre=b.members["centre"];var top=b.decks.Select(p=>p.Group.worldCenterOfMass.y).ToArray();
            int hits=0;
            for(int i=0;i<50;i++){
                var point=new Vector3((i%5-2)*.126f,.48f+(i/5%4)*.20f,connectionLayout.members.Single(m=>m.id=="centre").cz-.52f);
                var origin=point+Vector3.back*.65f;
                var ray=new Ray(b.root.TransformPoint(origin),b.root.forward);
                if(Physics.Raycast(ray,out var hit,1.5f)&&centre.Targets.ContainsKey(hit.collider)){
                    AimAction(ray,10,0);hits++;
                }
                Advance(6);
                if(i%8==0)yield return null;
                if(b.decks.Select((p,j)=>top[j]-p.Group.worldCenterOfMass.y).Max()>.15f)break;
            }
            Advance(70);
            var roofDrop=b.decks.Select((p,j)=>top[j]-p.Group.worldCenterOfMass.y).ToArray();
            var roofTilt=b.decks.Select(p=>Vector3.Angle(p.Group.rotation*Vector3.up,Vector3.up)).ToArray();
            audit.Add(new{column=b.plan.id,hits,loose=centre.Wall.Free,roofDrop,roofTilt,rods=b.rods.Count(r=>r.Connected)});
            Save(new{audit,playback});
            HouseRequire(centre.Wall.Free>0&&roofDrop.Max()>.10f,"No roof loss after actual column contacts");
            if(village.Count>1){WalkTo(initialFoot);HouseRequire(preserved==Damage(a.Front.Wall),"Damage lost after testing the other house");}
            View(b);yield return new WaitForEndOfFrame();SaveHouseFrame("after-support");
            var after=new List<double>();var afterFrames=new List<double>();
            for(int i=0;i<32;i++){
                frameWatch.Restart();after.Add(Advance(1));yield return new WaitForEndOfFrame();afterFrames.Add(frameWatch.Elapsed.TotalMilliseconds);
            }
            // Other accepted input tools are sent through the same dispatch as manual play.
            var side=b.walls.Single(w=>w.name=="east-s");
            var levels=new List<int>();int startContact=contacts.Count;
            for(int i=1;i<=10;i++){Ball(side,new Vector3((i%4-1.5f)*.6f,1f,-.75f),i);Advance(10);levels.Add(i);}
            int hitLevels=contacts.Skip(startContact).Where(c=>c.piece>=0).Select(c=>c.shot).Distinct().Count();
            var fresh=b.walls.Single(w=>w.name=="west-s");
            Ball(fresh,new Vector3(.1f,1.1f,-.55f),6,1);Advance(155);int pulse=lastPulseCount;
            Ball(fresh,new Vector3(-.64f,.78f,-.55f),6,2);bool placed=charge;
            Ball(fresh,new Vector3(-.64f,.78f,-.55f),6,2);Advance(10);
            var tools=new{levels,hitLevels,penetrationContacts=lastThroughCount,pulse,placed,patchContacts=lastPulseCount};
            Save(new{audit,playback,tools});
            HouseRequire(hitLevels==10 && pulse>0 && placed && !charge && lastPulseCount>0 && lastThroughCount>0,"Continuous input check failed");
            View(a);yield return new WaitForEndOfFrame();SaveHouseFrame("return-to-first");
            double P95(List<double> list)=>list.OrderBy(v=>v).ElementAt((int)Math.Ceiling(list.Count*.95)-1);
            Save(new{passed=true,template=connectionLayoutSha,installed=villageInstall,audit,playback,tools,walkProof,initialRoofDrift=drift,
                firstImpactMs=firstMs,intactPhysicsP95Ms=P95(samples),debrisPhysicsP95Ms=P95(after),
                intactFrameP95Ms=P95(frames),debrisFrameP95Ms=P95(afterFrames),sampleFrames=frames.Count,
                retainedDamage=preserved,steps,vehicle=vehicle.Version,renderers=vehicle.Renderers});
            Application.Quit(0);
        }
    }
}
