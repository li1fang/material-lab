using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        internal Rect TravelBounds=Rect.MinMaxRect(-15.1f,-11.4f,15.1f,21f);
        internal static readonly Vector3 Spawn=new(12.5f,0,7.6f);
        internal const float ContactMassKg=40f;
        const float Dt=GroundWalker.Step;
        const float MaxStep=.30f;
        readonly RangeTankModel model;
        readonly GroundVehicleEffects effects;
        readonly RegisteredTankBoarding.Geometry boarding;
        readonly Transform turretContact,hatchContact;
        internal Vector3 SeatFoot=>model.Turret.TransformPoint(boarding.CentreSeat);
        internal bool PassengerVisible=>hatch>.55f;
        readonly BoxCollider hull;
        readonly Rigidbody hullBody;
        readonly Vector3 centre,half;
        readonly Action<GroundPushContact> push;
        readonly Action endPush;
        internal Action<IReadOnlyList<GroundPushContact>,float> ImpactPatch {get;set;}
        internal IReadOnlyList<GroundPushContact> LastImpactBatch {get;private set;}=Array.Empty<GroundPushContact>();
        internal Vector3 Position {get;private set;}
        internal float Heading {get;private set;}
        internal float Speed {get;private set;}
        internal string Version=>model.Version;
        internal string Digest=>model.Digest;
        internal int Renderers=>model.Renderers;
        internal Transform Muzzle=>model.Muzzle;
        internal Transform Root=>model.Root;
        internal bool Driving {get;set;}=true;
        internal bool Pushing=>Driving&&touching&&Mathf.Abs(lever)>.001f;
        internal int Shots=>effects.Shots;
        internal Collider LastShellContact=>effects.LastHit;
        internal string LastBlock {get;private set;}
        internal float LastBlockTop {get;private set;}
        internal Vector3 LastBlockPoint {get;private set;}
        Collider currentBlock;
        internal Collider CurrentBodyBlock=>currentBlock;
        internal BoxCollider ChassisCollider=>hull;
        internal Vector3 PhysicsBodyPosition=>hullBody.position;
        internal Quaternion PhysicsBodyRotation=>hullBody.rotation;
        internal bool FirstImpactReswept {get;private set;}
        internal bool FirstImpactBlockedAfterSweep {get;private set;}
        internal bool FirstImpactStartedOverlapping {get;private set;}
        internal float ImpactClosingSpeed {get;private set;}
        internal float ImpactUrgency {get;private set;}
        internal Action<string,Vector3,Quaternion> ObserveWallBodyMotion {get;set;}
        internal Func<Collider,bool> IsSteelSurface {get;set;}
        internal Func<Collider,bool> UnsettledMasonryPanel {get;set;}
        float stepClock,gunYaw,gunPitch,lever,turn,hatch;
        Vector3 aim,shotAim;
        bool fireRequested,touching,hatchOpen;

        internal GroundVehicle(Shader shader,Action<GroundPushContact> push,Action endPush,
            Action<RaycastHit,Vector3> impact)
        {
            this.push=push;this.endPush=endPush;
            model=new RangeTankModel(Resources.Load<TextAsset>("RangeTank"));
            effects=new GroundVehicleEffects(shader,impact);
            boarding=RegisteredTankBoarding.Load(model.Seat);
            turretContact=RangeTankModel.Node("T-34 physical turret",null,Vector3.zero);
            hatchContact=RangeTankModel.Node("T-34 physical hatch hinge",turretContact,model.Hatch.localPosition);
            boarding.MountColliders(turretContact,hatchContact);
            // Sweep the chassis above the tread contact zone. The original
            // running gear is evaluated separately against its support patches.
            centre=new Vector3(model.FootprintCentre.x,.407f,model.FootprintCentre.z);
            half=new Vector3(model.FootprintHalf.x,.268f,model.FootprintHalf.z);
            var collision=new GameObject("T-34 vehicle footprint"){layer=2};
            hull=collision.AddComponent<BoxCollider>();hull.center=centre;hull.size=half*2;
            hullBody=collision.AddComponent<Rigidbody>();hullBody.isKinematic=true;hullBody.useGravity=false;hullBody.mass=ContactMassKg;
            InitTrackTerrain();
            Reset();
            Debug.Log($"TESTGROUND_T34 {Version} {Digest} renderers={Renderers} shoes=134 wheels=28");
        }

        internal void Reset()=>ResetAt(Spawn,0);

        internal void ResetAt(Vector3 position,float heading)
        {
            endPush();
            Position=position;Heading=gunYaw=heading;gunPitch=Speed=0;
            touching=false;fireRequested=false;lever=turn=0;
            LastBlock=null;
            currentBlock=null;
            LastBlockTop=0;LastBlockPoint=default;
            FirstImpactReswept=FirstImpactBlockedAfterSweep=FirstImpactStartedOverlapping=false;
            ImpactClosingSpeed=ImpactUrgency=0;
            LastImpactBatch=Array.Empty<GroundPushContact>();
            aim=position+Quaternion.Euler(0,heading,0)*Vector3.forward*25+Vector3.up*.8f;
            ResetTrackTerrain();
            effects.Reset();
            ResetMomentum();
            pendingFinishLoss=0;
            FirstWallFace.Clear();
            ResetPanelTravel(); ClearContactFollow();
            Pose(resetHull:true);
        }

        internal void Input(float throttle,float steer,Vector3 sight,bool fire,bool toggleHatch,bool brake=false)
        {
            lever=throttle;turn=steer;aim=sight;serviceBrake=brake;
            if(fire&&effects.Ready){shotAim=sight;fireRequested=true;}
            if(toggleHatch)ToggleHatch();
        }

        internal void ToggleHatch()=>hatchOpen=!hatchOpen;

        internal bool TryBoard(Vector3 before,Vector3 actual,float rise,out Vector3 entry)
        {
            var requested=new Vector3(actual.x,Mathf.Min(actual.y,before.y+rise),actual.z);
            entry=default;
            if(!hatchOpen || !RegisteredTankBoarding.TryCross(boarding,hatch,model.Turret.InverseTransformPoint(before),
                model.Turret.InverseTransformPoint(requested),out var crossing))return false;
            entry=model.Turret.TransformPoint(crossing);
            var path=entry-before;
            return !Physics.CapsuleCast(before+Vector3.up*.27f,before+Vector3.up*.88f,.24f,path.normalized,
                out _,path.magnitude,~((1<<2)|RegisteredTankBoarding.ContactMask),QueryTriggerInteraction.Ignore);
        }

        internal Vector3 ExitPoint()
        {
            var rotation=Quaternion.Euler(0,Heading,0);
            Vector3 side=rotation*Vector3.right*(half.x+.64f);
            Vector3 rear=rotation*Vector3.back*(half.z+.62f);
            foreach(var offset in new[]{side,-side,rear}){
                var candidate=Position+offset;
                if(!Physics.CheckCapsule(candidate+Vector3.up*.34f,candidate+Vector3.up*.80f,.30f,
                    ~(1<<2),QueryTriggerInteraction.Ignore))return candidate+Vector3.up*.025f;
            }
            return Position+rear+Vector3.up*1.24f;
        }

        internal void Fixed(float seconds,Func<Collider,bool> bareSteel)
        {
            effects.Advance(seconds);
            var collisionMode=GuardImpactBody?CollisionDetectionMode.ContinuousSpeculative:CollisionDetectionMode.Discrete;
            if(hullBody.collisionDetectionMode!=collisionMode)hullBody.collisionDetectionMode=collisionMode;
            stepClock+=seconds;
            while(stepClock+.000001f>=Dt){
                stepClock-=Dt;
                ObserveWallBodyMotion?.Invoke("tick-start",Position,BodyRotation);
                currentBlock=null;
                UpperStopPart=UpperStopMesh=null;
                hatch=Mathf.MoveTowards(hatch,hatchOpen?1:0,Dt/.32f);
                bool Blocks(Collider collider)=>BlocksDrive(collider,bareSteel);
                bool Obstructs(Collider collider)=>Blocks(collider)&&!WasGround(collider);
                bool GuardGeometry(Collider collider)=>WallContactGeometry!=null?WallContactGeometry(collider):Blocks(collider);
                if(!Driving){
                    ResetPanelTravel(); ClearContactFollow();
                    Speed=0;fireRequested=false;UpdateTrackTerrain(Blocks);
                    if(HasMomentum)AdvanceMomentumReaction(0);
                    Pose();
                    if(HasMomentum)ApplyBarrelRecoil();
                    continue;
                }
                var finishStart=Position;
                var finishStartRotation=BodyRotation;
                var oldRotation=Quaternion.Euler(0,Heading,0);
                float rotation=turn*75f*Dt;
                var nextRotation=Quaternion.Euler(0,Heading+rotation,0);
                var collisionRotation=GuardImpactBody?terrainTilt*nextRotation:nextRotation;
                if(rotation!=0&&Physics.OverlapBox(Position+collisionRotation*centre,half*.99f,collisionRotation,~0,QueryTriggerInteraction.Ignore)
                    .Any(Obstructs)){nextRotation=oldRotation;rotation=0;}
                Heading=Mathf.Repeat(Heading+rotation,360);
                collisionRotation=GuardImpactBody?BodyRotation:nextRotation;
                if(ImpactDriveCandidate){ResumeAtMovingContact();PreparePanelTravel();}
                Speed=HasMomentum?ResolveMomentumSpeed():Mathf.MoveTowards(Speed,lever*(lever>=0?5.7f:3.5f)*Traction,(lever==0?12f:8.5f)*Dt);
                ApplyFinishLoss();
                float signed=Speed*Dt;
                if(Mathf.Abs(signed)>.0001f){
                    var direction=nextRotation*Vector3.forward*Mathf.Sign(signed);
                    float requested=Mathf.Abs(signed);
                    var retreat=GuardImpactBody&&Speed<0?
                        CollectRelaxingContacts(Position,collisionRotation,direction*requested,GuardGeometry):null;
                    bool TravelBlocks(Collider collider)=>(retreat==null||!retreat.ContainsKey(collider))&&
                        (Obstructs(collider)||GuardImpactBody&&WallContactGeometry?.Invoke(collider)==true)&&
                        !ReachableIncline(collider,nextRotation,direction,requested);
                    var hit=Sweep(Position,collisionRotation,direction,requested+.025f,TravelBlocks);
                    bool followed=touching&&FollowPanel(hit,direction,requested);
                    if(followed){
                        push(new GroundPushContact(hit.collider,hit.point,direction*(Mathf.Abs(lever)*8.2f)));
                        Physics.SyncTransforms();
                        hit=Sweep(Position,collisionRotation,direction,requested+.025f,TravelBlocks);
                    }
                    if(hit.collider&&!Airborne&&TryStep(hit,collisionRotation,direction,requested,TravelBlocks,out float top)){
                        Position=new Vector3(Position.x,top,Position.z);
                        ObserveWallBodyMotion?.Invoke("step-up",Position,collisionRotation);
                        hit=default;
                    }
                    float travel=hit.collider?Mathf.Clamp(hit.distance-.022f,0,requested):requested;
                    float fraction=1;
                    bool upperStopped=HasUpperClearance&&SweepUpperClearance(Position-model.Root.position+direction*travel,out fraction);
                    if(upperStopped)travel=Mathf.Max(0,travel*fraction-.008f);
                    var routedHit=hit;
                    bool impacted=false;
                    ContactAnchor anchor=default;
                    if(hit.collider&&!upperStopped&&!touching&&HasMomentum&&ImpactPatch!=null)
                    {
                        routedHit=SampleWallFace(hit,collisionRotation,direction);
                        ImpactClosingSpeed=ClosingSpeedAtContact(direction,routedHit.normal);
                        if(ImpactClosingSpeed>.04f)
                        {
                            float onset=Mathf.Abs(Speed)*1.8f;
                            float budget=onset+Mathf.Abs(lever)*8.2f;
                            Vector3 point=ContactPoint(routedHit,direction,collisionRotation);
                            if(ImpactDriveCandidate)anchor=SampleAnchor(routedHit.collider,point);
                            LastImpactBatch=BuildImpactContacts(routedHit.collider,point,direction*budget);
                            ImpactUrgency=UrgencyAtClosingSpeed(ImpactClosingSpeed);
                            if(ImpactDriveCandidate)BeginImpactReserve(budget,ImpactUrgency);
                            ImpactPatch(LastImpactBatch,ImpactUrgency);
                            impacted=true;
                            Physics.SyncTransforms();
                            ObserveWallBodyMotion?.Invoke("after-material",Position,BodyRotation);

                            var overlap=FindBodyOverlap(Position,collisionRotation,TravelBlocks,.001f,out _);
                            hit=Sweep(Position,collisionRotation,direction,requested+.025f,TravelBlocks);
                            if(!overlap&&hit.collider&&!Airborne&&TryStep(hit,collisionRotation,direction,requested,TravelBlocks,out float clearedTop))
                            {
                                Position=new Vector3(Position.x,clearedTop,Position.z);
                                hit=default;
                            }
                            travel=overlap?0:hit.collider?Mathf.Clamp(hit.distance-.022f,0,requested):requested;
                            UpperStopPart=UpperStopMesh=null;
                            upperStopped=HasUpperClearance&&SweepUpperClearance(Position-model.Root.position+direction*travel,out fraction);
                            if(upperStopped)travel=Mathf.Max(0,travel*fraction-.008f);
                            if(!FirstImpactReswept)
                            {
                                FirstImpactReswept=true;
                                FirstImpactStartedOverlapping=overlap;
                                FirstImpactBlockedAfterSweep=overlap||hit.collider||upperStopped;
                            }
                            currentBlock=overlap?overlap:hit.collider;
                            routedHit=hit;
                        }
                    }
                    Vector3 previous=Position;
                    Vector3 proposed=Position+direction*travel;
                    proposed=new Vector3(Mathf.Clamp(proposed.x,TravelBounds.xMin,TravelBounds.xMax),proposed.y,Mathf.Clamp(proposed.z,TravelBounds.yMin,TravelBounds.yMax));
                    if(GuardImpactBody&&(retreat?.Count>0||FindBodyOverlap(proposed,collisionRotation,GuardGeometry,.001f,out _)))
                    {
                        float fit=FitBodyMotion(previous,collisionRotation,proposed,collisionRotation,GuardGeometry,retreat,out var blocked);
                        if(blocked)currentBlock=blocked;
                        proposed=Vector3.Lerp(previous,proposed,fit);
                    }
                    Position=proposed;
                    ObserveWallBodyMotion?.Invoke("after-forward",Position,collisionRotation);
                    signed=Vector3.Dot(Position-previous,nextRotation*Vector3.forward);
                    if(upperStopped){
                        LastBlock=UpperStopCollider.name;
                        if(touching)endPush();
                        touching=false;Speed=0;
                    }else if(hit.collider||currentBlock){
                        if(!currentBlock)currentBlock=hit.collider;
                        LastBlock=currentBlock.name;
                        float onset=touching?0:Mathf.Abs(Speed)*1.8f;
                        Vector3 point=routedHit.collider?ContactPoint(routedHit,direction,collisionRotation):
                            currentBlock.ClosestPoint(Position+nextRotation*centre+direction*half.z);
                        LastBlockTop=currentBlock.bounds.max.y;LastBlockPoint=point;
                        if(ImpactDriveCandidate && anchor.shape!=currentBlock)anchor=SampleAnchor(currentBlock,point);
                        if(!impacted&&!followed&&routedHit.collider&&(!GuardImpactBody||routedHit.collider==currentBlock)){
                            float motor=onset+Mathf.Abs(lever)*8.2f;
                            Vector3 impulse=ImpactDriveCandidate?ContactDriveImpulse(currentBlock,point,routedHit.normal,direction,motor):direction*motor;
                            push(new GroundPushContact(routedHit.collider,point,impulse));
                        }
                        if(!impacted)ObserveWallBodyMotion?.Invoke("after-push",Position,collisionRotation);
                        if(ImpactDriveCandidate&&availableImpulse>0)RememberBlock(anchor,direction);
                        else if(impacted&&Speed*lever>0&&LastImpactBatch.Any(contact=>contact.Collider==currentBlock)&&
                            currentBlock.attachedRigidbody is Rigidbody fragment&&!fragment.isKinematic)
                            QueueImpactRetry(Speed);
                        touching=true;Speed=0;
                    }else if(touching){touching=false;endPush();}
                }else if(touching){touching=false;endPush();}
                model.Roll(signed,rotation);
                if(GuardImpactBody)UpdateCheckedTrackTerrain(Blocks,GuardGeometry);
                else UpdateTrackTerrain(Blocks);
                ObserveWallBodyMotion?.Invoke("after-terrain",Position,BodyRotation);
                if(HasMomentum)AdvanceMomentumReaction(signed);
                AimAndFire();
                ObserveFinishTravel?.Invoke(finishStart,finishStartRotation,Position,BodyRotation,Dt);
            }
        }

        bool GuardImpactBody=>HasMomentum&&ImpactPatch!=null;

        void UpdateCheckedTrackTerrain(Func<Collider,bool> blocks,Func<Collider,bool> guard)
        {
            settlingRod=null;
            var before=Position;
            var beforeTilt=terrainTilt;
            bool wasAirborne=Airborne,wasRebounding=rebounding;
            float beforeFall=fallSpeed;
            int beforeAirStart=airborneStart,beforeAirBeat=AirborneBeat,beforeLand=LandingBeat,beforeSide=LandingSide;
            float beforeLandingSpeed=LandingSpeed;
            UpdateTrackTerrain(blocks);
            float fit=FitBodyMotion(before,beforeTilt*Quaternion.Euler(0,Heading,0),Position,BodyRotation,guard,null,out var blocker);
            if(!blocker)return;
            ReadSettlingRod(before,beforeTilt*Quaternion.Euler(0,Heading,0),Position,BodyRotation,blocker);

            Position=Vector3.Lerp(before,Position,fit);
            terrainTilt=Quaternion.Slerp(beforeTilt,terrainTilt,fit);
            Airborne=wasAirborne;rebounding=wasRebounding;
            fallSpeed=beforeFall;airborneStart=beforeAirStart;
            AirborneBeat=beforeAirBeat;LandingBeat=beforeLand;LandingSide=beforeSide;LandingSpeed=beforeLandingSpeed;
            currentBlock=blocker;LastBlock=blocker.name;LastBlockTop=blocker.bounds.max.y;
            LastBlockPoint=blocker.ClosestPoint(Position+BodyRotation*centre);
            Speed=0;
        }

        float FitBodyMotion(Vector3 from,Quaternion fromRotation,Vector3 to,Quaternion toRotation,Func<Collider,bool> guard,
            Dictionary<Collider,float> retreat,out Collider blocker)
        {
            const float tolerance=.001f;
            blocker=null;
            float travel=Vector3.Distance(from,to)+half.magnitude*Quaternion.Angle(fromRotation,toRotation)*Mathf.Deg2Rad;
            if(travel<.00001f)return 1;
            int slices=Mathf.Clamp(Mathf.CeilToInt(travel/.018f),1,32);
            float accepted=0;
            for(int i=1;i<=slices;i++)
            {
                float next=i/(float)slices;
                if(Fits(next,out var obstruction))
                {
                    accepted=next;
                    continue;
                }
                blocker=obstruction;
                for(int refinement=0;refinement<8;refinement++)
                {
                    float middle=(accepted+next)*.5f;
                    if(Fits(middle,out _))accepted=middle;
                    else next=middle;
                }
                return accepted;
            }
            return 1;

            bool Fits(float fraction,out Collider obstruction)
            {
                var position=Vector3.Lerp(from,to,fraction);
                var rotation=Quaternion.Slerp(fromRotation,toRotation,fraction);
                obstruction=FindBodyOverlap(position,rotation,c=>(retreat==null||!retreat.ContainsKey(c))&&guard(c),tolerance,out _);
                if(obstruction)return false;
                if(retreat==null)return true;
                foreach(var guardContact in retreat)
                {
                    if(BodyDepth(guardContact.Key,position,rotation)<=guardContact.Value+.00002f)continue;
                    obstruction=guardContact.Key;
                    return false;
                }
                return true;
            }
        }

        Dictionary<Collider,float> CollectRelaxingContacts(Vector3 position,Quaternion rotation,Vector3 retreat,Func<Collider,bool> guard)
        {
            var relaxing=new Dictionary<Collider,float>();
            var bodyCentre=position+rotation*centre;
            var extent=half+Vector3.one*.025f;
            foreach(var collider in Physics.OverlapBox(bodyCentre,extent,rotation,~0,QueryTriggerInteraction.Ignore))
            {
                if(collider==hull||!guard(collider))continue;
                float depth=BodyDepth(collider,position,rotation);
                float after=BodyDepth(collider,position+retreat,rotation);
                bool ahead=Vector3.Dot(collider.ClosestPoint(bodyCentre)-bodyCentre,retreat)<-1e-5f;
                if(after<depth-.00002f||(depth<=.00002f&&after<=.00002f&&ahead))
                    relaxing.Add(collider,depth);
            }
            return relaxing;
        }

        float BodyDepth(Collider collider,Vector3 position,Quaternion rotation)
        {
            var shape=collider.transform;
            var shapePosition=shape.position;
            var shapeRotation=shape.rotation;
            if(collider.attachedRigidbody is Rigidbody body&&body.interpolation!=RigidbodyInterpolation.None)
            {
                // The visible interpolation pose may lag the just-completed
                // substep. Query the child shape at its body's current pose.
                var transform=body.transform;
                var toPhysics=body.rotation*Quaternion.Inverse(transform.rotation);
                shapePosition=body.position+toPhysics*(shapePosition-transform.position);
                shapeRotation=toPhysics*shapeRotation;
            }
            return Physics.ComputePenetration(hull,position,rotation,collider,shapePosition,shapeRotation,out _,out float depth)?depth:0;
        }

        Vector3 ContactPoint(RaycastHit hit,Vector3 direction,Quaternion rotation)
            =>hit.distance>.0001f?hit.point:hit.collider.ClosestPoint(Position+rotation*centre+direction*half.z);

        bool BlocksDrive(Collider collider,Func<Collider,bool> bareSteel)=>
            collider!=hull&&collider.gameObject.layer!=RegisteredTankBoarding.ContactLayer&&
            (collider.gameObject.layer!=2||bareSteel?.Invoke(collider)==true);

        internal RaycastHit ProbeFixtureApproach(Vector3 from,float distance)=>
            Sweep(from,Quaternion.identity,Vector3.forward,distance,collider=>BlocksDrive(collider,IsSteelSurface));

        internal Collider FindBodyOverlap(Vector3 position,Quaternion rotation,Func<Collider,bool> qualifies,float tolerance,out float deepest)
        {
            deepest=tolerance;
            Collider overlap=null;
            foreach(var collider in Physics.OverlapBox(position+rotation*centre,half,rotation,~0,QueryTriggerInteraction.Ignore))
            {
                if(collider==hull||!qualifies(collider))continue;
                float penetration=BodyDepth(collider,position,rotation);
                if(penetration<=deepest)continue;
                deepest=penetration;
                overlap=collider;
            }
            return overlap;
        }

        RaycastHit Sweep(Vector3 origin,Quaternion rotation,Vector3 direction,float distance,Func<Collider,bool> blocks)
        {
            return Physics.BoxCastAll(origin+rotation*centre,half,direction,rotation,distance,~0,QueryTriggerInteraction.Ignore)
                .Where(hit=>blocks(hit.collider)).OrderBy(hit=>hit.distance).FirstOrDefault();
        }

        bool TryStep(RaycastHit hit,Quaternion rotation,Vector3 direction,float travel,Func<Collider,bool> blocks,out float top)
        {
            if(UnsettledMasonryPanel?.Invoke(hit.collider)==true){top=0;return false;}
            // Use live geometry for intact material and debris alike. An obstacle
            // must fit under the raised footprint and there must be room overhead.
            top=hit.collider.bounds.max.y;
            // A long ramp may have a high far end. Use the physically queried
            // point nearest the collision when the surface is inclined.
            var probe=hit.point+direction*.035f;
            probe.y=Position.y+MaxStep+.025f;
            if(hit.collider.Raycast(new Ray(probe,Vector3.down),out var face,MaxStep+.12f)&&
               face.normal.y>.40f&&face.normal.y<.995f)top=face.point.y+.013f;
            bool steelStep=IsSteelSurface?.Invoke(hit.collider)==true&&
                hit.collider.bounds.max.y<=Position.y+MaxStep;
            if(steelStep){
                // Several low, overlapping rod sections can occupy the same step.
                // Compute one support height from the actual local stack.
                var centreAtNose=Position+direction*(travel*.5f)+rotation*new Vector3(centre.x,MaxStep*.5f,centre.z);
                var zone=new Vector3(half.x,MaxStep*.5f,half.z+travel*.5f);
                foreach(var collider in Physics.OverlapBox(centreAtNose,zone,rotation,~0,QueryTriggerInteraction.Ignore)){
                    if(IsSteelSurface(collider)&&collider.bounds.max.y<=Position.y+MaxStep)
                        top=Mathf.Max(top,collider.bounds.max.y);
                }
                top=Mathf.Min(Position.y+MaxStep,top+.003f);
            }
            float rise=top-Position.y;
            if(rise<=0||rise>MaxStep)return false;
            var raised=Position+Vector3.up*rise;
            float stepTop=top;
            bool BlocksRaised(Collider collider)=>blocks(collider)&&
                (!steelStep||IsSteelSurface(collider)!=true||collider.bounds.max.y>stepTop+.002f);
            if(Sweep(Position,rotation,Vector3.up,rise,BlocksRaised).collider||
                Physics.OverlapBox(raised+rotation*centre,half,rotation,~0,QueryTriggerInteraction.Ignore).Any(BlocksRaised))
                return false;
            return !Sweep(raised,rotation,direction,travel+.025f,BlocksRaised).collider;
        }

        void AimAndFire()
        {
            var sight=fireRequested?shotAim:aim;
            var turretLocal=HasMomentum?baseTurretPosition:model.Turret.localPosition;
            var target=Quaternion.Inverse(terrainTilt)*(sight-(Position+BodyRotation*turretLocal));
            float targetYaw=Mathf.Atan2(target.x,target.z)*Mathf.Rad2Deg;
            if(target.x*target.x+target.z*target.z>.01f)
                gunYaw=Mathf.MoveTowardsAngle(gunYaw,targetYaw,170f*Dt);
            Pose();
            var bore=sight-model.Barrel.position;
            var local=model.Turret.InverseTransformDirection(bore);
            float targetPitch=Mathf.Clamp(-Mathf.Atan2(local.y,Mathf.Max(.12f,local.z))*Mathf.Rad2Deg,-32,28);
            gunPitch=Mathf.MoveTowards(gunPitch,targetPitch,125f*Dt);
            model.Barrel.localRotation=Quaternion.Euler(gunPitch,0,0);
            if(fireRequested&&Mathf.Abs(Mathf.DeltaAngle(gunYaw,targetYaw))<=1.25f&&Mathf.Abs(gunPitch-targetPitch)<=1)
            {
                fireRequested=false;
                var axis=model.Muzzle.position-model.Barrel.position;
                if(effects.Ready&&effects.Fire(model.Barrel.position,model.Muzzle.position,model.Turret.position,model.Barrel.forward)&&HasMomentum)
                    StartMomentumRecoil(axis);
            }
            if(HasMomentum)ApplyBarrelRecoil();
        }

        void Pose(bool resetHull=false)
        {
            model.Pose(Position,Heading,gunYaw,hatch*boarding.openDegrees);
            model.Root.rotation=BodyRotation;
            if(HasMomentum)PoseSuspendedBody();
            model.Barrel.localRotation=Quaternion.Euler(gunPitch,0,0);
            if(GuardImpactBody&&!resetHull)
            {
                hullBody.MovePosition(Position);
                hullBody.MoveRotation(BodyRotation);
            }
            else hull.transform.SetPositionAndRotation(Position,BodyRotation);
            turretContact.SetPositionAndRotation(model.Turret.position,model.Turret.rotation);
            hatchContact.localRotation=Quaternion.AngleAxis(hatch*boarding.openDegrees,model.HatchAxis);
            Physics.SyncTransforms();
        }
    }
}
