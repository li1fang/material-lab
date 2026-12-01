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
        sealed class ImpactDepth
        {
            public int beat, samples;
            public float metres, seconds;
            public string collider;
            public string rigidbody;
            public float[] hull, shape, worldPointVelocityMps;
        }

        sealed class ImpactBeatDepth
        {
            public float poseM, physicsM;
        }

        IEnumerator RunImpactProof(string directory,bool masonry,bool slow,bool reverse=false)
        {
            Directory.CreateDirectory(directory);
            var run=MeasureImpactDrive(directory,masonry,slow,reverse);
            while(true){
                object next;
                try{
                    if(!run.MoveNext())yield break;
                    next=run.Current;
                }catch(Exception ex){
                    File.WriteAllText(Path.Combine(directory,"error.txt"),ex.ToString());
                    Debug.LogException(ex);
                    Application.Quit(1);
                    yield break;
                }
                yield return next;
            }
        }

        static float[] ImpactVector(Vector3 p)=>new[]{p.x,p.y,p.z};

        sealed class RodMotionWitness
        {
            readonly List<CapsuleCollider> shapes=new();
            readonly Dictionary<CapsuleCollider,(Vector3 a,Vector3 b,int beat)> previous=new();

            internal (float mean,float peak,int moving,int seen) Sample(Transform root,int beat)
            {
                shapes.Clear();
                root.GetComponentsInChildren(false,shapes);
                float sum=0,peak=0; int moving=0,seen=0;
                foreach(var shape in shapes){
                    if(!shape.enabled)continue;
                    var t=shape.transform;
                    Vector3 axis=Vector3.zero;
                    axis[shape.direction]=shape.height*.5f;
                    var a=t.TransformPoint(shape.center+axis);var b=t.TransformPoint(shape.center-axis);
                    if(previous.TryGetValue(shape,out var old)&&old.beat==beat-1){
                        float travel=Mathf.Max(Vector3.Distance(a,old.a),Vector3.Distance(b,old.b));
                        sum+=travel;peak=Mathf.Max(peak,travel);seen++;
                        if(travel>.004f)moving++;
                    }
                    previous[shape]=(a,b,beat);
                }
                return (sum/Mathf.Max(1,seen),peak,moving,seen);
            }
        }

        // A brick renderer may be interpolated between physics ticks. Follow the
        // same half-brick's actual rigidbody pose even after changing its group.
        static Vector3 ImpactHalfPosition(Specimen.Piece p)
        {
            if(!p.Group)return p.T.position;
            return p.Group.position+p.Group.rotation*p.Group.transform.InverseTransformPoint(p.T.position);
        }

        IEnumerator MeasureImpactDrive(string directory,bool masonry,bool slow,bool reverse)
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            var material=masonry?wallDriveSample:steel;
            var target=material.Root.position;
            var start=vehicle.Position;
            float cap=slow?GroundVehicle.CrawlCap:GroundVehicle.FastCap;
            var collider=vehicle.ChassisCollider;
            var noseLocal=collider.center+Vector3.forward*(collider.size.z*.5f);
            float NoseZ()=>vehicle.PhysicsBodyPosition.z+(vehicle.PhysicsBodyRotation*noseLocal).z;
            bool IsTarget(Collider c)=>c&&c.transform.IsChildOf(material.Root);
            bool IsTargetSample(GroundPushContact c)=>IsTarget(c.Collider);
            int initialBars=material.LiveRodCount;
            var beforeNodes=material.ReadRebarNodes();
            var halfById=material.Pieces.ToDictionary(p=>p.Id);
            var halves=new Dictionary<int,Vector3>();
            var nodeIndices=new List<int>();
            var nodeStart=new Dictionary<int,Vector3>();
            var firstPatch=new List<object>();
            Specimen.Piece[] firstPanel=Array.Empty<Specimen.Piece>();
            int firstSplitBeat=0,maxPanelGroups=0;
            int firstBeat=0,exitBeat=0,reverseBeat=0,releaseBeat=0;
            float simulated=0,contactStart=0,noseAtImpact=0,remainingStop=.5f,stoppedSeconds=0;
            float halfNose=0,halfMeanForward=0,halfMaxForward=0,halfMaxDrop=0;
            float minRoadSpeed=cap,approachSpeedMps=0,actualClosing=0,firstImpulse=0,startingReverseZ=0,reverseM=0;
            float motionPenetration=0,physicsPenetration=0,physicalSeconds=0;
            int motionSamples=0,substeps=0,measureSteps=0;
            string worstPhase=null,worstShape=null;
            var samples=new List<object>();
            var depthByPhase=new Dictionary<string,ImpactDepth>();
            var depthByBeat=new SortedDictionary<int,ImpactBeatDepth>();
            int seriesBeat=-1;
            Vector3 aim=target+Vector3.up*.55f;
            var originalImpact=vehicle.ImpactPatch;
            if(originalImpact==null || vehicle.ImpactDriveCandidate==Environment.GetCommandLineArgs().Contains("--impact-original"))
                throw new InvalidOperationException("Missing ordinary impact routing or unexpected response version");
            if(!vehicle.Driving||!Mathf.Approximately(cap,vehicle.DriveCap)||Mathf.Abs(start.z-(target.z-9.5f))>.025f||
                Mathf.Abs(start.x-target.x)>.025f||Mathf.Abs(vehicle.ImpactClosingSpeed)>.0001f)
                throw new InvalidOperationException("Course, throttle or vehicle was not reset to the ordinary driving start");

            void CheckDepth(string phase,Vector3 position,Quaternion rotation,bool physics){
                var hit=vehicle.FindBodyOverlap(position,rotation,IsTarget,0,out float depth);
                if(!depthByPhase.TryGetValue(phase,out var reading))depthByPhase.Add(phase,reading=new ImpactDepth());
                reading.samples++;
                int beat=vehicle.SupportBeat;
                if(!depthByBeat.TryGetValue(beat,out var beatDepth))depthByBeat.Add(beat,beatDepth=new ImpactBeatDepth());
                if(physics)beatDepth.physicsM=Mathf.Max(beatDepth.physicsM,depth);
                else beatDepth.poseM=Mathf.Max(beatDepth.poseM,depth);
                if(physics)physicsPenetration=Mathf.Max(physicsPenetration,depth);
                else motionPenetration=Mathf.Max(motionPenetration,depth);
                if(hit&&depth>reading.metres){
                    reading.metres=depth;reading.collider=hit.name;reading.beat=vehicle.SupportBeat;
                    reading.seconds=physicalSeconds;reading.hull=ImpactVector(position);
                    reading.shape=ImpactVector(hit.bounds.center);
                    var body=hit.attachedRigidbody;
                    reading.rigidbody=body?$"{body.name}/{(body.isKinematic?"kinematic":"dynamic")}":"fixed";
                    reading.worldPointVelocityMps=body?ImpactVector(body.GetPointVelocity(hit.bounds.center)):null;
                    if(depth>=Mathf.Max(physicsPenetration,motionPenetration)){worstPhase=phase;worstShape=hit.name;}
                }
            }
            vehicle.ImpactPatch=(patch,urgency)=>{
                if(firstBeat==0 && patch.Any(IsTargetSample)){
                    firstBeat=vehicle.SupportBeat+1;
                    contactStart=simulated;
                    noseAtImpact=NoseZ();
                    approachSpeedMps=vehicle.RoadSpeed;
                    actualClosing=vehicle.ImpactClosingSpeed;
                    firstImpulse=patch.Aggregate(Vector3.zero,(sum,c)=>sum+c.Impulse).magnitude;
                    var nodes=material.ReadRebarNodes();
                    foreach(var c in patch.Where(IsTargetSample)){
                        int id=-1;
                        if(masonry&&TryPiece(c.Collider,out var half)){
                            id=half.Id;
                            halves[id]=ImpactHalfPosition(half);
                        }else if(!masonry&&material.TryContactStrand(c.Collider,c.Point,out var strand)){
                            id=strand.BarId;
                        }
                        if(!masonry&&nodes.Length!=0){
                            int nearest=Enumerable.Range(0,nodes.Length).Where(i=>!nodes[i].pinned)
                                .OrderBy(i=>(nodes[i].position-c.Point).sqrMagnitude).First();
                            if(!nodeStart.ContainsKey(nearest)){
                                nodeIndices.Add(nearest);
                                nodeStart[nearest]=nodes[nearest].position;
                            }
                        }
                        firstPatch.Add(new{id,point=ImpactVector(c.Point-target),impulse=ImpactVector(c.Impulse)});
                    }
                }
                CheckDepth("before-contact-route",vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation,false);
                originalImpact(patch,urgency);
                if(masonry&&firstPanel.Length==0&&halves.Count>0){
                    var group=halves.Keys.Select(id=>halfById[id].Group).Where(g=>g).Distinct()
                        .OrderByDescending(g=>g.mass).FirstOrDefault();
                    if(group)firstPanel=material.Pieces.Where(p=>p.Group==group).ToArray();
                }
                Physics.SyncTransforms();
                CheckDepth("after-contact-route",vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation,false);
            };
            var priorPose=vehicle.ObserveWallBodyMotion;
            vehicle.ObserveWallBodyMotion=(phase,position,rotation)=>{
                priorPose?.Invoke(phase,position,rotation);
                motionSamples++;
                CheckDepth(phase,position,rotation,false);
            };
            var priorSubstep=impactPhysicsObserved;
            impactPhysicsObserved=dt=>{
                priorSubstep?.Invoke(dt);
                substeps++;
                physicalSeconds+=dt;
                CheckDepth("after-physics",vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation,true);
            };
            (float mean,float max,float down) MaterialMotion(){
                Vector3[] delta;
                if(masonry)delta=halves.Select(p=>ImpactHalfPosition(halfById[p.Key])-p.Value).ToArray();
                else{
                    var nodes=material.ReadRebarNodes();
                    delta=nodeIndices.Select(i=>nodes[i].position-nodeStart[i]).ToArray();
                }
                if(delta.Length==0)return default;
                return (delta.Average(p=>p.z),Mathf.Max(0,delta.Max(p=>p.z)),Mathf.Max(0,delta.Max(p=>-p.y)));
            }
            void Frame(string key){
                var image=ScreenCapture.CaptureScreenshotAsTexture();
                try{File.WriteAllBytes(Path.Combine(directory,key+".png"),image.EncodeToPNG());}
                finally{Destroy(image);}
            }
            void SideCamera()=>ViewNext(target+new Vector3(7.5f,1.55f,-.80f),target+new Vector3(0,.52f,-.55f));
            bool film=masonry&&!slow&&!reverse&&Environment.GetCommandLineArgs().Contains("--impact-film");
            bool park=!masonry&&(factoryImpact||Environment.GetCommandLineArgs().Contains("--steel-hold"));
            holdBaseState=park;
            // Start the parked comparison from the same drive-in, including the
            // detached rods that can support the tracks before the brake is applied.
            bool parkedPrevious=impactPrevious, parkedPoint=impactPointPressure;
            bool parkedDebris=steel.UseLooseRodResistance;
            if(park){
                impactPrevious=false;
                impactPointPressure=false;
                steel.UseLooseRodResistance=true;
            }
            int brakeBeat=0,restBeat=0,departBeat=0,loadsAtRest=0,loadsHeld=0,loadsBeforeExit=0,stoppedBeat=0;
            float baselineHeight=0,baselineTravel=0;
            float restY=0,endY=0,restZ=0,maxDrift=0,groundY=start.y;
            Vector3[] parkedNodes=null;
            float steelDrop=0;
            var holdLog=new List<object>();
            var rodWitness=park?new RodMotionWitness():null;
            bool holdFilm=park&&Environment.GetCommandLineArgs().Contains("--impact-film");
            string frames=Path.Combine(directory,"frames");
            if(film||holdFilm)Directory.CreateDirectory(frames);
            SideCamera();
            yield return new WaitForEndOfFrame();
            Frame("01-start");
            bool contactFrame=false,quarterFrame=false,halfFrame=false;
            float throttle=1;
            int fixedCount=0;
            for(;fixedCount<(park?1100:710);fixedCount++){
                if(reverse&&firstBeat>0&&reverseBeat==0&&vehicle.SupportBeat-firstBeat>=8&&vehicle.LastBlock!=null&&Mathf.Abs(vehicle.RoadSpeed)<.15f){
                    reverseBeat=vehicle.SupportBeat+1;startingReverseZ=vehicle.Position.z;throttle=-1;
                }
                if(park && brakeBeat==0 && firstBeat>0 && vehicle.SupportBeat-firstBeat>=33)
                    brakeBeat=vehicle.SupportBeat;
                bool braking=brakeBeat>0 && departBeat==0;
                vehicle.Input(braking?0:throttle,0,aim,false,false,braking);
                NextStep();
                simulated+=Time.fixedDeltaTime;
                CheckDepth("after-fixed-update",vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation,true);
                if(firstBeat==0)continue;
                var elapsed=simulated-contactStart;
                var motion=MaterialMotion();
                int beat=vehicle.SupportBeat;
                if(park&&beat!=seriesBeat){
                    if(braking && stoppedBeat==0 && Mathf.Abs(vehicle.RoadSpeed)<.025f){
                        stoppedBeat=beat; baselineHeight=vehicle.Position.y;
                    }
                    if(braking && restBeat==0 && stoppedBeat>0 && beat-stoppedBeat>=100){
                        restBeat=beat;restY=vehicle.Position.y;restZ=vehicle.Position.z;
                        baselineTravel=restY-baselineHeight;
                        loadsAtRest=steelLoadedBeats;
                        impactPrevious=parkedPrevious;
                        impactPointPressure=parkedPoint;
                        steel.UseLooseRodResistance=parkedDebris;
                        holdBaseState=false;
                        parkedNodes=material.ReadRebarNodes().Select(n=>n.position).ToArray();
                        SideCamera();yield return new WaitForEndOfFrame();Frame("05-parked");
                    }
                    if(restBeat>0 && braking){
                        maxDrift=Mathf.Max(maxDrift,Mathf.Abs(vehicle.Position.z-restZ));
                        if(beat-restBeat>=100){
                            departBeat=beat;endY=vehicle.Position.y;loadsHeld=steelLoadedBeats-loadsAtRest;
                            var end=material.ReadRebarNodes();
                            for(int i=0;i<end.Length;i++)steelDrop=Mathf.Max(steelDrop,parkedNodes[i].y-end[i].position.y);
                            SideCamera();yield return new WaitForEndOfFrame();Frame("06-after-hold");
                        }
                    }
                    object GapFor(int patch){
                        var hit=vehicle.SupportProbe(patch);
                        if(!hit.collider||vehicle.IsSteelSurface(hit.collider)!=true)return null;
                        float gap=vehicle.ActualRubbleGap(hit.collider,patch/2,out _,true,patch);
                        return float.IsFinite(gap)?(object)gap:null;
                    }
                    var movement=rodWitness.Sample(material.Root,beat);
                    holdLog.Add(new{beat,height=vehicle.Position.y,z=vehicle.Position.z,braking,
                        rodMeanM=movement.mean,rodPeakM=movement.peak,movingRods=movement.moving,observedRods=movement.seen,
                        lostBars=initialBars-material.LiveRodCount,
                        loaded=steelLoadedBeats,hits=steelBearings.Select(h=>h.collider.name).ToArray(),
                        shoeGaps=Enumerable.Range(0,4).Select(GapFor).ToArray(),pitch=vehicle.Root.eulerAngles.x,
                        air=vehicle.Airborne,vehicle.LastBlock,active=Enumerable.Range(0,4).Select(i=>vehicle.IsActiveSupport(i,PressGapLimit)).ToArray(),
                        support=Enumerable.Range(0,4).Select(i=>vehicle.SupportProbe(i).collider?.name).ToArray()});
                    if(exitBeat==0)loadsBeforeExit=steelLoadedBeats;
                    if(holdFilm&&restBeat>0&&(beat-restBeat)%2==0){
                        SideCamera();yield return new WaitForEndOfFrame();
                        Frame("frames/"+(beat-restBeat).ToString("D3"));
                    }
                }
                int groups=firstPanel.Select(p=>p.Group).Where(g=>g).Distinct().Count();
                maxPanelGroups=Math.Max(maxPanelGroups,groups);
                if(groups>1&&firstSplitBeat==0)firstSplitBeat=beat;
                if(film&&(fixedCount%2==0||!contactFrame)&&beat-firstBeat<=70){
                    SideCamera();
                    yield return new WaitForEndOfFrame();
                    Frame("frames/"+(beat-firstBeat).ToString("D3"));
                }
                if(remainingStop>.00001f){
                    float dt=Mathf.Min(Time.fixedDeltaTime,remainingStop);
                    if(Mathf.Abs(vehicle.RoadSpeed)<.15f)stoppedSeconds+=dt;
                    remainingStop-=dt;measureSteps++;
                    minRoadSpeed=Mathf.Min(minRoadSpeed,vehicle.RoadSpeed);
                    halfNose=NoseZ()-noseAtImpact;
                    halfMeanForward=motion.mean;halfMaxForward=motion.max;halfMaxDrop=motion.down;
                }
                if(releaseBeat==0&&(masonry?material.Free>0:material.LiveRodCount<initialBars))releaseBeat=beat;
                var tails=vehicle.WallTrialTails()-Vector3.one*target.z;
                if(exitBeat==0&&Mathf.Min(tails.x,Mathf.Min(tails.y,tails.z))>WallBackLine)exitBeat=beat;
                if(reverseBeat>0)reverseM=startingReverseZ-vehicle.Position.z;
                if(seriesBeat!=beat || (!halfFrame&&remainingStop<.00001f)){
                    var blocker=vehicle.CurrentBodyBlock;
                    var rigid=blocker?blocker.attachedRigidbody:null;
                    var blockPoint=vehicle.LastBlockPoint;
                    bool found=TryPiece(blocker,out var blockedPiece);
                    samples.Add(new{beat,secondsAfterContact=elapsed,noseForwardM=NoseZ()-noseAtImpact,
                        roadSpeedMps=vehicle.RoadSpeed,followSpeedMps=vehicle.ContactFollowSpeedMps,
                        reserveNs=vehicle.ImpactReserveNs,reservePaidNs=vehicle.ImpactReservePaidNs,contactForwardMeanM=motion.mean,
                        contactForwardMaxM=motion.max,contactDropMaxM=motion.down,freeHalves=masonry?material.Free:0,
                        lostBars=initialBars-material.LiveRodCount,tailsM=ImpactVector(tails),block=vehicle.LastBlock,
                        blockHalf=found?blockedPiece.Id:-1,blockDetached=rigid&&!rigid.isKinematic,
                        blockMassKg=rigid?(float?)rigid.mass:null,pointVelocityMps=rigid?ImpactVector(rigid.GetPointVelocity(blockPoint)):null,
                        blockPointM=blocker?ImpactVector(blockPoint):null});
                    seriesBeat=beat;
                }
                if(!contactFrame){
                    SideCamera();
                    yield return new WaitForEndOfFrame();Frame("02-contact");contactFrame=true;
                }else if(!quarterFrame&&elapsed+.00001f>=.24f){
                    SideCamera();
                    yield return new WaitForEndOfFrame();Frame("02b-240ms");quarterFrame=true;
                }else if(!halfFrame&&remainingStop<.00001f){
                    SideCamera();
                    yield return new WaitForEndOfFrame();Frame("03-half-second");halfFrame=true;
                }else if(fixedCount%32==0)yield return null;
                if(halfFrame&&(park?departBeat>0&&exitBeat>0:reverse?reverseM>.65f&&vehicle.RoadSpeed<-.5f:
                     slow?elapsed>=2.60f:exitBeat>0||elapsed>=WallFollowupBeats*GroundWalker.Step))break;
            }
            yield return new WaitForEndOfFrame();Frame("04-final");
            if(!masonry&&(factoryImpact||Environment.GetCommandLineArgs().Contains("--steel-debris"))){
                var debris=new SteelRestWitness();
                int startBeat=vehicle.SupportBeat,observedBeat=startBeat-1;
                for(int step=0;vehicle.SupportBeat-startBeat<=250 && step<520;step++){
                    bool clear=vehicle.Position.z-target.z>4;
                    vehicle.Input(clear?0:1,0,aim,false,false,clear);
                    NextStep();
                    simulated+=Time.fixedDeltaTime;
                    CheckDepth("after-exit",vehicle.PhysicsBodyPosition,vehicle.PhysicsBodyRotation,true);
                    int beat=vehicle.SupportBeat-startBeat;
                    if(observedBeat==beat)continue;
                    observedBeat=beat;
                    debris.Observe(material,vehicle,beat);
                    if(beat==1||beat==100||beat==250){
                        SideCamera();yield return new WaitForEndOfFrame();Frame("debris-"+beat.ToString("D3"));
                    }
                    if(step%32==0)yield return null;
                }
                debris.Save(directory,exitBeat);
            }
            vehicle.ImpactPatch=originalImpact;vehicle.ObserveWallBodyMotion=priorPose;impactPhysicsObserved=priorSubstep;
            var lastMotion=MaterialMotion();
            int left=vehicle.RetainedShoes(vehicle.TrackSideIndex(true)),right=vehicle.RetainedShoes(vehicle.TrackSideIndex(false));
            float limit=WallPenetrationLimit;
            bool model=vehicle.Version=="t34-game-candidate-v2-8"&&vehicle.Digest=="2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509"&&
                vehicle.Renderers==203&&left==67&&right==67;
            bool identity=masonry?material.MaterialFill==Specimen.Fill.Masonry&&material.Pieces.Count==104&&halves.Count>0:
                material.MaterialFill==Specimen.Fill.Steel&&initialBars>0&&beforeNodes.Length>0&&nodeIndices.Count>0;
            bool capture=model&&identity&&firstBeat>0&&halfFrame&&Mathf.Abs(approachSpeedMps-cap)<.025f&&
                actualClosing>.04f&&actualClosing<=approachSpeedMps+.025f&&
                Mathf.Abs(firstImpulse-(cap*1.8f+8.2f))<.015f&&substeps>0&&motionSamples>0&&
                Mathf.Abs(physicalSeconds-simulated)<.01f&&measureSteps>0;
            bool clearance=physicsPenetration<limit&&motionPenetration<limit;
            bool responded=masonry?(material.Free>0||lastMotion.max>=.004f):lastMotion.max>.004f||lastMotion.down>.004f||releaseBeat>0;
            bool result=reverse?reverseBeat>0&&reverseM>.65f&&exitBeat==0:masonry&&!slow?exitBeat>0:responded;
            bool pressed=restBeat>0&&departBeat>0&&maxDrift<.07f&&loadsHeld>0&&endY<restY-.025f&&steelDrop>.025f&&endY<groundY+.09f&&exitBeat>departBeat;
            bool passed=capture&&clearance&&result&&(!park||impactPrevious||pressed);
            var finalTails=vehicle.WallTrialTails()-Vector3.one*target.z;
            var record=new{passed,captured=capture,clearance,routePassed=result,responded,entry=factoryImpact?"Testground 1 / GroundLab.FixedUpdate":"ordinary StepImpactYard / GroundLab.FixedUpdate",
                mode=impactPrevious?"previous":vehicle.ImpactDriveCandidate?"candidate":"original",target=masonry?"S":"bare-steel",slow,reverse,
                firstPanelHalves=firstPanel.Length,firstSplitBeat,maxPanelGroups,
                parking=park?new{pointPressure=impactPointPressure,brakeBeat,stoppedBeat,baselineHeight,baselineTravel,restBeat,departBeat,loadsHeld,loadsBeforeExit,restY,endY,groundY,maxDrift,steelDrop,pressed,holdLog}:null,
                material=masonry?SoftMasonryMaterial.Id:"Specimen.Fill.Steel",materialVersion=masonry?SoftMasonryMaterial.Rules:null,
                assembly=typeof(GroundLab).Module.ModuleVersionId,vehicle=vehicle.Version,vehicleDigest=vehicle.Digest,left,right,
                initialBars,initialNodes=beforeNodes.Length,brickHalves=masonry?material.Pieces.Count:0,
                start=ImpactVector(start),materialOrigin=ImpactVector(target),cap,firstBeat,approachSpeedMps,actualClosing,firstImpulse,firstPatch,
                tracked=masonry?halves.Keys.ToArray():nodeIndices.ToArray(),contactSamples=firstPatch.Count,
                halfSecond=new{noseForwardM=halfNose,meanMaterialForwardM=halfMeanForward,maxMaterialForwardM=halfMaxForward,
                    maxMaterialDropM=halfMaxDrop,nearStopSeconds=stoppedSeconds,minRoadSpeedMps=minRoadSpeed},
                releaseBeat,wholeExitBeat=exitBeat,tailPositionsM=ImpactVector(finalTails),requiredTailM=WallBackLine,reverseBeat,reverseM,
                limits=new{maxM=limit,poseMaxM=motionPenetration,substepMaxM=physicsPenetration,worstPhase,worstShape,depthByPhase,depthByBeat},
                physics=new{substeps,motionSamples,simulatedSeconds=simulated,physicalSeconds},samples};
            if(factoryImpact)NextReport(record);
            File.WriteAllText(Path.Combine(directory,"impact.json"),JsonConvert.SerializeObject(record,Formatting.Indented));
            Debug.Log($"IMPACT_YARD_PROOF target={record.target} mode={record.mode} captured={capture} clearance={clearance} route={result} nose={halfNose:F3} motion={halfMaxForward:F3}");
            Application.Quit(passed?0:1);
        }
    }
}
