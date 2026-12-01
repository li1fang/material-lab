using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using MaterialDestruction.Campus;
using UnityEngine;
using Watch=System.Diagnostics.Stopwatch;

namespace DormPlay
{
    internal sealed class BrickFloorWitness : MonoBehaviour
    {
        internal Collider floor;
        internal int step,first=-1;
        void OnCollisionEnter(Collision hit){if(first<0&&hit.collider==floor)first=step;}
    }

    internal sealed partial class Specimen
    {
        // The stress fixture releases the real bonds at once so both conditions have
        // identical initial positions and body counts independent of replay outcomes.
        internal void ReleaseTestFragments(){
            foreach(var p in Pieces)p.Foot=0;
            foreach(var link in joints)link.Concrete=0;
            Resolve();
            if(SplitBricks*2!=Pieces.Count||Pieces.Select(p=>p.Group).Distinct().Count()!=Pieces.Count)
                throw new InvalidDataException("Stress release did not yield exactly two bodies per brick");
        }
    }

    public sealed partial class GroundLab
    {
        [Serializable] sealed class SMountReport {
            public string material,instance,geometry,rules,rejected,error;
            public int halves,shapes,firstHalf=-1,firstBrokenMortar,firstSplits,firstDetached,hits;
            public int[] cuts=new int[3];
            public bool passed;
        }
        void CheckMountedSIfRequested(string[] args){
            int at=Array.IndexOf(args,"--inspect-mounted-s");
            if(at<0||Array.IndexOf(args,"--observation-ci")<0)return;
            var row=new SMountReport{material=SoftMasonryMaterial.Id};
            try{
                var runtime=houseTrial?houseWalls.Single(w=>w.name=="front-s"):collection.Entries.Single(e=>e.Id=="S").Structure;
                var s=runtime.Wall;
                row.instance=runtime.name;row.geometry=s.MasonrySignature();row.rules=s.BrickRuleSignature();
                row.halves=s.Pieces.Count;row.shapes=runtime.Targets.Count;
                foreach(var unit in s.Pieces.Select(p=>p.Brick).Distinct()){
                    string a=unit.Left.T.GetComponent<MeshFilter>().sharedMesh.name;
                    string b=unit.Right.T.GetComponent<MeshFilter>().sharedMesh.name;
                    if(a!=b||!a.StartsWith("Paired S cut ",StringComparison.Ordinal))throw new InvalidDataException("Mismatched cut "+unit.Id);
                    row.cuts[int.Parse(a.Substring("Paired S cut ".Length))]++;
                }
                // Withdraw one real impact binding from a pristine wall and run the production guard.
                var pair=runtime.Targets.First();
                runtime.Targets.Remove(pair.Key);
                try{SoftMasonryMaterial.CheckSingleModule(runtime);}
                catch(InvalidDataException e){row.rejected=e.Message;}
                finally{runtime.Targets.Add(pair.Key,pair.Value);}
                SoftMasonryMaterial.CheckSingleModule(runtime);
                var dir=runtime.transform.forward;
                var origin=runtime.transform.TransformPoint(new Vector3(.11f,.83f,-.80f));
                for(int i=0;i<8;i++){
                    if(!Physics.Raycast(origin,dir,out var hit,1.5f)||!runtime.Targets.TryGetValue(hit.collider,out var p))break;
                    if(!runtime.TryImpact(hit,dir,10))break;
                    row.hits++;
                    if(i==0){
                        row.firstHalf=p.Id;row.firstBrokenMortar=s.TrialBrokenMortar().Length;
                        row.firstSplits=s.SplitBricks;row.firstDetached=s.Free;
                    }
                    if(s.Free>0)break;
                    s.SettleMasonry(Time.fixedDeltaTime,(i+1)*Time.fixedDeltaTime,false);
                    ConcreteContactPhysics.Step(Time.fixedDeltaTime);
                }
                row.passed=row.firstHalf>=0&&s.TrialBrokenMortar().Length>0&&s.Free>0&&row.rejected!=null&&
                    row.rejected.Contains(runtime.name)&&row.rejected.Contains("collision/impact");
            }catch(Exception e){row.error=e.ToString();}
            File.WriteAllText(args[at+1],JsonUtility.ToJson(row,true));Application.Quit(row.passed?0:1);
        }
        bool cutWitnessActive;
        int cutReplayEnd;
        CutReport cutReplayReport;
        BottomTrace bottomTrace;
        // Follow the original halves through every reparenting. Keep the rendered
        // position as a separate witness to the historical ten-tick measurement.
        sealed class BottomTrace : IDisposable
        {
            readonly MemoryStream buffer=new();
            readonly BinaryWriter writer;
            readonly Bay observed;
            readonly Specimen.Piece[] bottom;
            readonly Vector3[] rest;
            readonly Dictionary<Rigidbody,int> groups=new();
            readonly List<object> events=new();
            object beforeShot;
            int hitsBefore,contactTick=-1;
            public BottomTrace(Bay bay){
                observed=bay;
                writer=new BinaryWriter(buffer);
                bottom=bay.brick.Wall.Pieces.Where(p=>p.Brick.Row==0).OrderBy(p=>p.Id).ToArray();
                rest=bottom.Select(p=>bay.brick.transform.TransformPoint(p.Rest)).ToArray();
                writer.Write(bottom.Length);
                foreach(var p in bottom){writer.Write(p.Id);writer.Write(p.Brick.Id);}
            }
            public void Step(int tick){
                writer.Write(tick);writer.Write(Time.frameCount);
                for(int i=0;i<bottom.Length;i++){
                    var p=bottom[i];var b=p.Group;var t=p.T;
                    var actual=b?b.position+b.rotation*b.transform.InverseTransformPoint(t.position):t.position;
                    int group=0;
                    if(b&&!groups.TryGetValue(b,out group))groups[b]=group=groups.Count+1;
                    writer.Write(group);writer.Write(p.Hits);writer.Write(p.Foot);
                    WritePoint(t.position-rest[i]);WritePoint(actual-rest[i]);
                }
            }
            static object[] NearFloor(Bay bay){
                return bay.brick.Wall.Pieces.Where(p=>p.Brick.Row<=1).Select(p=>{
                    var body=p.Group;var t=p.T;
                    var position=body?body.position+body.rotation*body.transform.InverseTransformPoint(t.position):t.position;
                    var v=body?body.GetPointVelocity(position):Vector3.zero;
                    return (object)new {half=p.Id,foot=p.Foot,hits=p.Hits,free=body!=null,
                        xyz=Coordinates(position-bay.origin),velocity=Coordinates(v),
                        pending=Coordinates(body?body.GetAccumulatedForce():Vector3.zero)};
                }).ToArray();
            }
            static float[] Coordinates(Vector3 v)=>new[]{v.x,v.y,v.z};
            public void BeforeShots(Bay bay){
                hitsBefore=bay.ballHits.Count;beforeShot=NearFloor(bay);
            }
            public void BeforePhysics(Bay bay,int tick){
                if(beforeShot==null)return;
                if(bay.ballHits.Skip(hitsBefore).Any(hit=>hit.material=="brick"&&bottom.Any(p=>p.Id==hit.piece))){
                    contactTick=tick;
                    events.Add(new{tick,stage="before-shot",pieces=beforeShot});
                    events.Add(new{tick,stage="before-physics",pieces=NearFloor(bay)});
                }
                beforeShot=null;
            }
            public void Contact(Bay bay,int tick,ContactPoint contact){
                if(bay!=observed||tick!=contactTick||!bay.brick.Targets.TryGetValue(contact.thisCollider,out var p)||
                   p.Brick.Row!=0)return;
                var other=contact.otherCollider;
                string peer=bay.brick.Targets.TryGetValue(other,out var q)?"half-"+q.Id:other.name;
                events.Add(new{tick,stage="contact",half=p.Id,peer,point=Coordinates(contact.point-bay.origin),
                    impulse=Coordinates(contact.impulse),normal=Coordinates(contact.normal),gap=contact.separation});
            }
            public void AfterPhysics(Bay bay,int tick){
                if(tick==contactTick)events.Add(new{tick,stage="after-physics",pieces=NearFloor(bay)});
            }
            void WritePoint(Vector3 v){writer.Write(v.x);writer.Write(v.y);writer.Write(v.z);}
            public void Save(string directory){
                writer.Flush();File.WriteAllBytes(Path.Combine(directory,"bottom-positions.bin"),buffer.ToArray());
                File.WriteAllText(Path.Combine(directory,"bottom-contacts.json"),Newtonsoft.Json.JsonConvert.SerializeObject(events));
            }
            public void Dispose(){writer.Dispose();buffer.Dispose();}
        }
        [Serializable] sealed class GapHitLog {public List<BallMark> hits;}
        [Serializable] sealed class CutObservation {
            public string mount;
            public int shots,initialExposed,finalExposed,peakExposed,firstExposureTick,maxBottomMoved,bottomPieces;
            public int maxTippedConnected,firstTipTick,splitBricks,firstDirectBackTick;
            public int firstBottomMoveTick,bottomMovedAtFirstTip;
            public int firstFootReleaseTick,firstReleasedBrick=-1,legacyBottomTick,legacyTipTick;
        }
        [Serializable] sealed class FallSample {
            public int landed,bodies,hulls,peakSameStep;
            public int peakLandingStep;
            public double landingPhysicsMs,landingFrameMs;
            public List<double> frameMs=new(),physicsMs=new();
        }
        [Serializable] sealed class CutReport {
            public string geometry,rules,takeSHA;
            public int seed=27,totalInputs,endTick,exposureRays=120;
            public bool sameInputs;
            public int[] profiles=new int[3];
            public List<CutObservation> bays=new();
            public List<FallSample> falls=new();
        }
        bool StartCutWitness(){
            var argv=Environment.GetCommandLineArgs();int at=Array.IndexOf(argv,"--measure-brick-cuts");
            if(at<0)return false;
            cutWitnessActive=true;
            StartCoroutine(GuardCutWitness(argv[at+1],argv[at+2]));return true;
        }
        IEnumerator GuardCutWitness(string output,string file){
            Directory.CreateDirectory(output);
            var run=RunCutWitness(output,file);
            while(true){
                bool next;
                try{next=run.MoveNext();}
                catch(Exception ex){File.WriteAllText(Path.Combine(output,"error.txt"),ex.ToString());Application.Quit(1);yield break;}
                if(!next)break;
                yield return run.Current;
            }
            Application.Quit(0);
        }
        int Exposed(Bay bay){
            int clear=0;
            // A hit on the rear material counts; a ray that leaves the scene does not.
            for(int row=0;row<8;row++)for(int col=0;col<15;col++){
                var local=new Vector3((col-7)*.21f,.13f+row*.225f,-2);
                if(Physics.Raycast(bay.origin+local,Vector3.forward,out var hit,2.85f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)&&
                    bay.back.Targets.ContainsKey(hit.collider))clear++;
            }
            return clear;
        }
        void ObserveCutBay(Bay bay,CutObservation data,bool exposureStep){
            var pieces=bay.brick.Wall.Pieces;
            int bottom=0,renderBottom=0;
            var tippedGroups=new Dictionary<Rigidbody,HashSet<int>>();
            var visibleGroups=new Dictionary<Rigidbody,HashSet<int>>();
            void Add(Dictionary<Rigidbody,HashSet<int>> groups,Specimen.Piece p){
                if(!groups.TryGetValue(p.Group,out var ids))groups.Add(p.Group,ids=new HashSet<int>());
                ids.Add(p.Brick.Id);
            }
            foreach(var p in pieces){
                var t=p.T;var body=p.Group;
                if(p.Brick.Row==0){
                    var rest=bay.brick.transform.TransformPoint(p.Rest);
                    var position=body?body.position+body.rotation*body.transform.InverseTransformPoint(t.position):t.position;
                    if(Vector3.Distance(rest,position)>.10f)bottom++;
                    if(exposureStep&&Vector3.Distance(rest,t.position)>.10f)renderBottom++;
                    var a=p.Brick.Left;var b=p.Brick.Right;
                    if(data.firstFootReleaseTick==0&&a.Foot<=0&&b.Foot<=0&&a.Group&&b.Group&&a.Group!=b.Group){
                        data.firstFootReleaseTick=tick;data.firstReleasedBrick=p.Brick.Id;
                    }
                }else if(body){
                    var up=body.rotation*(Quaternion.Inverse(body.transform.rotation)*t.up);
                    if(Vector3.Dot(up,Vector3.up)<.8660254f)Add(tippedGroups,p);
                    if(exposureStep&&Vector3.Angle(t.up,Vector3.up)>30)Add(visibleGroups,p);
                }
            }
            data.maxBottomMoved=Math.Max(data.maxBottomMoved,bottom);
            if(bottom>0&&data.firstBottomMoveTick==0)data.firstBottomMoveTick=tick;
            // Two halves of a single brick can rotate together. Require distinct
            // original bricks still borne by the same inclined rigid body.
            int tipped=tippedGroups.Values.Select(ids=>ids.Count).DefaultIfEmpty(0).Max();
            if(tipped>=2&&data.firstTipTick==0){data.firstTipTick=tick;data.bottomMovedAtFirstTip=bottom;}
            data.maxTippedConnected=Math.Max(data.maxTippedConnected,tipped);
            if(!exposureStep)return;
            if(renderBottom>0&&data.legacyBottomTick==0)data.legacyBottomTick=tick;
            if(data.legacyTipTick==0&&visibleGroups.Values.Any(ids=>ids.Count>=2))data.legacyTipTick=tick;
            int exposed=Exposed(bay);
            if(exposed>data.initialExposed&&data.firstExposureTick==0)data.firstExposureTick=tick;
            data.peakExposed=Math.Max(data.peakExposed,exposed);data.finalExposed=exposed;
        }
        void AdvanceLayerTrial(){
            if(cutWitnessActive&&(cutReplayReport==null||tick>=cutReplayEnd))return;
            LayerFixedUpdate();
            bottomTrace?.Step(tick);
            if(cutReplayReport!=null){
                for(int i=2;i<=3;i++)ObserveCutBay(layerBays[i],cutReplayReport.bays[i-2],tick%10==0||tick==cutReplayEnd);
            }
        }
        IEnumerator RunCutWitness(string output,string file){
            var args=Environment.GetCommandLineArgs();int cadence=Array.IndexOf(args,"--cut-frame-steps");
            if(cadence>=0){
                int steps=int.Parse(args[cadence+1]);
                if(steps!=1&&steps!=4)throw new InvalidDataException("Expected 1 or 4 physics steps per frame");
                Time.captureDeltaTime=steps*Time.fixedDeltaTime;
            }
            var take=ReadLayerTake(file);PlayTake(take);layerMuted=true;
            yield return null;
            var report=new CutReport{geometry=layerBays[0].brickHash,rules=layerBays[0].brick.Wall.BrickRuleSignature()};
            using(var sha=SHA256.Create())report.takeSHA=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-","");
            var walls=layerBays[0].brick.Wall.Pieces;
            for(int i=0;i<walls.Count;i+=2){
                string name=walls[i].T.GetComponent<MeshFilter>().sharedMesh.name;
                if(name!=walls[i+1].T.GetComponent<MeshFilter>().sharedMesh.name)throw new InvalidDataException("Unpaired cut");
                int ix=SoftMasonryMaterial.HistoricalComparison?0:int.Parse(name.Substring("Paired S cut ".Length));
                report.profiles[ix]++;
            }
            for(int i=2;i<=3;i++)report.bays.Add(new CutObservation{mount=TakeMounts[i],initialExposed=Exposed(layerBays[i]),
                bottomPieces=layerBays[i].brick.Wall.Pieces.Count(p=>p.Brick.Row==0)});
            bottomTrace=new BottomTrace(layerBays[3]);
            cutReplayEnd=take.endTick+175;cutReplayReport=report;
            while(tick<cutReplayEnd)yield return null;
            SaveRecordedCoating(output);
            bottomTrace.Save(output);bottomTrace.Dispose();bottomTrace=null;
            File.WriteAllText(Path.Combine(output,"gap-hits.json"),JsonUtility.ToJson(new GapHitLog{hits=layerBays[3].ballHits}));
            if(cadence>=0)Time.captureDeltaTime=0;
            cutReplayReport=null;
            report.endTick=tick;report.totalInputs=currentTake.shots.Count;
            report.sameInputs=take.shots.Count==report.totalInputs&&take.shots.Select((s,i)=>
                JsonUtility.ToJson(s)==JsonUtility.ToJson(currentTake.shots[i])).All(v=>v);
            // A local ray's round trip through a placed wall can lose a few float ULPs.
            if(!report.sameInputs&&take.shots.Count==report.totalInputs)report.sameInputs=take.shots.Select((s,i)=>{
                var t=currentTake.shots[i];return s.tick==t.tick&&s.number==t.number&&s.mount==t.mount&&s.power==t.power&&
                    Vector3.Distance(t.localOrigin,s.localOrigin)<1e-5f&&Vector3.Distance(t.localDirection,s.localDirection)<1e-6f;
            }).All(v=>v);
            for(int i=2;i<=3;i++){
                var bay=layerBays[i];var o=report.bays[i-2];o.shots=bay.shots;o.splitBricks=bay.brick.Wall.SplitBricks;
                o.firstDirectBackTick=bay.ballHits.FirstOrDefault(h=>h.material=="concrete"&&h.path=="first")?.tick??-1;
            }
            File.WriteAllText(Path.Combine(output,"replay.json"),JsonUtility.ToJson(report,true));
            if(!report.sameInputs)throw new InvalidDataException("Recorded inputs diverged");
            for(int i=2;i<=3;i++){
                layerIndex=i;LayerView();
                ScreenCapture.CaptureScreenshot(Path.Combine(output,TakeMounts[i]+".png"));
                yield return null;yield return null;
            }
            var floorCollider=GameObject.Find("地面").GetComponent<Collider>();
            for(int repetition=-1;repetition<3;repetition++){
                ResetLayers();
                yield return null;yield return null;
                var wall=layerBays[0].brick.Wall;wall.ReleaseTestFragments();
                var probes=new List<BrickFloorWitness>();
                int n=0,hulls=0;
                foreach(var p in wall.Pieces){
                    // Separate the two halves and every row. Each shape starts
                    // level above the same floor, with equal zero initial velocity.
                    var body=p.Group;var bounds=p.BrickLocalBounds;
                    var target=new Vector3(-3.3f+(n%13)*.55f, .70f-bounds.min.y,-6+(n/13)*.36f);
                    body.position+=target-p.T.position;
                    body.linearVelocity=body.angularVelocity=Vector3.zero;
                    var probe=body.gameObject.AddComponent<BrickFloorWitness>();probe.floor=floorCollider;
                    probes.Add(probe);hulls+=p.T.GetComponents<MeshCollider>().Length;n++;
                }
                eye.transform.position=new Vector3(2.5f,5.3f,-13.3f);
                eye.transform.LookAt(new Vector3(0,.30f,-4.7f));eye.orthographicSize=3.2f;
                Physics.SyncTransforms();yield return null;
                var sample=new FallSample{bodies=n,hulls=hulls};
                for(int step=0;step<64;step++){
                    foreach(var probe in probes)probe.step=step;
                    long before=Watch.GetTimestamp();
                    ConcreteContactPhysics.Step(Time.fixedDeltaTime);
                    long after=Watch.GetTimestamp();
                    yield return null;
                    long presented=Watch.GetTimestamp();
                    if(step>=9){
                        sample.physicsMs.Add((after-before)*1000.0/Watch.Frequency);
                        sample.frameMs.Add((presented-before)*1000.0/Watch.Frequency);
                    }
                }
                sample.landed=probes.Count(p=>p.first>=0);
                var burst=probes.Where(p=>p.first>=0).GroupBy(p=>p.first).OrderByDescending(g=>g.Count()).First();
                sample.peakSameStep=burst.Count();sample.peakLandingStep=burst.Key;
                sample.landingPhysicsMs=sample.physicsMs[burst.Key-9];sample.landingFrameMs=sample.frameMs[burst.Key-9];
                if(repetition>=0)report.falls.Add(sample);
            }
            File.WriteAllText(Path.Combine(output,"cut-report.json"),JsonUtility.ToJson(report,true));
            if(report.falls.Any(s=>s.landed!=s.bodies||s.peakSameStep<s.bodies*.80))
                throw new InvalidDataException("Synchronized landing witness incomplete");
        }
    }
}
