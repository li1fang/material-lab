using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        internal Matrix4x4 ImpactBoxPose=>Matrix4x4.TRS(Position,BodyRotation,Vector3.one);
        internal Transform ImpactSteelAssembly {get;set;}

        bool YardStrand(Collider shape)=>shape is CapsuleCollider && shape.transform.IsChildOf(ImpactSteelAssembly);

        // Resolve a detached rod at the physical contact, including its spin.
        // A light broken end can have a large tip velocity even with a still centre.
        static void ReleaseRodContact(Rigidbody body,Vector3 point,Vector3 normal,Vector3 hullVelocity)
        {
            float closing=Vector3.Dot(body.GetPointVelocity(point)-hullVelocity,normal);
            if(closing<=0)return;
            var impulse=-normal*(closing/InverseMassAtPoint(body,point,normal));
            body.linearVelocity+=impulse/body.mass;
            var axes=body.rotation*body.inertiaTensorRotation;
            var torque=Quaternion.Inverse(axes)*Vector3.Cross(point-body.worldCenterOfMass,impulse);
            var inertia=body.inertiaTensor;
            for(int i=0;i<3;i++)torque[i]=inertia[i]>1e-7f?torque[i]/inertia[i]:0;
            body.angularVelocity+=axes*torque;
        }

        internal Vector3 ResolveImpactSteelContact(bool physical)
        {
            if(!ImpactSteelAssembly||!Driving)return Vector3.zero;
            var at=physical?PhysicsBodyPosition:Position;
            var rotation=physical?PhysicsBodyRotation:BodyRotation;
            var delta=Vector3.zero;
            for(int pass=0;pass<12;pass++){
                float worst=.001f;
                Vector3 normal=default,point=default;
                Rigidbody loose=null;
                foreach(var shape in Physics.OverlapBox(at+rotation*centre,half,rotation,~0,QueryTriggerInteraction.Ignore)){
                    if(!YardStrand(shape))continue;
                    var t=shape.transform;
                    var p=t.position;
                    var q=t.rotation;
                    var body=shape.attachedRigidbody;
                    if(body&&body.interpolation!=RigidbodyInterpolation.None){
                        var toPhysics=body.rotation*Quaternion.Inverse(body.transform.rotation);
                        p=body.position+toPhysics*(p-body.transform.position);
                        q=toPhysics*q;
                    }
                    if(!Physics.ComputePenetration(hull,at,rotation,shape,p,q,out var push,out float depth)||depth<=worst)continue;
                    worst=depth;normal=push;loose=body&&!body.isKinematic?body:null;
                    point=shape.ClosestPoint(at+rotation*centre);
                }
                if(worst<=.001f)break;
                var separate=normal*Mathf.Min(.03f,worst-.0005f);
                if(loose){
                    if(UseSteelBearing?.Invoke()==true){
                        ReleaseRodContact(loose,point,normal,hullBody.GetPointVelocity(point));
                        separate=normal*(worst-.0005f);
                    }
                    loose.position-=separate;
                    if(UseSteelBearing?.Invoke()!=true){
                        var v=loose.linearVelocity;
                        float closing=Vector3.Dot(v-hullBody.linearVelocity,normal);
                        if(closing>0)loose.linearVelocity=v-normal*closing;
                    }
                    loose.WakeUp();
                }else{
                    var trial=at+separate;
                    bool obstructed=false;
                    foreach(var other in Physics.OverlapBox(trial+rotation*centre,half,rotation,~0,QueryTriggerInteraction.Ignore)){
                        if(other==hull||YardStrand(other)||!BlocksDrive(other,IsSteelSurface))continue;
                        if(BodyDepth(other,trial,rotation)>Mathf.Max(.001f,BodyDepth(other,at,rotation))+.00005f){
                            obstructed=true;break;
                        }
                    }
                    if(obstructed)break;
                    at=trial;delta+=separate;
                    Position+=separate;
                    if(physical){
                        hullBody.position+=separate;
                        model.Root.position+=separate;
                        turretContact.position+=separate;
                    }
                }
                Physics.SyncTransforms();
            }
            return delta;
        }
    }

    public sealed partial class GroundLab
    {
        // The nose sweep already measured the contact positions and split one impulse.
        // Resolve the rods from that immutable contact patch before any of them bend.
        void RouteImpactYardPatch(IReadOnlyList<GroundPushContact> patch,float urgency)
        {
            RouteImpactPatchMaterials(patch,urgency);
            if(!impactPointPressure&&vehicle.UseSteelBearing?.Invoke()==true&&
               patch.Any(item=>item.Collider&&item.Collider.transform.IsChildOf(steel.Root))){
                // A resweep also sees the kinematic body's current physics pose
                // until its queued forward pose is committed.
                Physics.SyncTransforms();
                vehicle.ResolveImpactSteelContact(true);
            }
        }

        void RouteImpactPatchMaterials(IReadOnlyList<GroundPushContact> patch,float urgency)
        {
            if(impactOriginal){RouteVehicleImpact(patch,urgency);return;}
            var rods=new List<(GroundPushContact contact,Specimen.StrandHit hit)>();
            foreach(var contact in patch){
                if(contact.Collider&&contact.Collider.transform.IsChildOf(steel.Root)&&
                   !contact.Collider.attachedRigidbody&&steel.TryContactStrand(contact.Collider,contact.Point,out var rod))
                    rods.Add((contact,rod));
            }
            if(rods.Count==0){
                if(impactPrevious||previousWallContact||urgency<=0){RouteVehicleImpact(patch,urgency);return;}
                var struck=new List<Specimen.Piece>();
                Vector3 thrust=Vector3.zero;
                foreach(var contact in patch){
                    if(TryPiece(contact.Collider,out var piece)&&piece.Owner.IsSoftMasonry&&!piece.Group){
                        struck.Add(piece);thrust+=contact.Impulse;
                    }
                }
                var mounted=struck.Count>0?struck.Select(p=>p.Owner).Distinct().SelectMany(owner=>owner.Pieces).Where(p=>!p.Group).ToArray():null;
                RouteVehicleImpact(patch,urgency);
                if(struck.Count>0&&thrust.sqrMagnitude>.0001f){
                    var touchedBodies=struck.Select(p=>p.Group).Where(body=>body&&!body.isKinematic).ToHashSet();
                    var released=mounted.Where(p=>p.Group&&touchedBodies.Contains(p.Group)).ToArray();
                    if(released.Length>0)
                        vehicle.ShareReleasedPanelMotion(released,thrust.normalized,urgency);
                }
                return;
            }
            var steelShapes=rods.Select(item=>item.contact.Collider).ToHashSet();
            RouteVehicleImpact(patch.Where(item=>!steelShapes.Contains(item.Collider)).ToArray(),urgency);
            float total=rods.Sum(item=>item.contact.Impulse.magnitude);
            if(total<=0)return;
            int strength=PushDoseStrength(total);
            foreach(var group in rods.GroupBy(x=>(x.hit.BarId,x.hit.Segment))){
                var first=group.First().hit;
                float weight=group.Sum(x=>x.contact.Impulse.magnitude);
                if(weight<=0)continue;
                var thrust=group.Aggregate(Vector3.zero,(sum,x)=>sum+x.contact.Impulse);
                var at=group.Aggregate(Vector3.zero,(sum,x)=>sum+x.contact.Point*x.contact.Impulse.magnitude)/weight;
                var hit=new Specimen.StrandHit(first.BarId,first.FaceId,first.Piece,first.Segment,at,0);
                steel.StrikeStrand(hit,thrust.normalized,strength,weight/total);
                if(hit.Piece.Group){
                    if(steel.UseLooseRodResistance)vehicle.PushReleasedRod(hit.Piece.Group,thrust,at);
                    else hit.Piece.Group.AddForceAtPosition(thrust,at,ForceMode.Impulse);
                }
            }
        }
    }

    internal sealed partial class Specimen
    {
        internal GroundVehicle ImpactSteelVehicle {get;set;}

        // Project a bent rod's centreline outside the moving chassis, alongside
        // the existing length, crossing, anchor and floor constraints.
        readonly struct ImpactRodObstacle
        {
            readonly Matrix4x4 toBox,fromBox,worldToBox;
            readonly Vector3 extent;
            internal ImpactRodObstacle(Specimen material,GroundVehicle vehicle)
            {
                var hull=vehicle.ChassisCollider;
                var world=vehicle.ImpactBoxPose*Matrix4x4.Translate(hull.center);
                worldToBox=world.inverse;
                toBox=world.inverse*material.Root.localToWorldMatrix;
                fromBox=material.Root.worldToLocalMatrix*world;
                extent=hull.size*.5f+Vector3.one*(material.RodWidth*.5f+.001f);
            }

            internal void Separate(RebarEdge[] edges)
            {
                foreach(var edge in edges){
                    if(edge.Tie||edge.Cut)continue;
                    float wa=edge.A.Fixed?0:edge.A.Mobility,wb=edge.B.Fixed?0:edge.B.Mobility;
                    if(wa+wb<=.00001f)continue;
                    var a=toBox.MultiplyPoint3x4(edge.A.Solved);
                    var b=toBox.MultiplyPoint3x4(edge.B.Solved);
                    var line=b-a;
                    float enter=0,leave=1;
                    for(int axis=0;axis<3;axis++){
                        if(Mathf.Abs(line[axis])<.000001f){
                            if(Mathf.Abs(a[axis])>=extent[axis]){leave=-1;break;}
                        }else{
                            float lo=(-extent[axis]-a[axis])/line[axis],hi=(extent[axis]-a[axis])/line[axis];
                            enter=Mathf.Max(enter,Mathf.Min(lo,hi));leave=Mathf.Min(leave,Mathf.Max(lo,hi));
                            if(enter>=leave)break;
                        }
                    }
                    if(enter>=leave)continue;
                    float u=Mathf.Clamp(-Vector3.Dot(a,line)/Mathf.Max(1e-8f,line.sqrMagnitude),enter,leave);
                    // Sample strictly inside when the segment merely enters the box near an end.
                    u=Mathf.Lerp(u,(enter+leave)*.5f,.1f);
                    var p=a+u*line;
                    int face=0;
                    for(int k=1;k<3;k++)
                        if(extent[k]-Mathf.Abs(p[k])<extent[face]-Mathf.Abs(p[face]))face=k;
                    float depth=extent[face]-Mathf.Abs(p[face]);
                    if(depth<=0)continue;
                    var delta=Vector3.zero;
                    delta[face]=Mathf.Sign(p[face])*depth;
                    float v=1-u;
                    float norm=wa*v*v+wb*u*u;
                    if(norm<.00001f)continue;
                    var correction=fromBox.MultiplyVector(delta)/norm;
                    edge.A.Solved+=correction*(wa*v);
                    edge.B.Solved+=correction*(wb*u);
                }
            }

            internal void SeparateTips(List<(Joint face,BarSpan bar)> bars)
            {
                foreach(var entry in bars){
                    var bar=entry.bar;
                    if(!bar.Broken || bar.CutIndex<0)continue;
                    int cut=bar.CutIndex;
                    KeepOutside(bar.Path[cut],bar.Path[cut+1],bar.BrokenA);
                    KeepOutside(bar.Path[cut+1],bar.Path[cut],bar.BrokenB);
                }
            }

            void KeepOutside(RebarNode root,RebarNode opposite,SteelEnd end)
            {
                if(root.Mobility<=0 || root.Fixed || end?.Loose==true)return;
                var a=toBox.MultiplyPoint3x4(root.Solved);
                Vector3 offset;
                if(end!=null){
                    var delta=end.Tip-end.Root.TransformPoint(end.Knots[^2]);
                    offset=worldToBox.MultiplyVector(delta);
                }else{
                    offset=toBox.MultiplyVector((opposite.Solved-root.Solved).normalized *
                         Vector3.Distance(root.Rest,opposite.Rest)*.5f);
                }
                var b=a+offset;
                float best=float.PositiveInfinity;
                Vector3 shift=default;
                float enter=0,leave=1;
                for(int k=0;k<3;k++){
                    if(Mathf.Abs(offset[k])<.000001f){
                        if(Mathf.Abs(a[k])>=extent[k])return;
                    }else{
                        float u=(-extent[k]-a[k])/offset[k],v=(extent[k]-a[k])/offset[k];
                        enter=Mathf.Max(enter,Mathf.Min(u,v));leave=Mathf.Min(leave,Mathf.Max(u,v));
                        if(enter>=leave)return;
                    }
                    float positive=extent[k]-Mathf.Min(a[k],b[k]),negative=-extent[k]-Mathf.Max(a[k],b[k]);
                    float move=positive<-negative?positive:negative;
                    if(Mathf.Abs(move)<best){best=Mathf.Abs(move);shift=Vector3.zero;shift[k]=move;}
                }
                root.Solved+=fromBox.MultiplyVector(shift);
            }
        }
    }
}
