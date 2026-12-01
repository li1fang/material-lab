using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        static readonly int[] strengths={1,2,4,6,9,12,16,21,27,34};
        static int Dial(int level)=>strengths[Mathf.Clamp(level,1,10)-1];
        Material lampPaint,accentPaint;
        GameObject charge;
        int lastPulseCount,lastThroughCount;
        Transform patchHost;
        Vector3 patchOffset,patchNormal;
        void FollowPatch(){
            if(!charge||!patchHost||!patchHost.gameObject.activeInHierarchy)return;
            charge.transform.SetPositionAndRotation(patchHost.TransformPoint(patchOffset),
                Quaternion.LookRotation(patchHost.TransformDirection(patchNormal)));
        }
        bool ToySurface(Collider c)=>(candidate&&candidatePier&&candidatePier.Owns(c))||TryPiece(c,out _)||TrySample(c,out _)||TryRebarContact(c,c.bounds.center,out _);
        bool ToyTap(Collider c,Vector3 p,Vector3 d,int strength){
            if(!c||!c.enabled||!c.gameObject.activeInHierarchy)return false;
            if(candidate&&CandidatePierHit(c,p,d,strength))return true;
            if(TryRebarContact(c,p,out var rebar)){
                rebar.Piece.Owner.StrikeStrand(rebar,d,strength);
                inspected=rebar.Piece;
                return true;
            }
            if(TrySample(c,out var sample)){HitSample(sample,p,d,strength);return true;}
            if(!TryPiece(c,out var piece))return false;
            piece.Owner.Strike(piece,p,d,strength);
            inspected=piece;
            return true;
        }
        bool AcceptToolContact(Collider c,HashSet<GroundCollection.Entry> samples,HashSet<(Specimen,int)> bricks)
        {
            if(TrySample(c,out var sample))return samples.Add(sample);
            if(TryPiece(c,out var piece)&&piece.Brick!=null)return bricks.Add((piece.Owner,piece.Owner.PushTargetId(piece)));
            if(TryRebarContact(c,c.bounds.center,out var rebar))return bricks.Add((rebar.Piece.Owner,rebar.BarId));
            return true;
        }
        void Glow(Vector3 from,Vector3 to,Material paint){
            var delta=to-from;
            var g=Shape(PrimitiveType.Cylinder,(from+to)*.5f,new Vector3(.026f,Mathf.Max(.012f,delta.magnitude*.5f),.026f),paint,false,field);
            if(delta.sqrMagnitude>.00001f)g.transform.up=delta.normalized;
            Destroy(g,.16f);
        }
        void ThroughFlash(Ball ball,RaycastHit first,bool entered,Specimen.Piece entryPiece){
            lastThroughCount=entered?1:0;
            var dir=ball.shot.direction;
            Vector3 end=first.point;
            if(entered){
                var hits=Physics.RaycastAll(ball.t.position-dir*.1f,dir,1.6f+first.distance,~(1<<2),QueryTriggerInteraction.Ignore);
                var seen=new HashSet<Collider>{first.collider};
                var samples=new HashSet<GroundCollection.Entry>();
                var bricks=new HashSet<(Specimen,int)>();
                AcceptToolContact(first.collider,samples,bricks);
                foreach(var h in hits.OrderBy(h=>h.distance)){
                    if(h.distance+.02f<first.distance||!seen.Add(h.collider))continue;
                    if(entryPiece!=null&&TryPiece(h.collider,out var piece)&&piece==entryPiece)continue;
                    if(!ToySurface(h.collider))break;
                    if(!AcceptToolContact(h.collider,samples,bricks))continue;
                    Specimen.Piece observed=null;
                    if(layerTrial)TryPiece(h.collider,out observed);
                    if(ToyTap(h.collider,h.point,dir,Dial(8))){
                        lastThroughCount++;
                        if(observed!=null)LayerBallHit(ball.shot,observed,h.point,true);
                    }
                    end=h.point;
                    if(lastThroughCount>=4)break;
                }
            }
            Glow(ball.t.position-dir*.4f,end+dir*.16f,lampPaint);
        }
        void Pulse(Vector3 centre,Shot shot){
            var hits=Physics.OverlapSphere(centre,.83f,~(1<<2),QueryTriggerInteraction.Ignore);
            var targets=hits.Where(c=>TryPiece(c,out _)||TrySample(c,out _))
                .Select(c=>(c,p:c.ClosestPoint(centre),name:c.name,link:default(Specimen.StrandHit)))
                .Concat(StrandSpecimens().SelectMany(specimen=>specimen.NearbyStrands(centre,.83f))
                    .Select(link=>(c:(Collider)null,p:link.Point,name:"钢筋 "+link.BarId,link)))
                .OrderBy(h=>(h.p-centre).sqrMagnitude).ThenBy(h=>h.name,System.StringComparer.Ordinal).ToArray();
            lastPulseCount=0;
            int strength=shot.tool==1?Dial(5):Dial(7);
            var samples=new HashSet<GroundCollection.Entry>();
            var bricks=new HashSet<(Specimen,int)>();
            foreach(var h in targets){
                if(lastPulseCount>=18)break;
                if(h.link.Piece!=null){
                    var direction=h.link.Segment.position-centre;
                    if(direction.sqrMagnitude<.00001f)direction=shot.direction;
                    h.link.Piece.Owner.StrikeStrand(h.link,direction,strength);lastPulseCount++;
                    continue;
                }
                var dir=h.c.bounds.center-centre;
                if(dir.sqrMagnitude<.00001f)dir=Vector3.up;
                dir.Normalize();
                if(!AcceptToolContact(h.c,samples,bricks))continue;
                if(ToyTap(h.c,h.p,dir,strength))lastPulseCount++;
            }
            for(int i=0;i<12;i++){
                var dir=Quaternion.Euler(0,30*i,0)*Vector3.forward;
                Glow(centre+dir*.12f,centre+dir*.8f+Vector3.up*.07f,lampPaint);
            }
            contacts.Add(new Contact{shot=shot.number,tick=tick-recordOrigin,target="脉冲 "+lastPulseCount,point=centre});
        }
        bool AdvanceLamp(Ball b){
            var dt=Time.fixedDeltaTime;b.velocity+=Vector3.down*(5f*dt);
            Vector3 delta=b.velocity*dt;
            bool solid=Physics.SphereCast(b.t.position,.075f,delta.normalized,out var h,delta.magnitude,~(1<<2),QueryTriggerInteraction.Ignore);
            if(PickStrand(b.t.position,delta.normalized,.075f,solid?h.distance:delta.magnitude,out var link)){
                Pulse(link.Point,b.shot);return true;
            }
            if(solid){
                Pulse(h.point,b.shot);return true;
            }
            b.t.position+=delta;
            if(++b.age<120)return false;
            Pulse(b.t.position,b.shot);return true;
        }
        void UsePatch(Shot shot){
            if(shot.tool==2){
                if(charge)return;
                bool solid=Physics.Raycast(shot.origin,shot.direction,out var h,20,~(1<<2),QueryTriggerInteraction.Ignore);
                bool rod=PickStrand(shot.origin,shot.direction,.014f,solid?h.distance:20f,out var link);
                if(!solid&&!rod){
                    contacts.Add(new Contact{shot=shot.number,target="未放置"});return;
                }
                var point=rod?link.Point:h.point;
                var normal=rod?-shot.direction:h.normal;
                charge=Shape(PrimitiveType.Cube,point+normal*.035f,new Vector3(.18f,.18f,.06f),lampPaint,false,field);
                charge.transform.rotation=Quaternion.LookRotation(normal);
                patchHost=rod?link.Segment:h.collider.transform;
                patchOffset=patchHost.InverseTransformPoint(charge.transform.position);
                patchNormal=patchHost.InverseTransformDirection(normal);
                contacts.Add(new Contact{shot=shot.number,target="脉冲贴",point=point});
            }else if(charge){
                FollowPatch();Pulse(charge.transform.position,shot);
                Destroy(charge);charge=null;
            }
        }
    }
}
