using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    internal readonly struct GroundPushContact
    {
        internal readonly Collider Collider;
        internal readonly Vector3 Point,Impulse;
        internal readonly bool IsImpact;
        internal readonly float Urgency;

        internal GroundPushContact(Collider collider,Vector3 point,Vector3 impulse,bool impact=false,float urgency=0)
        {
            Collider=collider;Point=point;Impulse=impulse;
            IsImpact=impact;Urgency=urgency;
        }

        internal GroundPushContact(Collider collider,Vector3 point,Vector3 direction,int level,float approachSpeed)
        {
            Collider=collider;
            Point=point;
            float dial=Mathf.Clamp01((level-1)/9f);
            float collisionImpulse=approachSpeed*Mathf.Lerp(.42f,1.65f,dial);
            float motorImpulse=Mathf.Lerp(24f,191f,dial)*GroundWalker.Step;
            Impulse=direction*(collisionImpulse+motorImpulse);
            IsImpact=false;Urgency=0;
        }
    }

    public sealed partial class GroundLab
    {
        // Older specimens can take a scalar hit. All such ports use the same
        // batch interval and conversion from the contact motor's impulse.
        const int PushTicksPerBatch=5;
        const float FullPushDose=35f;
        object pushOwner;
        Material pushMarkPaint;
        Collider pendingPushCollider;
        Vector3 pendingImpulse,pendingPoint;
        int pendingTicks;
        readonly Dictionary<int,(Collider collider,Specimen.Piece piece,Vector3 point,Vector3 impulse,
            Vector3 pendingForceImpulse,float weight)> masonryDoses=new();
        float masonryDoseWeight;
        System.Action<Specimen.Piece,Vector3,Vector3> observeMasonryPush;
        readonly Collider[] nearChassisFragments=new Collider[256];
        float masonryPreSolvePenetrationM;

        void SimulateMasonryPhysics(float seconds,System.Action<float> afterSubstep=null)
        {
            const float safeTravelM=.0035f;
            const int maxSubsteps=20;
            int steps=1;
            var hull=vehicle.ChassisCollider;
            var chassis=hull.attachedRigidbody;
            var from=chassis.position;
            var fromRotation=chassis.rotation;
            var to=vehicle.Position;
            var toRotation=vehicle.Root.rotation;
            if(vehicle.Driving){
                Physics.SyncTransforms();
                float chassisTravel=Vector3.Distance(from,to)+Quaternion.Angle(fromRotation,toRotation)*Mathf.Deg2Rad*hull.size.magnitude*.5f;
                int contacts=Physics.OverlapBoxNonAlloc(from+fromRotation*hull.center,
                    hull.size*.5f+Vector3.one*(.24f+chassisTravel),nearChassisFragments,fromRotation,~0,QueryTriggerInteraction.Ignore);
                float fragmentTravel=0;
                for(int i=0;i<contacts;i++){
                    var collider=nearChassisFragments[i];
                    var body=collider.attachedRigidbody;
                    if(!body||body.isKinematic||body.IsSleeping()||(!((impactYard||factoryImpact)&&vehicle.UseSteelBearing?.Invoke()==true&&vehicle.IsSteelSurface(collider))&&(!TryPiece(collider,out var piece)||piece.Brick==null)))continue;
                    var bounds=collider.bounds;
                    float radius=Vector3.Distance(bounds.center,body.worldCenterOfMass)+bounds.extents.magnitude;
                    float travel=(body.linearVelocity.magnitude+body.angularVelocity.magnitude*radius)*seconds+
                        .5f*Physics.gravity.magnitude*seconds*seconds;
                    fragmentTravel=Mathf.Max(fragmentTravel,travel);
                }
                if(fragmentTravel>0)steps=Mathf.Clamp(Mathf.CeilToInt((fragmentTravel+chassisTravel)/safeTravelM),1,maxSubsteps);
                if(contacts==nearChassisFragments.Length)steps=maxSubsteps;
                System.Array.Clear(nearChassisFragments,0,contacts);
            }
            float substep=seconds/steps;
            for(int i=1;i<=steps;i++){
                if(steps>1){
                    float fraction=(float)i/steps;
                    chassis.MovePosition(Vector3.Lerp(from,to,fraction));
                    chassis.MoveRotation(Quaternion.Slerp(fromRotation,toRotation,fraction));
                }
                ConcreteContactPhysics.Step(substep);
                if((impactYard||factoryImpact)&&steel.UseLooseRodResistance)steel.SettleReleasedSteel(vehicle);
                masonryPreSolvePenetrationM=vehicle.Driving?ResolveMasonryChassisContact(hull,chassis):0;
                if((impactYard||factoryImpact) && !impactOriginal){var shift=vehicle.ResolveImpactSteelContact(true);from+=shift;to+=shift;}
                afterSubstep?.Invoke(substep);
            }
        }

        float ResolveMasonryChassisContact(BoxCollider hull,Rigidbody chassis)
        {
            const float contactLimit=.004f, contactSlop=.001f;
            float correction=0;
            var position=chassis.position;
            var rotation=chassis.rotation;
            for(int pass=0;pass<4;pass++){
                int count=Physics.OverlapBoxNonAlloc(position+rotation*hull.center,hull.size*.5f,
                    nearChassisFragments,rotation,~0,QueryTriggerInteraction.Ignore);
                Rigidbody deepestBody=null;
                Vector3 outward=Vector3.zero;
                float deepest=contactLimit;
                for(int i=0;i<count;i++){
                    var collider=nearChassisFragments[i];
                    var body=collider.attachedRigidbody;
                    if(!body||body.isKinematic||!TryPiece(collider,out var piece)||piece.Brick==null)continue;
                    // Move the real compound body along the constraint's separating normal.
                    var physical=body.rotation*Quaternion.Inverse(body.transform.rotation);
                    var shape=collider.transform;
                    var shapeAt=body.position+physical*(shape.position-body.transform.position);
                    if(!Physics.ComputePenetration(collider,shapeAt,physical*shape.rotation,
                        hull,position,rotation,out var normal,out float depth)||depth<=deepest)continue;
                    deepestBody=body;outward=normal;deepest=depth;
                }
                System.Array.Clear(nearChassisFragments,0,count);
                if(!deepestBody)break;
                float displacement=Mathf.Min(.024f,deepest-contactSlop);
                deepestBody.position+=outward*displacement;
                var velocity=deepestBody.linearVelocity;
                float inward=Vector3.Dot(velocity-chassis.linearVelocity,outward);
                if(inward<0)deepestBody.linearVelocity=velocity-outward*inward;
                deepestBody.WakeUp();
                correction=Mathf.Max(correction,deepest);
                Physics.SyncTransforms();
            }
            return correction;
        }

        void RoutePush(GroundPushContact contact)=>QueuePush(contact,false);

        void RouteVehicleImpact(IReadOnlyList<GroundPushContact> patch,float urgency)
        {
            DeliverPushDose();
            var concrete=new Dictionary<(Specimen material,Rigidbody body),List<ConcreteContact>>();
            foreach(var point in patch){
                var contact=new GroundPushContact(point.Collider,point.Point,point.Impulse,true,urgency);
                InspectCrushPush(contact);
                ObserveWallTrialContact(contact);
                if(TryPiece(contact.Collider,out var piece)&&piece.Owner.IsConcrete){
                    var key=(piece.Owner,piece.Group);
                    if(!concrete.TryGetValue(key,out var contacts))concrete.Add(key,contacts=new List<ConcreteContact>());
                    contacts.Add(new ConcreteContact(piece,contact.Point,contact.Impulse.normalized,
                        contact.Impulse.magnitude,vehicle.ImpactClosingSpeed));
                    continue;
                }
                QueuePush(contact,true);
            }
            DeliverPushDose(urgency);
            foreach(var entry in concrete){
                var body=entry.Key.body;
                entry.Key.material.ApplyContactImpact(entry.Value,vehicle.ChassisCollider.attachedRigidbody.mass,
                    body?body.mass:float.PositiveInfinity,vehicle.Version);
                foreach(var contact in entry.Value)
                    if(contact.Piece.Group)contact.Piece.Group.AddForceAtPosition(contact.Direction*contact.Impulse,contact.Point,ForceMode.Impulse);
            }
        }

        void QueuePush(GroundPushContact contact,bool wholePatch)
        {
            var collider=contact.Collider;
            if(candidate&&CandidatePierHit(collider,contact.Point,contact.Impulse.normalized,PushDoseStrength(contact.Impulse.magnitude)))return;
            var body=collider.attachedRigidbody;
            GroundCollection.Entry sample=null;
            Specimen.Piece piece=null;
            object owner=null;
            if(TrySample(collider,out sample))owner=sample;
            else if(TryPiece(collider,out piece)){
                owner=piece.Owner;
                piece.Owner.TouchMasonryForPush(piece,FixtureTime);
            }
            else if(TryRebarContact(collider,contact.Point,out var rebar))owner=rebar.Piece.Owner;

            bool masonry=piece?.Brick!=null;
            bool free=body&&!body.isKinematic;
            if(free&&!masonry){
                FlushPush();
                if((impactYard||factoryImpact)&&steel.UseLooseRodResistance&&body.GetComponent<LooseRodRest>())
                    vehicle.PushReleasedRod(body,contact.Impulse,contact.Point);
                else body.AddForceAtPosition(contact.Impulse,contact.Point,ForceMode.Impulse);
                if(sample!=null)MarkPushed(sample.Id);
                return;
            }
            if(owner==null){
                FlushPush();
                return;
            }

            // A newly contacted surface gets its first impulse immediately. The
            // continuous load thereafter is batched without scaling for a target.
            bool starting=owner!=pushOwner;
            if(starting)FlushPush();
            pushOwner=owner;
            pendingPushCollider=collider;
            pendingPoint=contact.Point;
            pendingImpulse+=contact.Impulse;
            bool doseReady=!wholePatch&&(starting||pendingTicks+1>=PushTicksPerBatch);
            if(masonry){
                int id=piece.Owner.PushTargetId(piece);
                masonryDoses.TryGetValue(id,out var dose);
                float weight=contact.Impulse.magnitude;
                // Keep the ongoing rigidbody push immediate, and settle its mortar on
                // the same load clock as mounted masonry. The last contact is sent
                // after any split so it reaches the actual resulting body.
                bool applyNow=free&&!wholePatch&&!doseReady;
                if(applyNow)body.AddForceAtPosition(contact.Impulse,contact.Point,ForceMode.Impulse);
                masonryDoses[id]=(collider,piece,contact.Point,dose.impulse+contact.Impulse,
                    dose.pendingForceImpulse+(applyNow?Vector3.zero:contact.Impulse),dose.weight+weight);
                masonryDoseWeight+=weight;
            }
            pendingTicks++;
            if(doseReady)DeliverPushDose();
        }

        void FlushPush()
        {
            DeliverPushDose();
            pushOwner=null;
        }

        void ClearPush()
        {
            pushOwner=null;
            pendingPushCollider=null;
            pendingImpulse=Vector3.zero;
            pendingTicks=0;
            masonryDoses.Clear();
            masonryDoseWeight=0;
        }

        void DeliverPushDose(float urgency=0)
        {
            if(pendingTicks==0)return;
            var collider=pendingPushCollider;
            var impulse=pendingImpulse;
            var point=pendingPoint;
            pendingPushCollider=null;
            pendingImpulse=Vector3.zero;
            pendingTicks=0;
            if(masonryDoses.Count>0){
                // Convert the batch once so splitting it across contacts grants no extra hit work.
                float work=Specimen.StrikeWork(PushDoseStrength(impulse.magnitude));
                Specimen masonry=null;
                bool coherent=false;
                if(urgency>0&&masonryDoses.Count>=3){
                    var loaded=new List<Specimen.Piece>(masonryDoses.Count);
                    var centre=Vector3.zero;
                    float total=0;
                    foreach(var dose in masonryDoses.Values)
                        if(dose.collider&&dose.collider.enabled&&dose.collider.gameObject.activeInHierarchy&&dose.impulse.sqrMagnitude>=.0001f){
                            loaded.Add(dose.piece);
                            centre+=dose.point*dose.weight;
                            total+=dose.weight;
                        }
                    coherent=total>0&&loaded[0].Owner.YieldDrivenMasonryPanel(loaded,centre/total,impulse,work,urgency);
                }
                foreach(var dose in masonryDoses.Values){
                    if(!dose.collider||!dose.collider.enabled||!dose.collider.gameObject.activeInHierarchy||
                        dose.impulse.sqrMagnitude<.0001f)continue;
                    var piece=dose.piece;
                    observeMasonryPush?.Invoke(piece,dose.point,dose.impulse);
                    masonry=piece.Owner;
                    if(!coherent){
                        var oldBody=piece.Group;
                        int broken=masonry.LoadMasonryPush(piece,dose.point,dose.impulse.normalized,work*(dose.weight/masonryDoseWeight),urgency);
                        if(oldBody&&broken>0)ObserveDetachedMortarCut(piece,broken,oldBody.mass);
                    }
                    inspected=piece;status=masonry.Root.name;
                }
                // One resolution pass, then give each newly freed group its own contact impulses.
                masonry?.ResolveMasonryPush();
                foreach(var dose in masonryDoses.Values)
                    if(dose.piece.Group&&dose.collider&&dose.collider.enabled&&dose.collider.gameObject.activeInHierarchy&&
                        dose.pendingForceImpulse.sqrMagnitude>=.0001f)
                        dose.piece.Group.AddForceAtPosition(dose.pendingForceImpulse,dose.point,ForceMode.Impulse);
                masonryDoses.Clear();
                masonryDoseWeight=0;
                return;
            }
            if(!collider||!collider.enabled||!collider.gameObject.activeInHierarchy||impulse.sqrMagnitude<.0001f)return;
            var direction=impulse.normalized;
            float force=Mathf.Clamp01(impulse.magnitude/FullPushDose);
            int strength=PushDoseStrength(impulse.magnitude);

            if(TrySample(collider,out var sample)){
                sample.Impact?.Invoke(sample.Root.InverseTransformPoint(point),direction,force,FixtureTime);
                MarkPushed(sample.Id);
            }
            else if(TryPiece(collider,out var piece)){
                piece.Owner.Strike(piece,point,direction,strength,shotImpulse:false);
                if(piece.Group)piece.Group.AddForceAtPosition(impulse,point,ForceMode.Impulse);
                inspected=piece;status=piece.Owner.Root.name;
            }
            else if(TryRebarContact(collider,point,out var rod)){
                var specimen=rod.Piece.Owner;
                specimen.StrikeStrand(rod,direction,strength);
                if(rod.Piece.Group){
                    if((impactYard||factoryImpact)&&specimen.UseLooseRodResistance)vehicle.PushReleasedRod(rod.Piece.Group,impulse,point);
                    else rod.Piece.Group.AddForceAtPosition(impulse,point,ForceMode.Impulse);
                }
                inspected=rod.Piece;status=specimen.Root.name;
            }
        }

        static int PushDoseStrength(float impulse)=>Mathf.Max(1,Mathf.RoundToInt(Mathf.Clamp01(impulse/FullPushDose)*34));

        void MarkPushed(string label)
        {
            status=label;
            inspected=null;
        }

        void AddPushMarks()
        {
            if(!pushMarkPaint)pushMarkPaint=Paint("E1DEBF");
            foreach(var entry in collection.Entries){
                if(entry.Zone!="brick")continue;
                var position=entry.Root.position;
                var mark=new Vector3(position.x,.006f,position.z-.115f-.32f-2.5f);
                Shape(PrimitiveType.Cube,mark,new Vector3(.74f,.006f,.045f),pushMarkPaint,false,field).name="Push start "+entry.Id;
            }
        }
    }
}
