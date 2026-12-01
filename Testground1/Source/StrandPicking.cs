using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal readonly struct StrandHit
        {
            internal readonly int BarId,FaceId;
            internal readonly Piece Piece;
            internal readonly Transform Segment;
            internal readonly Vector3 Point;
            internal readonly float Distance;
            internal StrandHit(int bar,int face,Piece piece,Transform segment,Vector3 point,float distance)
            {
                BarId=bar;FaceId=face;Piece=piece;Segment=segment;Point=point;Distance=distance;
            }
        }

        static StrandHit HitOnBar(Joint face,BarSpan bar,Transform rod,Vector3 point,float distance)
        {
            var owner=(face.A.T.position-point).sqrMagnitude<=(face.B.T.position-point).sqrMagnitude?face.A:face.B;
            return new StrandHit(bar.Id,face.FaceId,owner,rod,point,distance);
        }

        // Closest point on the solid finite cylinder used to draw the game link.
        static Vector3 CylinderPoint(Vector3 query,Vector3 centre,Vector3 axis,float half,float radius)
        {
            var delta=query-centre;
            float height=Vector3.Dot(delta,axis);
            var radial=delta-height*axis;
            return centre+Mathf.Clamp(height,-half,half)*axis+Vector3.ClampMagnitude(radial,radius);
        }

        internal bool TryPickStrand(Vector3 origin,Vector3 direction,float radius,float maxDistance,out StrandHit hit)
        {
            hit=default;
            if(radius<=0||maxDistance<=0||direction.sqrMagnitude<1e-10f)return false;
            direction.Normalize();
            bool found=false;
            float limit=maxDistance;
            foreach(var entry in exposedLinks.Values)
            foreach(var rod in entry.bar.Rods){
                if(!rod||!rod.gameObject.activeInHierarchy)continue;
                var centre=rod.position;
                var along=rod.TransformVector(Vector3.up);
                float half=along.magnitude;
                if(half<1e-7f)continue;
                var axis=along/half;
                float width=rod.TransformVector(Vector3.right*.5f).magnitude;
                float projection=Mathf.Clamp(Vector3.Dot(centre-origin,direction),0,limit);
                float bound=half+width+radius;
                if((origin+projection*direction-centre).sqrMagnitude>bound*bound)continue;

                float Separation(float t){
                    var ball=origin+t*direction;
                    return (ball-CylinderPoint(ball,centre,axis,half,width)).sqrMagnitude;
                }
                // Squared distance to a convex solid along a line is convex. Find the
                // minimum, then bisect its descending side to find first ball contact.
                float lo=0,hi=limit;
                for(int i=0;i<24;i++){
                    float step=(hi-lo)/3;
                    if(Separation(lo+step)<=Separation(hi-step))hi-=step;
                    else lo+=step;
                }
                float nearest=(lo+hi)*.5f;
                if(Separation(limit)<Separation(nearest))nearest=limit;
                if(Separation(0)<=radius*radius)nearest=0;
                if(Separation(nearest)>radius*radius)continue;
                lo=0;hi=nearest;
                for(int i=0;i<22;i++){
                    float mid=(lo+hi)*.5f;
                    if(Separation(mid)<=radius*radius)hi=mid;
                    else lo=mid;
                }
                if(hi>=maxDistance||(found&&Mathf.Abs(hi-limit)<1e-7f&&entry.bar.Id>=hit.BarId))continue;
                var point=CylinderPoint(origin+hi*direction,centre,axis,half,width);
                hit=HitOnBar(entry.face,entry.bar,rod,point,hi);
                found=true;limit=hi;
            }
            return found;
        }

        internal void StrikeStrand(StrandHit hit,Vector3 direction,int power,float share=1)
        {
            if(!exposedLinks.TryGetValue(hit.BarId,out var entry)||entry.face.FaceId!=hit.FaceId)return;
            var failed=BendNetwork(entry.bar,hit.Point,direction,power,share);
            if(failed!=null)Resolve();
            RefreshRebar();
            if(ImpactSteelVehicle!=null&&ImpactSteelVehicle.Driving){Physics.SyncTransforms();ImpactSteelVehicle.ResolveImpactSteelContact(false);}
        }

        internal bool TryContactStrand(Collider collider,Vector3 point,out StrandHit hit)
        {
            foreach(var entry in exposedLinks.Values)
            foreach(var rod in entry.bar.Rods){
                if(collider.transform!=rod)continue;
                hit=HitOnBar(entry.face,entry.bar,rod,point,0);
                return true;
            }
            if(MaterialFill==Fill.Steel)
                foreach(var entry in meshBars){
                    var bar=entry.bar;
                    if(!bar.Broken)continue;
                    var t=collider.transform;
                    int segment=System.Array.IndexOf(bar.Rods,t);
                    if(segment<0&&bar.TipA!=t&&bar.TipB!=t)continue;
                    int knot=bar.TipA==t?bar.CutIndex:bar.TipB==t?bar.CutIndex+1:segment;
                    var seed=bar.Path[knot];
                    var seen=new HashSet<RebarNode>{seed};
                    var pending=new Queue<RebarNode>();
                    pending.Enqueue(seed);
                    while(pending.Count>0){
                        var node=pending.Dequeue();
                        foreach(int id in node.Bars){
                            if(!exposedLinks.TryGetValue(id,out var linked))continue;
                            hit=HitOnBar(linked.face,linked.bar,t,point,0);
                            return true;
                        }
                        foreach(var edge in node.Edges){
                            if(edge.Cut)continue;
                            var other=edge.A==node?edge.B:edge.A;
                            if(seen.Add(other))pending.Enqueue(other);
                        }
                    }
                    break;
                }
            hit=default;
            return false;
        }

        internal IEnumerable<StrandHit> NearbyStrands(Vector3 point,float radius)
        {
            foreach(var entry in exposedLinks.Values){
                StrandHit closest=default;
                float limit=radius;
                foreach(var rod in entry.bar.Rods){
                    if(!rod||!rod.gameObject.activeInHierarchy)continue;
                    var axis=rod.TransformVector(Vector3.up);
                    if(axis.sqrMagnitude<1e-10f)continue;
                    var contact=CylinderPoint(point,rod.position,axis.normalized,axis.magnitude,
                        rod.TransformVector(Vector3.right*.5f).magnitude);
                    float distance=Vector3.Distance(contact,point);
                    if(distance>limit)continue;
                    closest=HitOnBar(entry.face,entry.bar,rod,contact,distance);
                    limit=distance;
                }
                if(closest.Piece!=null)yield return closest;
            }
        }
    }
}
