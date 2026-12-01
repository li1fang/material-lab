using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool rubblePassed;
        [Serializable] sealed class SupportReading
        {
            public int beat,brickHalf;
            public string plate,surface;
            public float height;
            public Vector3 point;
        }
        [Serializable] sealed class RubbleReceipt
        {
            public bool passed,realPair,samePlate,sideControlPassed;
            public int brick,firstHalf,secondHalf,releaseBeat,restBeat,splitBeat,removedBeat,emptyReleaseBeat;
            public int releaseHits,splitHits,sideControlHits;
            public int releasedGroupParts,leftHits,rightHits;
            public Vector3 brickLeft,brickRight;
            public Vector3 landing,plateAnchor;
            public Vector3 bearingHalfBeforePush,bearingHalfAfterPush;
            public float emptyHeight;
            public SupportReading whole,half,floor;
            public RubblePerf before,after;
            public EdgeRoute[] edges;
        }
        [Serializable] sealed class RubblePerf
        {
            public int frames,steps,peakAwake,workloadHits;
            public bool plateDropped;
            public double firstHitMs,frameP95Ms,frameP99Ms,physicsP95Ms,physicsP99Ms;
        }
        [Serializable] sealed class EdgeRoute
        {
            public string wall,actor,side,contact;
            public bool wentPast;
            public Vector3 start,end;
        }

        IEnumerator VerifyRubble(string path)
        {
            var result=new RubbleReceipt{before=new RubblePerf(),after=new RubblePerf()};
            result.edges=CheckRubbleWallEnds();
            ResetWall();
            AimRubbleProof();
            BeginRubble();
            var test=rubble;
            var unit=test.Unit;
            result.brick=unit.Id;result.firstHalf=unit.Left.Id;result.secondHalf=unit.Right.Id;
            yield return WorkRubbleBrick(test,rate=>result.releaseHits=rate);
            result.releaseBeat=test.Detached;
            result.restBeat=test.Rested;
            result.releasedGroupParts=unit.Left.Group?test.Wall.Pieces.Count(p=>p.Group==unit.Left.Group):0;
            result.leftHits=unit.Left.Hits;result.rightHits=unit.Right.Hits;
            result.brickLeft=unit.Left.T.position;result.brickRight=unit.Right.T.position;
            result.realPair=test.Clear&&unit.Left.Group&&unit.Left.Group==unit.Right.Group&&
                test.Wall.Pieces.Count(p=>p.Group==unit.Left.Group)==2;
            if(result.realPair){
                result.landing=unit.Left.Group.position;result.plateAnchor=test.Frame.position;
                var original=test.Plate;
                var packet=new RubbleGeometry(test);
                packet.Record("rested",tick);
                DropRubblePlate();
                yield return WaitRubble(115,()=>ReadRubbleSupport(out _)!=null);
                yield return WaitRubble(18);
                result.whole=ReadPlate();
                packet.Record("whole-support",tick);
                yield return CaptureRubble(path,"01-whole");
                var strike=unit.Right;
                for(int attempt=0;attempt<5&&unit.Left.Group==unit.Right.Group;attempt++){
                    if(StrikeRubbleHalf(strike,unit.Left,21))result.splitHits++;
                    yield return WaitRubble(8);
                }
                result.splitBeat=tick;
                yield return WaitRubble(24);
                yield return WaitRubble(105,()=>unit.Left.Group!=unit.Right.Group&&ReadRubbleSupport(out _)!=null);
                if(unit.Left.Group!=unit.Right.Group)result.half=ReadPlate();
                packet.Record("half-support",tick);
                var bearing=ReadRubbleSupport(out _);
                if(bearing!=null)result.bearingHalfBeforePush=bearing.T.position;
                yield return CaptureRubble(path,"02-half");
                for(int attempt=0;attempt<8&&test.Plate.position.y>.10f;attempt++){
                    var carried=ReadRubbleSupport(out _);
                    if(carried!=null){
                        if(result.removedBeat==0)result.removedBeat=tick;
                        PushRubblePiece(carried,false);
                    }
                    yield return WaitRubble(14);
                }
                yield return WaitRubble(120,()=>test.Plate.position.y<.10f&&Mathf.Abs(test.Plate.linearVelocity.y)<.05f);
                result.floor=ReadPlate();
                packet.Record("removed",tick);
                packet.Write(path);
                if(bearing!=null)result.bearingHalfAfterPush=bearing.T.position;
                result.samePlate=original==test.Plate;
                yield return CaptureRubble(path,"03-floor");
            }

            ResetWall();
            BeginRubble();
            test=rubble;
            yield return WorkRubbleBrick(test,rate=>result.sideControlHits=rate);
            if(test.Clear){
                // Redo the same release and move the still-clamped plate to the
                // clear side of that brick for the empty-seat control.
                test.Frame.position+=Vector3.right*.76f;
                Physics.SyncTransforms();
                DropRubblePlate();
                result.emptyReleaseBeat=tick;
                bool touched=false;
                for(int i=0;i<75;i++){
                    yield return new WaitForFixedUpdate();
                    touched|=ReadRubbleSupport(out _)!=null;
                }
                result.emptyHeight=test.Plate.position.y;
                result.sideControlPassed=!touched&&result.emptyHeight<.075f;
            }
            yield return MeasureRubble(false,result.before);
            yield return MeasureRubble(true,result.after);
            result.passed=result.realPair&&result.samePlate&&result.sideControlPassed&&result.whole!=null&&result.half!=null&&result.floor!=null&&
                result.whole.brickHalf>=0&&result.half.brickHalf>=0&&result.floor.surface=="地面"&&
                result.whole.height>.11f&&result.half.height>.11f&&result.half.height-result.floor.height>.08f&&
                result.restBeat>=result.releaseBeat&&result.restBeat<result.whole.beat&&result.whole.beat<result.splitBeat&&
                result.removedBeat>=result.half.beat&&result.removedBeat<result.floor.beat&&result.before.frames>25&&result.after.frames>25&&
                result.before.workloadHits>0&&result.before.workloadHits==result.after.workloadHits&&result.after.plateDropped;
            rubblePassed=result.passed;
            File.WriteAllText(Path.Combine(path,"rubble-support.json"),JsonUtility.ToJson(result,true));
            UnityEngine.Debug.Log("TESTGROUND_RUBBLE "+result.passed);
            ResetWall();
        }

        void AimRubbleProof()
        {
            var point=new Vector3(11.6f,3.1f,11.7f);
            eye.transform.SetPositionAndRotation(point,Quaternion.LookRotation(new Vector3(9f,.24f,9.3f)-point));
        }

        IEnumerator WorkRubbleBrick(RubbleTrial test,Action<int> counts)
        {
            var piece=test.Unit.Right;
            int hits=0;
            var direction=new Vector3(.15f,0,1).normalized;
            for(int i=0;i<7&&!piece.Group;i++){
                if(ProofTap(piece,direction,2,true))hits++;
                yield return WaitRubble(9);
            }
            counts(hits);
            yield return WaitRubble(22,()=>test.Clear);
            for(int i=0;i<3&&!test.Clear&&piece.Group&&test.Unit.Left.Group==piece.Group;i++){
                PushRubblePiece(piece,true);
                yield return WaitRubble(90,()=>test.Clear);
            }
        }

        bool ProofTap(Specimen.Piece piece,Vector3 direction,int strength,bool whole=false)
        {
            Physics.SyncTransforms();
            var bounds=piece.Hull.bounds;
            var side=Vector3.Cross(Vector3.up,direction).normalized*
                Mathf.Min(.037f,Mathf.Max(bounds.extents.x,bounds.extents.z)*.4f);
            foreach(var offset in new[]{Vector3.zero,side,-side,Vector3.down*.037f,Vector3.up*.037f}){
                var origin=bounds.center+offset-direction*.62f;
                if(Physics.Raycast(origin,direction,out var hit,.85f,~(1<<2),QueryTriggerInteraction.Ignore)&&
                    TryPiece(hit.collider,out var actual)&&(actual==piece||whole&&actual.Brick==piece.Brick))
                    return ToyTap(hit.collider,hit.point,direction,strength);
            }
            return false;
        }

        bool StrikeRubbleHalf(Specimen.Piece piece,Specimen.Piece peer,int strength)
        {
            var edge=Vector3.ProjectOnPlane(piece.Hull.bounds.center-peer.Hull.bounds.center,Vector3.up).normalized;
            var cross=Vector3.Cross(Vector3.up,edge);
            return ProofTap(piece,(cross+edge*.30f).normalized,strength)||ProofTap(piece,(-cross+edge*.30f).normalized,strength)||
                ProofTap(piece,Vector3.forward,strength)||ProofTap(piece,Vector3.back,strength);
        }

        SupportReading ReadPlate()
        {
            var support=ReadRubbleSupport(out var point);
            float y=rubble.Plate.position.y;
            return new SupportReading{beat=tick,plate=rubble.Plate.name,brickHalf=support?.Id??-1,
                height=y,point=point,surface=support!=null?"S":y<.075f?"地面":"未落稳"};
        }

        static IEnumerator WaitRubble(int max,Func<bool> condition=null)
        {
            for(int i=0;i<max&&(condition==null||!condition());i++)yield return new WaitForFixedUpdate();
        }

        IEnumerator CaptureRubble(string path,string name)
        {
            var focus=rubble.Plate.position;
            var from=focus+new Vector3(1.7f,1.32f,1.9f);
            eye.transform.SetPositionAndRotation(from,Quaternion.LookRotation(focus-from));
            yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(path,name+".jpg"),image.EncodeToJPG(91));
            Destroy(image);
        }

        IEnumerator MeasureRubble(bool enabled,RubblePerf result)
        {
            ResetWall();
            AimRubbleProof();
            if(enabled)BeginRubble();
            var piece=(enabled?rubble.Unit:RubbleEdge(SoftWall())).Right;
            var frames=new List<double>(168);
            var steps=new List<double>(140);
            var previous=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            int priorFrame=Time.frameCount;
            long priorFrameStamp=Stopwatch.GetTimestamp();
            try{
                for(int i=0;i<145;i++){
                    yield return new WaitForFixedUpdate();
                    if(Time.frameCount!=priorFrame){
                        long frameStamp=Stopwatch.GetTimestamp();
                        if(i>=15)frames.Add((frameStamp-priorFrameStamp)*1000.0/Stopwatch.Frequency);
                        priorFrameStamp=frameStamp;
                        priorFrame=Time.frameCount;
                    }
                    if(i>=22&&i<=82&&(i-22)%9==0&&!piece.Group){
                        long t=Stopwatch.GetTimestamp();
                        if(ProofTap(piece,new Vector3(.15f,0,1).normalized,2,true)){
                            if(result.workloadHits++==0)result.firstHitMs=Elapsed(t);
                        }
                    }
                    if(i==58&&piece.Group&&piece.Group==piece.Brick.Left.Group)PushRubblePiece(piece,true);
                    if(enabled&&rubble.Clear)DropRubblePlate();
                    long start=Stopwatch.GetTimestamp();
                    ConcreteContactPhysics.Step(Time.fixedDeltaTime);
                    if(i<15)continue;
                    steps.Add(Elapsed(start));
                    if(i%8==0)result.peakAwake=Math.Max(result.peakAwake,
                        field.GetComponentsInChildren<Rigidbody>().Count(b=>!b.isKinematic&&!b.IsSleeping()));
                }
            }finally{Physics.simulationMode=previous;}
            result.plateDropped=enabled&&rubble.Dropped>=0;
            result.frames=frames.Count;result.steps=steps.Count;
            result.frameP95Ms=Percentile(frames,.95);result.frameP99Ms=Percentile(frames,.99);
            result.physicsP95Ms=Percentile(steps,.95);result.physicsP99Ms=Percentile(steps,.99);
        }

        IEnumerator VerifyRubbleTiming(string directory,bool enabled)
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            yield return null;
            var result=new RubblePerf();
            yield return MeasureRubble(enabled,result);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"rubble-performance.json"),JsonUtility.ToJson(result,true));
            Application.Quit(result.workloadHits>0&&result.frames>25&&result.steps==130&&result.plateDropped==enabled?0:1);
        }

        static double Elapsed(long stamp)=>(Stopwatch.GetTimestamp()-stamp)*1000.0/Stopwatch.Frequency;
        static double Percentile(List<double> values,double p)
        {
            if(values.Count==0)return 0;
            values.Sort();
            return values[Mathf.Clamp((int)Math.Ceiling(p*values.Count)-1,0,values.Count-1)];
        }

        EdgeRoute[] CheckRubbleWallEnds()
        {
            var routes=new List<EdgeRoute>();
            foreach(var entry in collection.Entries.Where(e=>e.Id=="H"||e.Id=="S")){
                var edge=entry.Root.position;
                foreach(int sign in new[]{-1,1}){
                    string side=sign<0?"left":"right";
                    float x=edge.x+sign*2.50f;
                    var start=new Vector3(x,0,edge.z-2.25f);
                    walker.Capsule.gameObject.SetActive(true);
                    walker.Warp(start);
                    walker.Input(Vector2.up,false);
                    for(int i=0;i<31;i++)walker.Advance(GroundWalker.Step,ray=>ray.GetPoint(20),(ray,strength,tool)=>{});
                    routes.Add(new EdgeRoute{wall=entry.Id,actor="walker",side=side,start=start,end=walker.Foot,
                        wentPast=walker.Foot.z>edge.z+.40f});
                    walker.Capsule.gameObject.SetActive(false);
                    vehicle.ResetAt(start,0);
                    vehicle.Input(1,0,start+Vector3.forward*12,false,false);
                    for(int i=0;i<31;i++){
                        vehicle.Fixed(GroundWalker.Step,_=>false);
                        if(vehicle.Position.z>edge.z+1.10f)break;
                    }
                    routes.Add(new EdgeRoute{wall=entry.Id,actor="T-34",side=side,start=start,end=vehicle.Position,
                        contact=vehicle.LastBlock,wentPast=vehicle.Position.z>edge.z+1.05f});
                }
            }
            vehicle.Reset();
            return routes.ToArray();
        }
    }
}
