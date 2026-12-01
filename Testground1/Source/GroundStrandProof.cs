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
        [Serializable] sealed class RebarMeshCheck
        {
            public bool passed, persisted, reversed, localBreak, stillHeld, bentPathPickable;
            public int bar=-1, movedCrossings, movedOtherBars, hitsUntilBreak, breaksOnFinalHit, liveNeighbours, pinnedKnots;
            public float hitDisplacementM, neighbourDisplacementM, pauseDriftM, reverseDisplacementM, pinDriftM;
        }

        bool strandBendingPassed;
        bool rebarSupportsPassed;

        [Serializable] sealed class SteelContinuityCheck
        {
            public bool passed, firstFoldBeforeCut, rightAlsoFolded, leftStayedDown, reachedFloor, clampedCascade;
            public bool leftCleared,rightCleared;
            public int firstFold=-1, firstCut=-1, nearFloor=-1, cutsWhileDriving, clampedCuts, clampedMaxPerStep;
            public float leftDropM,rightDropM,leftRecoveryM,clampedSlipM,truckTravelM,maxRodOverrunM,leftRearClearanceM,rightRearClearanceM;
            public string leftLastBlock,rightLastBlock;
        }

        IEnumerator VerifyRebarSupports(string path)
        {
            ResetWall();
            var fence=collection.Fence;
            var check=new SteelContinuityCheck();
            var origin=fence.Root.position;
            var baseline=fence.ReadRebarNodes();
            float Top(float side){
                var current=fence.ReadRebarNodes();
                return current.Where((node,i)=>baseline[i].rest.y>1.54f&&
                    (baseline[i].rest.x-origin.x)*side>.72f).Average(node=>node.position.y);
            }
            int original=fence.LiveRodCount;
            float leftInitial=Top(-1),rightInitial=Top(1);
            float beforeRight=0;
            for(int lane=0;lane<2;lane++){
                float side=lane==0?-1:1;
                var start=origin+new Vector3(side*1.0f,0,-3.25f);
                vehicle.ResetAt(start,0);vehicle.Driving=true;
                Physics.SyncTransforms();
                float rearClearance=float.NegativeInfinity;
                float lastContactRear=float.NegativeInfinity;
                bool contacted=false;
                for(int step=0;step<680;step++){
                    vehicle.Input(.24f,0,origin+Vector3.up,false,false);
                    vehicle.Fixed(Time.fixedDeltaTime,_=>false);
                    Physics.SyncTransforms();
                    float trailing=vehicle.RearRunningGearZ();
                    if(vehicle.TouchingAssembly(fence.Root)){contacted=true;lastContactRear=trailing;}
                    if(lane==0){
                        var current=fence.ReadRebarNodes();
                        float top=Top(-1);
                        if(check.firstFold<0&&leftInitial-top>.14f)check.firstFold=step;
                        if(check.firstCut<0&&fence.LiveRodCount<original)check.firstCut=step;
                        if(check.nearFloor<0&&current.Where((node,i)=>baseline[i].rest.y>.45f&&
                            baseline[i].rest.x<origin.x-.65f).Any(node=>node.position.y<.085f))check.nearFloor=step;
                    }
                    if(step%3==0)yield return new WaitForFixedUpdate();
                    if(step%3==0){
                        check.maxRodOverrunM=Mathf.Max(check.maxRodOverrunM,fence.LongestRodOverrun());
                        float steelEnd=fence.Root.GetComponentsInChildren<Collider>()
                            .Where(collider=>collider.enabled&&!collider.attachedRigidbody&&
                                Mathf.Abs(collider.bounds.center.x-start.x)<=1.3f+collider.bounds.extents.x)
                            .Select(collider=>collider.bounds.max.z).DefaultIfEmpty(origin.z).Max();
                        // Loose pieces can be sent further down the course. Any
                        // piece still touching the body or carrying either track
                        // keeps this traversal open until the rear pulls clear.
                        rearClearance=contacted?trailing-Mathf.Max(steelEnd,lastContactRear):float.NegativeInfinity;
                        if(rearClearance>.10f)break;
                    }
                }
                FlushPush();
                Debug.Log($"TESTGROUND_E_TRAVERSE side={side} rear={rearClearance:F3} "+
                    $"blocker={vehicle.LastBlock} contact={vehicle.LastBlockPoint:F3} top={vehicle.LastBlockTop:F3}");
                if(lane==0){
                    check.leftRearClearanceM=rearClearance;check.leftCleared=rearClearance>.10f;
                    check.leftLastBlock=vehicle.LastBlock;
                    beforeRight=Top(-1);
                    check.leftDropM=leftInitial-beforeRight;
                    check.truckTravelM=vehicle.Position.z-start.z;
                    CaptureViews(path,"steel-fence-left",origin+new Vector3(-.9f,.54f,.5f));
                }else{
                    check.rightRearClearanceM=rearClearance;check.rightCleared=rearClearance>.10f;
                    check.rightLastBlock=vehicle.LastBlock;
                }
            }
            check.rightDropM=rightInitial-Top(1);
            check.leftRecoveryM=Top(-1)-beforeRight;
            check.cutsWhileDriving=original-fence.LiveRodCount;
            check.firstFoldBeforeCut=check.firstFold>=0&&(check.firstCut<0||check.firstFold<check.firstCut);
            check.reachedFloor=check.nearFloor>=0;
            check.rightAlsoFolded=check.rightDropM>.18f;
            check.leftStayedDown=check.leftRecoveryM<.055f;
            CaptureViews(path,"steel-fence-both",origin+Vector3.up*.6f);

            ResetWall();
            vehicle.Reset();
            fence=collection.Fence;
            origin=fence.Root.position;
            var paint=Paint("948C80");
            // The same fence bars pass through both blocks. Each block's actual
            // transform carries the knots covered by that block.
            var lower=Shape(PrimitiveType.Cube,origin+Vector3.up*.185f,new Vector3(3.55f,.37f,.28f),paint,true,field);
            var upper=Shape(PrimitiveType.Cube,origin+Vector3.up*1.20f,new Vector3(3.55f,1.39f,.28f),paint,true,field);
            fence.ClampRebar(lower.transform,new Bounds(Vector3.up*.185f,new Vector3(3.56f,.37f,.29f)));
            fence.ClampRebar(upper.transform,new Bounds(Vector3.up*1.20f,new Vector3(3.56f,1.39f,.29f)));
            int starting=fence.LiveRodCount;
            for(int step=1;step<=12&&check.clampedMaxPerStep<2;step++){
                var sight=origin+new Vector3(0,.44f,-.40f);
                if(!fence.TryPickStrand(sight,Vector3.forward,.025f,1.2f,out var contact))break;
                int live=fence.LiveRodCount;
                upper.transform.position+=Vector3.forward*.028f;
                fence.StrikeStrand(contact,Vector3.forward,2);
                Physics.SyncTransforms();
                check.clampedSlipM=step*.028f;
                check.clampedMaxPerStep=Mathf.Max(check.clampedMaxPerStep,live-fence.LiveRodCount);
                check.maxRodOverrunM=Mathf.Max(check.maxRodOverrunM,fence.LongestRodOverrun());
            }
            check.clampedCuts=starting-fence.LiveRodCount;
            check.clampedCascade=check.clampedMaxPerStep>=2;
            CaptureViews(path,"steel-clamped-slip",origin+Vector3.up*.49f);
            check.passed=check.firstFoldBeforeCut&&check.rightAlsoFolded&&check.leftStayedDown&&check.reachedFloor&&
                check.cutsWhileDriving>0&&check.clampedCascade&&check.leftCleared&&check.rightCleared&&check.maxRodOverrunM<.001f;
            rebarSupportsPassed=check.passed;
            File.WriteAllText(Path.Combine(path,"steel-supports.json"),JsonUtility.ToJson(check,true));
            ResetWall();
            Destroy(paint);
        }

        IEnumerator VerifyStrandBending(string path)
        {
            ResetWall();
            var bare=FindBendTarget(steel,Vector3.left*4.5f+Vector3.up*.9f,out var bareDirection);
            Specimen.StrandHit revealed=default;
            Vector3 wallDirection=default;
            var window=new Vector3(-.57f,1.07f,0);
            for(int pass=0;pass<4&&revealed.Piece==null;pass++){
                // Peel a contiguous patch with real wall hit queries, preserving
                // the intact backing outside the shot pattern.
                for(int y=-1;y<=1;y++)
                for(int x=-1;x<=1;x++){
                    var at=window+new Vector3(x*.16f,y*.16f,pass==3?.9f:-.9f);
                    var direction=pass==3?Vector3.back:Vector3.forward;
                    if(Physics.SphereCast(at,.037f,direction,out var impact,1.1f,~(1<<2),QueryTriggerInteraction.Ignore))
                        wallRuntime.TryImpact(impact,direction,pass==0?2:5);
                }
                if(pass==0)continue;
                revealed=FindBendTarget(wall,window,out wallDirection,minimumNeighbours:5);
                Debug.Log($"TESTGROUND_REBAR_REVEAL pass={pass} exposed={wall.ReadExposedRebar().Length} aim={revealed.Piece!=null}");
            }
            if(revealed.Piece==null)revealed=FindBendTarget(wall,window,out wallDirection,minimumNeighbours:2);
            var nakedResult=new RebarMeshCheck();
            var wallResult=new RebarMeshCheck();
            var hanging=wall.Pieces.Where(piece=>wall.SteelHeld(piece)&&
                (piece.T.position-window).sqrMagnitude<.43f).ToDictionary(piece=>piece,piece=>piece.T.position.y);
            yield return ReadBendSequence(bare,bareDirection,nakedResult,path,"bare");
            yield return ReadBendSequence(revealed,wallDirection,wallResult,path,"reinforced");
            float wallRodOverrun=wall.LongestRodOverrun();
            var falling=new SteelReleaseCheck{initiallyHanging=hanging.Count};
            for(int step=0;step<16&&!hanging.Keys.Any(piece=>piece.Group);step++){
                var exposed=wall.NearbyStrands(window,.82f).ToArray();
                if(exposed.Length==0)break;
                var candidate=exposed.OrderByDescending(rod=>hanging.Keys.Count(piece=>wall.Strands(piece)
                    .Any(bar=>bar.BarId==rod.BarId&&bar.Remaining>0))).ThenBy(rod=>rod.Distance).First();
                int before=wall.LiveRodCount;
                wall.StrikeStrand(candidate,Vector3.forward,34);
                Physics.SyncTransforms();
                wallRodOverrun=Mathf.Max(wallRodOverrun,wall.LongestRodOverrun());
                falling.additionalHits++;
                falling.maxCuts=Mathf.Max(falling.maxCuts,before-wall.LiveRodCount);
                yield return new WaitForFixedUpdate();
            }
            for(int step=0;step<20;step++)yield return new WaitForFixedUpdate();
            foreach(var (piece,height) in hanging)
                if(piece.Group&&height-piece.T.position.y>falling.dropM){falling.piece=piece.Id;falling.dropM=height-piece.T.position.y;}
            falling.passed=falling.dropM>.06f;
            if(falling.passed)CaptureViews(path,"steel-wall-release",window);
            wallRodOverrun=Mathf.Max(wallRodOverrun,wall.LongestRodOverrun());
            strandBendingPassed=nakedResult.passed&&wallResult.passed&&falling.passed&&wallRodOverrun<.001f;
            File.WriteAllText(Path.Combine(path,"strand-bending.json"),
                "{\"bare\":"+JsonUtility.ToJson(nakedResult)+",\"reinforced\":"+JsonUtility.ToJson(wallResult)+
                ",\"release\":"+JsonUtility.ToJson(falling)+",\"maxWallRodOverrunM\":"+
                wallRodOverrun.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"}");
            ResetWall();
        }

        [Serializable] sealed class SteelReleaseCheck
        {
            public bool passed;
            public int initiallyHanging,additionalHits,maxCuts,piece=-1;
            public float dropM;
        }

        static Specimen.StrandHit FindBendTarget(Specimen specimen,Vector3 centre,out Vector3 direction,int minimumNeighbours=1)
        {
            var neighbours=specimen.ReadExposedRebar();
            foreach(var candidate in specimen.NearbyStrands(centre,.75f)
                .OrderByDescending(hit=>neighbours.Count(bar=>(bar.centre-hit.Point).sqrMagnitude<.12f))
                .ThenBy(hit=>hit.Distance)){
                if(candidate.Piece.Group)continue;
                var rod=specimen.Strands(candidate.Piece).Single(bar=>bar.BarId==candidate.BarId);
                if(neighbours.Count(bar=>(bar.centre-rod.World).sqrMagnitude<.12f)<minimumNeighbours)continue;
                var axis=(rod.WorldB-rod.WorldA).normalized;
                foreach(var side in new[]{Vector3.forward,Vector3.back,Vector3.right,Vector3.left,Vector3.up,Vector3.down}){
                    if(Mathf.Abs(Vector3.Dot(axis,side))>.18f)continue;
                    var origin=candidate.Segment.position-side*.36f;
                    bool hasSolid=Physics.SphereCast(origin,.008f,side,out var solid,.42f,~(1<<2),QueryTriggerInteraction.Ignore);
                    float limit=hasSolid?solid.distance:.42f;
                    if(!specimen.TryPickStrand(origin,side,.008f,limit,out var hit)||hit.BarId!=rod.BarId)continue;
                    direction=side;
                    return hit;
                }
            }
            direction=default;
            return default;
        }

        IEnumerator ReadBendSequence(Specimen.StrandHit hit,Vector3 direction,RebarMeshCheck check,string path,string name)
        {
            if(hit.Piece==null)yield break;
            var specimen=hit.Piece.Owner;
            check.bar=hit.BarId;
            Specimen.StrandState Read()=>specimen.Strands(hit.Piece).Single(bar=>bar.BarId==hit.BarId);
            void Apply(Vector3 impulse,int power){
                var bar=Read();
                specimen.StrikeStrand(new Specimen.StrandHit(hit.BarId,hit.FaceId,hit.Piece,hit.Segment,bar.World,0),impulse,power);
            }
            int medium=specimen.MaterialFill==Specimen.Fill.Steel?6:2;
            var initial=Read();
            var before=specimen.ReadRebarNodes();
            var oldBars=specimen.ReadExposedRebar().ToDictionary(bar=>bar.id,bar=>bar.centre);
            int live=specimen.LiveRodCount;
            Apply(direction,medium);
            var bent=Read();
            check.hitDisplacementM=Vector3.Dot(bent.World-initial.World,direction);
            var displaced=specimen.ReadRebarNodes();
            var crossings=displaced.Select((node,i)=>(node,i))
                .Where(item=>item.node.crossing&&!item.node.pinned&&
                    Vector3.Dot(item.node.position-before[item.i].position,direction)>.0015f)
                .Select(item=>item.i).ToArray();
            check.movedCrossings=crossings.Length;
            var movedBars=specimen.ReadExposedRebar().Where(bar=>bar.id!=hit.BarId&&oldBars.ContainsKey(bar.id))
                .Select(bar=>Vector3.Dot(bar.centre-oldBars[bar.id],direction)).ToArray();
            check.movedOtherBars=movedBars.Count(move=>move>.0015f);
            check.neighbourDisplacementM=movedBars.Length==0?0:movedBars.Max();
            check.pinnedKnots=before.Count(node=>node.pinned);
            check.pinDriftM=before.Select((node,i)=>node.pinned?Vector3.Distance(node.position,displaced[i].position):0).Max();
            check.bentPathPickable=specimen.NearbyStrands(bent.World,.002f).Any(contact=>contact.BarId==hit.BarId);
            bool mediumHeld=specimen.LiveRodCount==live;
            CaptureViews(path,name+"-mesh-bent",bent.World);
            for(int i=0;i<15;i++)yield return new WaitForFixedUpdate();
            var paused=specimen.ReadRebarNodes();
            check.pauseDriftM=Vector3.Distance(Read().World,bent.World);
            foreach(int i in crossings)check.pauseDriftM=Mathf.Max(check.pauseDriftM,Vector3.Distance(paused[i].position,displaced[i].position));
            check.persisted=check.pauseDriftM<.0002f;
            // The short exposed section needs a smaller correcting stroke than
            // the free-standing sheet, which has much more travel available.
            Apply(-direction,specimen.MaterialFill==Specimen.Fill.Steel?medium:1);
            float signedReturn=Vector3.Dot(Read().World-initial.World,direction);
            check.reverseDisplacementM=Mathf.Abs(signedReturn);
            Debug.Log($"TESTGROUND_REBAR_RETURN fixture={name} bent={check.hitDisplacementM:F5} return={signedReturn:F5}");
            check.reversed=check.reverseDisplacementM<check.hitDisplacementM*.8f&&specimen.LiveRodCount==live;
            for(int i=0;i<14&&specimen.LiveRodCount==live;i++){
                Apply(direction,34);
                check.hitsUntilBreak++;
            }
            check.breaksOnFinalHit=live-specimen.LiveRodCount;
            check.localBreak=check.breaksOnFinalHit>0&&check.breaksOnFinalHit<live;
            check.liveNeighbours=specimen.ReadExposedRebar().Count(bar=>bar.id!=hit.BarId&&
                (bar.centre-initial.World).sqrMagnitude<.36f);
            check.stillHeld=specimen.LiveRodCount>0&&specimen.ReadRebarNodes().Any(node=>node.pinned);
            if(check.localBreak)CaptureViews(path,name+"-mesh-cut",initial.World);
            check.passed=mediumHeld&&check.hitDisplacementM>.005f&&check.bentPathPickable&&
                check.movedCrossings>=2&&check.movedOtherBars>=2&&check.pinDriftM<.0002f&&
                check.persisted&&check.reversed&&check.localBreak&&check.stillHeld;
        }

        [Serializable] sealed class HoldTrace
        {
            public int piece, face, broken, retained, start, paused=-1, released=-1, moved=-1, shot, releaseShot;
            public Vector3 heldPosition, finalPosition;
            public float drift, travel, drop, angle, seamDistance, originDistance;
            public int retainedBreakTick=-1, retainedBreakShot;
            public StateFrame holdFrame, moveFrame;
        }
        [Serializable] sealed class StateFrame
        {
            public int tick;
            public bool free, steelHeld;
            public Vector3 position;
            public Quaternion rotation;
            public float brokenRemaining=-1, retainedRemaining=-1;
            public Vector3 brokenWorld,retainedWorld;
        }
        StateFrame ReadState(Specimen.Piece p,HoldTrace h,int now)
        {
            var state=new StateFrame{tick=now,free=p.Group,steelHeld=wall.SteelHeld(p),position=p.T.position,rotation=p.T.rotation};
            foreach(var b in wall.Strands(p)){
                if(b.FaceId!=h.face)continue;
                if(b.BarId==h.broken){state.brokenRemaining=b.Remaining;state.brokenWorld=b.World;}
                if(b.BarId==h.retained){state.retainedRemaining=b.Remaining;state.retainedWorld=b.World;}
            }
            return state;
        }
        [Serializable] sealed class BarReading
        {
            public int face, bar, other;
            public float remaining;
        }
        [Serializable] sealed class TouchReading
        {
            public Contact contact;
            public bool free, steelHeld;
            public Vector3 position;
            public List<BarReading> bars=new();
        }
        [Serializable] sealed class StrandRun
        {
            public int frames;
            public List<StateFrame> snapshots=new();
            public double meanFrameMilliseconds;
            public List<TouchReading> touches=new();
        }
        [Serializable] sealed class StrandReport
        {
            public List<HoldTrace> observedHolds=new();
            public bool passed;
            public string error;
            public float secondsPerTick;
            public HoldTrace witness;
            public StrandRun run=new();
        }
        bool strandPassed;
        IEnumerator VerifyStrands(string path)
        {
            var input=LoadStrandProofShots();
            var result=new StrandReport{secondsPerTick=Time.fixedDeltaTime};
            int lastTick=input.Length==0?0:input.Max(s=>s.tick);
            int pause=Mathf.CeilToInt(.5f/Time.fixedDeltaTime);
            record.Clear();record.AddRange(input);
            File.WriteAllLines(Path.Combine(path,"strand-shots.jsonl"),input.Select(s=>JsonUtility.ToJson(s)));
            var run=result.run;
            Replay();
            var active=new List<HoldTrace>();
            var pieces=wall.Pieces.ToDictionary(p=>p.Id);
            int read=0, latestShot=0, previousFrame=Time.frameCount;
            double frameTotal=0; var frameClock=System.Diagnostics.Stopwatch.StartNew();
            while(tick-replayTick<lastTick+180 && input.Length>0){
                yield return new WaitForFixedUpdate();
                int now=tick-replayTick;
                if(Time.frameCount!=previousFrame){
                    previousFrame=Time.frameCount;
                    frameTotal+=frameClock.Elapsed.TotalMilliseconds; frameClock.Restart();
                    run.frames++;
                }
                bool wallChanged=false;
                while(read<contacts.Count){
                    var c=contacts[read++];
                    latestShot=c.shot;
                    var row=new TouchReading{contact=c};
                    run.touches.Add(row);
                    if(c.target!=wall.Root.name)continue;
                    wallChanged=true;
                    var p=pieces[c.piece];
                    row.free=p.Group;row.steelHeld=wall.SteelHeld(p);row.position=p.T.position;
                    foreach(var b in wall.Strands(p))row.bars.Add(new BarReading{face=b.FaceId,bar=b.BarId,other=b.OtherId,remaining=b.Remaining});
                }
                if(result.witness!=null)continue;
                for(int i=active.Count-1;i>=0;i--){
                    var h=active[i];
                    var p=pieces[h.piece];
                    var state=ReadState(p,h,now);
                    if(h.paused<0){
                        h.drift=Mathf.Max(h.drift,Vector3.Distance(h.heldPosition,state.position));
                        if(state.free || !state.steelHeld || state.retainedRemaining<=0 || h.drift>.005f ||
                            latestShot!=h.shot || input.Any(s=>s.tick>h.start && s.tick<=now)){
                            active.RemoveAt(i);continue;
                        }
                        if(now-h.start>=pause){
                            h.paused=now;h.holdFrame=state;result.observedHolds.Add(h);
                            CaptureViews(path,$"hold-{h.piece}-{h.paused}",h.heldPosition);
                        }
                        continue;
                    }
                    if(state.retainedRemaining==0 && h.retainedBreakTick<0){
                        // Attribute only a unique actual toy contact on this tick to the changing face.
                        var hits=contacts.Where(c=>c.tick==now && c.target==wall.Root.name).ToArray();
                        if(hits.Length!=1){active.RemoveAt(i);continue;}
                        var first=Array.Find(input,s=>s.number==h.shot);
                        var last=Array.Find(input,s=>s.number==hits[0].shot);
                        h.angle=Vector3.Angle(first.direction,last.direction);
                        h.originDistance=Vector3.Distance(first.origin,last.origin);
                        if(last.tick<=h.paused || h.originDistance<.001f || h.angle<=10f){active.RemoveAt(i);continue;}
                        h.retainedBreakTick=now;h.retainedBreakShot=last.number;
                    }
                    if(!state.free)continue;
                    if(h.retainedBreakTick<0 || state.retainedRemaining!=0){active.RemoveAt(i);continue;}
                    if(h.released<0){h.released=now;h.releaseShot=latestShot;}
                    h.travel=Vector3.Distance(h.heldPosition,state.position);
                    h.drop=h.heldPosition.y-state.position.y;
                    if(h.travel<.12f||h.drop<.14f)continue;
                    h.moved=now;h.finalPosition=state.position;h.moveFrame=state;
                    result.witness=h;run.snapshots.Add(h.holdFrame);run.snapshots.Add(state);
                    CaptureViews(path,$"strand-released-{now}",h.heldPosition);
                    break;
                }
                if(!wallChanged || result.witness!=null)continue;
                foreach(var p in wall.Pieces.Where(wall.SteelHeld)){
                    foreach(var face in wall.Strands(p).GroupBy(b=>b.FaceId)){
                        var dead=face.Where(b=>b.Remaining<=0).ToArray();
                        if(dead.Length==0)continue;
                        foreach(var live in face.Where(b=>b.Remaining>0)){
                            if(active.Any(h=>h.piece==p.Id && h.face==face.Key && h.retained==live.BarId))continue;
                            var broken=dead.OrderByDescending(b=>Vector3.Distance(live.Seam,b.Seam)).First();
                            float distance=Vector3.Distance(live.Seam,broken.Seam);
                            if(distance<.001f)continue;
                            active.Add(new HoldTrace{piece=p.Id,face=face.Key,broken=broken.BarId,retained=live.BarId,
                                start=now,shot=latestShot,heldPosition=p.T.position,seamDistance=distance});
                        }
                    }
                }
            }
            run.meanFrameMilliseconds=frameTotal/Math.Max(1,run.frames);
            bool complete=input.Length>0&&run.touches.Select(t=>t.contact.shot).OrderBy(n=>n)
                .SequenceEqual(input.Select(s=>s.number).OrderBy(n=>n));
            bool startsOnWall=run.touches.FirstOrDefault()?.contact.piece>=0;
            result.passed=complete&&startsOnWall&&result.witness!=null&&run.snapshots.Count==2;
            result.error=!complete?"Missing or duplicate playback contacts":result.witness==null?"No qualifying continuous hold and release observed":null;
            if(!startsOnWall)result.error="The first shot missed the wall";
            strandPassed=result.passed;
            File.WriteAllText(Path.Combine(path,"strand-verified.json"),JsonUtility.ToJson(result,true));
        }
        void CaptureViews(string path,string name,Vector3 position)
        {
            StrandFrame(path,name+"-front",position,false);
            StrandFrame(path,name+"-rear",position,true);
        }
        void StrandFrame(string path,string name,Vector3 aim,bool rear)
        {
            var t=eye.transform;
            var pos=t.position;var rot=t.rotation;
            var oldTarget=eye.targetTexture;var oldActive=RenderTexture.active;
            var target=RenderTexture.GetTemporary(1280,720,24);
            var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
            try{
                t.position=aim+new Vector3(.18f,.12f,rear?1.3f:-1.3f);t.LookAt(aim);
                eye.targetTexture=target;eye.Render();RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();
                File.WriteAllBytes(Path.Combine(path,name+".jpg"),image.EncodeToJPG(90));
            }finally{
                eye.targetTexture=oldTarget;RenderTexture.active=oldActive;
                t.SetPositionAndRotation(pos,rot);RenderTexture.ReleaseTemporary(target);Destroy(image);
            }
        }
    }
}
