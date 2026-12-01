using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal static class SustainedOverload
    {
        internal static float Demand(float force,float eccentricity,float seatDepth)=>
            force*(1+eccentricity/Mathf.Max(.001f,seatDepth));
        internal static float Ratio(float demand,float capacity)=>demand/Mathf.Max(.001f,capacity);
        internal static float Accumulate(float previous,float ratio,float interval)=>
            ratio>1?previous+interval*Mathf.Min(3,ratio):0;
        internal static bool Fails(float duration)=>duration>=.55f;
    }
    // Normals here point into the loose body. Only an actual top contact and
    // a simultaneous static bearing below a slow body qualify it as a prop.
    internal sealed class BrickBearingContacts : MonoBehaviour
    {
        readonly HashSet<Collider> below=new();
        readonly Dictionary<Collider,Specimen.Piece> above=new();
        internal Rigidbody Body;
        internal int SourcePiece;
        internal bool Bears(Specimen.Piece piece)=>below.Count!=0 && above.ContainsValue(piece)
            && Body && Body.linearVelocity.sqrMagnitude<.0225f && Body.angularVelocity.sqrMagnitude<.09f;
        void Read(Collision c){
            below.Remove(c.collider);above.Remove(c.collider);
            if(c.rigidbody && !c.rigidbody.isKinematic)return;
            for(int i=0;i<c.contactCount;i++){
                var contact=c.GetContact(i);
                if(contact.normal.y>.65f)below.Add(c.collider);
                if(contact.normal.y>-.65f)continue;
                var host=c.collider.GetComponentInParent<ConcreteWallRuntime>();
                if(host && host.Targets.TryGetValue(c.collider,out var piece)&&!piece.Group)
                    above[c.collider]=piece;
            }
        }
        void OnCollisionEnter(Collision c)=>Read(c);
        void OnCollisionStay(Collision c)=>Read(c);
        void OnCollisionExit(Collision c){below.Remove(c.collider);above.Remove(c.collider);}
    }

    internal sealed partial class Specimen
    {
        internal bool IsSoftMasonry=>MaterialFill==Fill.Masonry&&masonryForm==MasonryForm.SoftWall;
        internal int GravityMortar,GravityBrick,LastBearingId=-1;
        internal string FirstGravityFailure;
        internal int GravityChecks;
        internal int IntactMortarCount=>joints.Count(j=>j.MortarNormal!=Vector3.zero&&j.Live);
        internal int LastFailedEdge=-1;
        readonly List<BrickBearingContacts> bearingBodies=new();
        bool supportDirty=true,watchBearings;
        float checkClock;
        Joint overloaded;
        float loadTime;

        internal void ValidateSoftMaterial(){
            if(!IsSoftMasonry)return;
            void Require(bool ok,string detail){if(!ok)throw new InvalidDataException(app.name+": incomplete S material / "+detail);}
            Require(app.ReceivesMaterialSteps,"material clock");
            Require(Mathf.Approximately(mortarScale,.60f)&&Mathf.Approximately(brickScale,.70f),"strength");
            Require(masonryUnits.Count>0&&Pieces.Count==2*masonryUnits.Count,"paired fracture");
            Require(masonryContact&&Mathf.Approximately(masonryContact.dynamicFriction,.56f),"rubble contact");
            foreach(var p in Pieces){
                Require(p.Owner==this&&p.Brick!=null&&p.Brick.Motion!=null&&p.Mass>0&&p.Hull&&p.T.GetComponent<MeshRenderer>(),"piece "+p.Id);
                foreach(var c in p.T.GetComponents<MeshCollider>())
                    Require(c.enabled&&c.convex&&c.sharedMaterial==masonryContact&&app.Targets.TryGetValue(c,out var target)&&target==p,"collision/impact "+p.Id);
                Require(Incident(p).Any(j=>j.Live&&j.MortarNormal==Vector3.zero)&&CanCrushMasonry(p),"prefracture/crush "+p.Id);
            }
            Require(joints.Any(j=>j.Live&&j.MortarNormal==Vector3.right)&&joints.Any(j=>j.Live&&j.MortarNormal==Vector3.up),"bed/head bonds");
            Require(Pieces.Any(p=>p.Foot>0),"ground attachment");
        }

        // Resolve static load paths in the current gravity direction for upright masonry.
        // Vertical bearing passes up through live beds. A hanging component transfers
        // its weight and eccentric moment through the live edges on its boundary.
        internal void AdvanceBrickWeight(float dt){
            if(!IsSoftMasonry||(!supportDirty&&overloaded==null&&!watchBearings))return;
            checkClock+=dt;
            if(checkClock+.00001f<.10f)return;
            float interval=checkClock;checkClock=0;supportDirty=false;GravityChecks++;watchBearings=false;
            bearingBodies.RemoveAll(b=>!b||!b.Body);
            LastBearingId=-1;
            var supported=new HashSet<Piece>();
            var bearingPath=new HashSet<Piece>();
            foreach(var unit in masonryUnits){
                foreach(var part in new[]{unit.Left,unit.Right}){
                    if(part.Group)continue;
                    if(part.Foot>0){supported.Add(part);continue;}
                    if(Incident(part).Any(j=>j.Live&&j.MortarNormal==Vector3.up&&
                        bearingPath.Contains(j.A==part?j.B:j.A))){supported.Add(part);continue;}
                    foreach(var b in bearingBodies)if(b.Bears(part)){
                        supported.Add(part);LastBearingId=b.SourcePiece;watchBearings=true;break;
                    }
                }
                // A whole brick bearing on a bed carries its other half within its
                // own footprint. A split brick must carry each half independently.
                if(supported.Contains(unit.Left))bearingPath.Add(unit.Left);
                if(supported.Contains(unit.Right))bearingPath.Add(unit.Right);
                if(!IsSplit(unit)&&(supported.Contains(unit.Left)||supported.Contains(unit.Right))){
                    bearingPath.Add(unit.Left);bearingPath.Add(unit.Right);
                }
            }
            var visited=new HashSet<Piece>(supported);
            Joint weakest=null;float worst=1;
            foreach(var seed in Pieces){
                if(seed.Group||!visited.Add(seed))continue;
                var island=new List<Piece>{seed};var boundary=new HashSet<Joint>();
                float mass=0;Vector3 sum=Vector3.zero;
                for(int i=0;i<island.Count;i++){
                    var p=island[i];mass+=p.Mass;sum+=p.Mass*p.Rest;
                    foreach(var j in Incident(p)){
                        if(!j.Live)continue;
                        var q=j.A==p?j.B:j.A;
                        if(supported.Contains(q))boundary.Add(j);
                        else if(!q.Group&&visited.Add(q))island.Add(q);
                    }
                }
                if(boundary.Count==0)continue;
                watchBearings|=bearingBodies.Count>0;
                var centre=sum/mass;
                float lo=boundary.Min(j=>j.At.x),hi=boundary.Max(j=>j.At.x);
                float lever=Mathf.Abs(centre.x-Mathf.Clamp(centre.x,lo,hi));
                float demand=SustainedOverload.Demand(mass*Physics.gravity.magnitude,lever,BrickCourse);
                float capacity=boundary.Sum(j=>j.Concrete)*70f;
                float ratio=SustainedOverload.Ratio(demand,capacity);
                if(ratio<=worst)continue;
                worst=ratio;
                weakest=boundary.OrderBy(j=>j.Concrete).ThenBy(j=>j.FaceId).First();
            }
            if(overloaded!=weakest){overloaded=weakest;loadTime=0;}
            if(weakest==null)return;
            loadTime=SustainedOverload.Accumulate(loadTime,worst,interval);
            if(!SustainedOverload.Fails(loadTime))return;
            bool inner=weakest.MortarNormal==Vector3.zero;
            if(inner)GravityBrick++;else GravityMortar++;
            FirstGravityFailure??=inner?"brick":"mortar";
            LastFailedEdge=weakest.FaceId;weakest.Concrete=0;loadTime=0;overloaded=null;
            Resolve();
        }

        // Start all three cases from the same measured opening. Only the far seat
        // or a released original base brick changes between boundary conditions.
        internal (Piece tip,Piece prop) PrepareOpening(int condition){
            var tip=masonryUnits.Where(u=>u.Row==1&&u.Rest.center.x>0).OrderBy(u=>Mathf.Abs(u.Rest.center.x-1.17f)).First();
            var donor=masonryUnits.Where(u=>u.Row==0).OrderBy(u=>Mathf.Abs(u.Rest.center.x-1.46f)).First();
            var cut=new HashSet<MasonryUnit>(masonryUnits.Where(u=>
                (u.Row==0&&u.Rest.center.x>0&&u.Rest.center.x<1.76f)||
                (u.Row>=2&&u.Rest.center.x>-.6f&&u.Rest.center.x<2.38f)||
                (condition!=0&&u.Row==1&&u.Rest.center.x>1.5f&&u.Rest.center.x<2f)));
            if(condition==2)cut.Remove(donor);
            foreach(var u in cut)foreach(var q in new[]{u.Left,u.Right}){
                q.T.gameObject.SetActive(false);
                foreach(var c in q.T.GetComponents<MeshCollider>())app.Targets.Remove(c);
            }
            Pieces.RemoveAll(p=>cut.Contains(p.Brick));masonryUnits.RemoveAll(cut.Contains);
            joints.RemoveAll(j=>cut.Contains(j.A.Brick)||cut.Contains(j.B.Brick));
            incidentLinks.Clear();IndexLinks();
            if(condition==2){
                foreach(var j in AroundBrick(donor))if(j.MortarNormal!=Vector3.zero)j.Concrete=0;
                donor.Left.Foot=donor.Right.Foot=0;
            }
            Resolve();Physics.SyncTransforms();
            return(tip.Left,condition==2?donor.Left:null);
        }
    }
}
