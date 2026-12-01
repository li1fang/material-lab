using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        internal bool ImpactDriveCandidate { get; } =
            (Array.IndexOf(Environment.GetCommandLineArgs(), "--impact-yard") >= 0 ||
             Array.IndexOf(Environment.GetCommandLineArgs(), "--material-suite") >= 0) &&
            Array.IndexOf(Environment.GetCommandLineArgs(), "--impact-original") < 0;

        internal float ContactFollowSpeedMps { get; private set; }
        internal float ImpactReserveNs { get; private set; }
        internal float ImpactReservePaidNs { get; private set; }
        Specimen.Piece[] carriedBricks=Array.Empty<Specimen.Piece>();
        Vector3 carriedDirection;
        float panelSpeed;

        void ResetPanelTravel(){panelSpeed=0;carriedBricks=Array.Empty<Specimen.Piece>();}

        void PreparePanelTravel()
        {
            if(panelSpeed<=0)return;
            if(lever<=0||serviceBrake||!Driving||Vector3.Dot(Root.forward,carriedDirection)<.85f){
                ResetPanelTravel();return;
            }
            panelSpeed=Mathf.MoveTowards(panelSpeed,0,1.8f*Dt);
            if(panelSpeed>Mathf.Abs(Speed))QueueImpactRetry(panelSpeed);
        }

        bool FollowPanel(RaycastHit hit,Vector3 direction,float requested)
        {
            if(panelSpeed<=0||!hit.collider||Vector3.Dot(direction,carriedDirection)<.85f)return false;
            var blocker=hit.collider.attachedRigidbody;
            if(!blocker||blocker.isKinematic||!carriedBricks.Any(p=>p.Group==blocker))return false;
            var distance=Mathf.Min(panelSpeed*Dt,Mathf.Max(0,requested-hit.distance+.022f));
            if(distance<.001f)return false;
            // Once a seam opens, proximity is evaluated on each new body. Debris
            // outside this actual nose sweep is free to rotate, fall and separate.
            var nose=Position+BodyRotation*(centre+Vector3.forward*half.z);
            var nearby=new HashSet<Rigidbody>{blocker};
            var extent=new Vector3(half.x,half.y,.022f+distance*.5f);
            foreach(var shape in Physics.OverlapBox(nose+direction*distance*.5f,extent,BodyRotation,~0,QueryTriggerInteraction.Ignore)){
                var body=shape.attachedRigidbody;
                if(body&&!body.isKinematic)nearby.Add(body);
            }
            var parts=carriedBricks.Where(p=>p.Group&&nearby.Contains(p.Group)).ToArray();
            var bodies=parts.Select(p=>p.Group).Distinct().ToArray();
            var moved=AdvanceContactIsland(parts,bodies,direction,distance);
            if(moved<.0001f){ResetPanelTravel();return false;}
            return true;
        }
        // Charge the already-released assembly and the chassis to one post-contact
        // speed. Static or still-supported pieces never enter this exchange.
        internal void ShareReleasedPanelMotion(Specimen.Piece[] released,Vector3 drive,float urgency)
        {
            if(availableImpulse<=0 || urgency<=0)return;
            var bodies=released.Select(p=>p.Group).Distinct().ToArray();
            float mass=0, momentum=0;
            foreach(var body in bodies){
                mass+=body.mass;
                momentum+=body.mass*Vector3.Dot(body.linearVelocity,drive);
            }
            float shared=Mathf.Max(0,(availableImpulse+momentum)/(ContactMassKg+mass));
            float demand=0;
            foreach(var body in bodies)
                demand+=body.mass*Mathf.Max(0,shared-Vector3.Dot(body.linearVelocity,drive));
            if(demand<=0)return;
            float ratio=Mathf.Min(1,availableImpulse/demand)*urgency;
            carriedBricks=released;
            carriedDirection=drive;
            panelSpeed=shared*urgency;
            float travelled=AdvanceContactIsland(released,bodies,drive,shared*Dt*urgency);
            if(recordIsland)Debug.Log($"IMPACT_RELEASE bodies={bodies.Length} halves={released.Length} shared={shared:F3} advance={travelled:F4}");
            foreach(var body in bodies){
                float payment=ratio*body.mass*Mathf.Max(0,shared-Vector3.Dot(body.linearVelocity,drive));
                body.AddForce(drive*payment,ForceMode.Impulse);
                availableImpulse-=payment;
                ImpactReservePaidNs+=payment;
            }
        }

        readonly bool recordIsland=Array.IndexOf(Environment.GetCommandLineArgs(),"--impact-proof")>=0;

        // Resolve the freed contact island before sweeping the kinematic chassis.
        // Validate all convex parts along the displacement, including the ground and
        // the other standing bricks. An existing overlap may only relax.
        float AdvanceContactIsland(Specimen.Piece[] parts,Rigidbody[] bodies,Vector3 drive,float distance)
        {
            Physics.SyncTransforms();
            var members=new HashSet<Rigidbody>(bodies);
            var hulls=parts.SelectMany(p=>p.BrickShapes).Where(s=>s&&s.enabled).ToArray();
            var checks=new List<(MeshCollider a,Collider b,float initial)>();
            foreach(var shape in hulls){
                var bounds=shape.bounds;
                var delta=drive*distance;
                var pad=new Vector3(Mathf.Abs(delta.x),Mathf.Abs(delta.y),Mathf.Abs(delta.z))*.5f;
                foreach(var other in Physics.OverlapBox(bounds.center+delta*.5f,bounds.extents+pad,Quaternion.identity,~0,QueryTriggerInteraction.Ignore)){
                    if(other.attachedRigidbody&&members.Contains(other.attachedRigidbody))continue;
                    var t=shape.transform;var o=other.transform;
                    Physics.ComputePenetration(shape,t.position,t.rotation,other,o.position,o.rotation,out _,out float initial);
                    checks.Add((shape,other,initial));
                }
            }
            float allowed=0;
            int steps=Mathf.Max(1,Mathf.CeilToInt(distance/.012f));
            for(int i=1;i<=steps;i++){
                float offset=distance*i/steps;
                bool clear=true;
                foreach(var pair in checks){
                    var t=pair.a.transform;var o=pair.b.transform;
                    if(Physics.ComputePenetration(pair.a,t.position+drive*offset,t.rotation,pair.b,o.position,o.rotation,out _,out float depth)
                        && depth>Mathf.Max(.0005f,pair.initial+.0001f)){clear=false;break;}
                }
                if(!clear)break;
                allowed=offset;
            }
            if(allowed>0){
                foreach(var body in bodies){body.position+=drive*allowed;body.WakeUp();}
                Physics.SyncTransforms();
            }
            return allowed;
        }

        struct ContactAnchor
        {
            internal Collider shape;
            internal Vector3 localPoint, worldPoint;
        }

        ContactAnchor following;
        Vector3 followDirection;
        float retainedDriveSpeed, availableImpulse;

        // Track the actual struck point. Rotation can move the nose contact even
        // when the body's centre is stationary. Use the solver pose for a free body.
        static Vector3 SolverPoint(Collider shape, Vector3 localPoint)
        {
            var world = shape.transform.TransformPoint(localPoint);
            var body = shape.attachedRigidbody;
            return body && !body.isKinematic
                ? body.position + body.rotation * Quaternion.Inverse(body.transform.rotation) *
                    (world - body.transform.position)
                : world;
        }

        static ContactAnchor SampleAnchor(Collider shape, Vector3 point)
        {
            var local = shape.transform.InverseTransformPoint(point);
            return new ContactAnchor { shape = shape, localPoint = local, worldPoint = SolverPoint(shape, local) };
        }

        void ClearContactFollow()
        {
            following = default;
            retainedDriveSpeed = ContactFollowSpeedMps = availableImpulse = ImpactReserveNs = 0;
        }

        void BeginImpactReserve(float impulse, float urgency)
        {
            // The incoming chassis has a finite simulated mass. The original
            // multi-point impact has already spent its entire allowance.
            ImpactReservePaidNs = 0;
            availableImpulse = Mathf.Max(0, ContactMassKg * Mathf.Abs(Speed) - impulse) * urgency;
        }

        static float InverseMassAtPoint(Rigidbody body, Vector3 point, Vector3 axis)
        {
            var frame = body.rotation * body.inertiaTensorRotation;
            var twist = Quaternion.Inverse(frame) * Vector3.Cross(point - body.worldCenterOfMass, axis);
            var inertia = body.inertiaTensor;
            float angular = (inertia.x > 0 ? twist.x * twist.x / inertia.x : 0) +
                            (inertia.y > 0 ? twist.y * twist.y / inertia.y : 0) +
                            (inertia.z > 0 ? twist.z * twist.z / inertia.z : 0);
            return 1f / body.mass + angular;
        }

        Vector3 ContactDriveImpulse(Collider blocker, Vector3 point, Vector3 outward, Vector3 forward, float motor)
        {
            var drive = forward * motor;
            var body = blocker.attachedRigidbody;
            if (availableImpulse <= 0 || !body || body.isKinematic || Speed * lever <= 0) return drive;
            var axis = -outward.normalized;
            float facing = Vector3.Dot(forward, axis);
            if (facing <= 0) return drive;
            float closing = Mathf.Abs(Speed) * facing - Vector3.Dot(body.GetPointVelocity(point), axis);
            if (closing <= 0) return drive;
            float inverseMass = facing * facing / ContactMassKg + InverseMassAtPoint(body, point, axis);
            // The motor already contributes to this same contact. Relative normal
            // speed, rotational inertia and the remaining budget bound any addition.
            float payment = Mathf.Clamp(closing / inverseMass - motor * facing, 0, availableImpulse);
            availableImpulse -= payment;
            ImpactReservePaidNs += payment;
            return drive + axis * payment;
        }

        void RememberBlock(ContactAnchor anchor, Vector3 direction)
        {
            following = anchor;
            followDirection = direction;
            ImpactReserveNs = availableImpulse;
            retainedDriveSpeed = Mathf.Sign(Speed) *
                Mathf.Min(Mathf.Abs(Speed), availableImpulse / ContactMassKg);
        }

        void ResumeAtMovingContact()
        {
            float previous = retainedDriveSpeed;
            float reserve = ImpactReserveNs;
            var anchor = following;
            ClearContactFollow();
            if (previous * lever <= 0 || serviceBrake) return;

            float followingSpeed = Mathf.Abs(previous);
            if (anchor.shape && anchor.shape.enabled && anchor.shape.gameObject.activeInHierarchy)
            {
                var point = SolverPoint(anchor.shape, anchor.localPoint);
                var body = anchor.shape.attachedRigidbody;
                if (!body || body.isKinematic)
                {
                    float leaving = Vector3.Dot(point - anchor.worldPoint, followDirection) / Dt;
                    followingSpeed = Mathf.Min(followingSpeed, Mathf.Max(0, leaving));
                }
            }
            // Even if the struck shape disappeared, next tick's ordinary sweep
            // and clearance guard still constrain the entire requested displacement.
            ContactFollowSpeedMps = Mathf.Sign(previous) * followingSpeed;
            if (followingSpeed > 0)
            {
                availableImpulse = Mathf.Min(reserve, followingSpeed * ContactMassKg);
                QueueImpactRetry(ContactFollowSpeedMps);
            }
        }
    }
}
