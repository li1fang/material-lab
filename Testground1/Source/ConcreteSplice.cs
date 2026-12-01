using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    // A single dowel between two separately simulated concrete members.
    internal sealed class ConcreteSplice
    {
        internal readonly struct Anchorage
        {
            internal readonly float DeckDepth, ColumnDepth, Hook;
            internal Anchorage(float deckDepth,float columnDepth,float hook)
            {DeckDepth=deckDepth;ColumnDepth=columnDepth;Hook=hook;}
        }

        sealed class End
        {
            readonly (Specimen.Piece piece,Vector3 point,float weight)[] samples;
            readonly Vector3 localSeat,localHeel,localTip;
            internal readonly Specimen.Piece Owner;
            internal Rigidbody Body=>Owner.Group;
            internal Vector3 Seat=>Owner.T.TransformPoint(localSeat);
            internal Vector3 Heel=>Owner.T.TransformPoint(localHeel);
            internal Vector3 Tip=>Owner.T.TransformPoint(localTip);
            internal bool Present=>Owner.T.gameObject.activeInHierarchy;

            internal End(Specimen concrete,Vector3 seat,Vector3 axis,float depth,Vector3 hook)
            {
                var heel=seat+axis*depth;
                var tip=heel+hook;
                var checks=new List<(Vector3 point,float weight)>();
                void Sample(Vector3 start,Vector3 end,float factor){
                    float length=Vector3.Distance(start,end);
                    if(length<.00001f)return;
                    int count=Mathf.Max(1,Mathf.CeilToInt(length/.02f));
                    for(int i=0;i<count;i++)checks.Add((Vector3.Lerp(start,end,(i+.5f)/count),length*factor/count));
                }
                Sample(seat,heel,1);
                Sample(heel,tip,.65f);
                Owner=concrete.ConcreteAtRest(Vector3.Lerp(heel,tip,.5f)-axis*.002f);
                if(Owner==null)throw new InvalidOperationException("Splice end has no concrete owner.");
                samples=checks.Select(check=>{
                    var piece=concrete.ConcreteAtRest(check.point);
                    if(piece==null)throw new InvalidOperationException("Splice embed or hook leaves the concrete solid.");
                    return (piece,concrete.Root.InverseTransformPoint(check.point)-piece.Offset,check.weight);
                }).ToArray();
                localSeat=Owner.T.InverseTransformPoint(seat);
                localHeel=Owner.T.InverseTransformPoint(heel);
                localTip=Owner.T.InverseTransformPoint(tip);
            }

            internal float Capacity()
            {
                // Strength follows the concrete that still covers this end in its actual current body.
                float bonded=samples.Where(sample=>sample.piece.Group==Body&&sample.piece.T.gameObject.activeInHierarchy&&
                    (sample.piece.AfterSpall==null||sample.piece.AfterSpall.Any(solid=>solid.Contains(sample.point))))
                    .Sum(sample=>sample.weight);
                return bonded*Owner.Owner.ConcreteStrength*9000f;
            }
        }

        readonly End deck,column;
        readonly Transform[] rods;
        readonly Vector3 initialDirection;
        readonly Anchorage anchor;
        readonly string id;
        ConfigurableJoint constraint;
        Rigidbody deckBody,columnBody;
        int overloadFrames;
        Vector3 integratedReaction;
        internal string Id=>id;
        internal string Failure { get; private set; }
        internal int FailureStep { get; private set; }=-1;
        internal float PeakForce { get; private set; }
        internal float FailureForce { get; private set; }
        internal float Force { get; private set; }
        internal bool Connected=>constraint&&Failure==null;
        internal float DeckCapacity=>deck.Capacity();
        internal float ColumnCapacity=>column.Capacity();
        internal int DeckPiece=>deck.Owner.Id;
        internal int ColumnPiece=>column.Owner.Id;
        internal Anchorage Specification=>anchor;

        internal ConcreteSplice(string id,Specimen deckOwner,Specimen columnOwner,Vector3 seat,Vector3 inward,
            Anchorage anchor,Transform visualRoot,Material paint)
        {
            this.id=id;
            this.anchor=anchor;
            initialDirection=inward;
            deck=new End(deckOwner,seat,Vector3.up,anchor.DeckDepth,inward*anchor.Hook);
            column=new End(columnOwner,seat,Vector3.down,anchor.ColumnDepth,inward*anchor.Hook);
            rods=new Transform[6];
            for(int i=0;i<rods.Length;i++){
                var rod=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                rod.name=id+" / rod "+i;
                rod.transform.SetParent(visualRoot,false);
                var collider=rod.GetComponent<Collider>();
                collider.enabled=false;
                UnityEngine.Object.Destroy(collider);
                rod.GetComponent<Renderer>().sharedMaterial=paint;
                rods[i]=rod.transform;
            }
        }

        internal void Prepare(int step)
        {
            if(Failure!=null)return;
            if(!deck.Present||!column.Present){Release("end-removed",step);return;}
            var a=deck.Body;
            var b=column.Body;
            if(!constraint||deckBody!=a||columnBody!=b){
                RemoveConstraint();
                if(!a||a==b)return;
                deckBody=a;
                columnBody=b;
                constraint=a.gameObject.AddComponent<ConfigurableJoint>();
                constraint.connectedBody=b;
                constraint.autoConfigureConnectedAnchor=false;
                constraint.enableCollision=true;
                // Small seating clearance leaves compression to the concrete faces.
                constraint.xMotion=constraint.yMotion=constraint.zMotion=ConfigurableJointMotion.Limited;
                constraint.linearLimit=new SoftJointLimit{limit=.006f};
                constraint.angularXMotion=constraint.angularYMotion=constraint.angularZMotion=ConfigurableJointMotion.Free;
            }
            // A point connection transfers reaction at the actual seat while allowing rotation.
            var local=a.transform.InverseTransformPoint(deck.Seat);
            var other=b?b.transform.InverseTransformPoint(column.Seat):column.Seat;
            if((constraint.anchor-local).sqrMagnitude>1e-10f)constraint.anchor=local;
            if((constraint.connectedAnchor-other).sqrMagnitude>1e-10f)constraint.connectedAnchor=other;
        }

        internal void ReadLoad(int step)
        {
            AccumulateReaction(Time.fixedDeltaTime);
            FinishReaction(step,Time.fixedDeltaTime);
        }

        internal void AccumulateReaction(float seconds)
        {
            if(Connected)integratedReaction+=constraint.currentForce*seconds;
        }

        internal void FinishReaction(int step,float seconds)
        {
            var reaction=integratedReaction;
            integratedReaction=Vector3.zero;
            if(!Connected)return;
            Force=reaction.magnitude/seconds;
            PeakForce=Mathf.Max(PeakForce,Force);
            float deckCapacity=DeckCapacity,columnCapacity=ColumnCapacity;
            float capacity=Mathf.Min(deckCapacity,columnCapacity);
            overloadFrames=Force>capacity?overloadFrames+1:0;
            if(capacity<=.1f||overloadFrames>=2){
                Release(deckCapacity<=columnCapacity?"pullout-deck":"pullout-column",step);
                return;
            }
            var below=column.Seat-column.Heel;
            var above=deck.Heel-deck.Seat;
            if(Vector3.Angle(below,above)*Mathf.Deg2Rad>Specimen.BreakFold||Force>4400)
                Release("rod-broken",step);
        }

        void Release(string cause,int step)
        {
            Failure=cause;
            FailureStep=step;
            FailureForce=Force;
            RemoveConstraint();
        }

        void RemoveConstraint()
        {
            if(!constraint)return;
            // Destroy is deferred in Unity. Release the point before the next manual physics step.
            constraint.xMotion=constraint.yMotion=constraint.zMotion=ConfigurableJointMotion.Free;
            UnityEngine.Object.Destroy(constraint);
            constraint=null;
        }

        internal void Draw()
        {
            var deckSeat=deck.Seat;
            var columnSeat=column.Seat;
            var mid=(deckSeat+columnSeat)*.5f;
            if(Failure=="pullout-deck"||(!deck.Present&&column.Present)){
                var normal=(columnSeat-column.Heel).normalized;
                deckSeat=columnSeat;
                var heel=deckSeat+normal*anchor.DeckDepth;
                Render(0,heel,heel+initialDirection*anchor.Hook);
                Render(1,heel,deckSeat);
            }else{
                Render(0,deck.Heel,deck.Tip);
                Render(1,deck.Heel,deckSeat);
            }
            if(Failure=="pullout-column"||(!column.Present&&deck.Present)){
                var normal=(deckSeat-deck.Heel).normalized;
                columnSeat=deckSeat;
                var heel=columnSeat+normal*anchor.ColumnDepth;
                Render(2,heel,heel+initialDirection*anchor.Hook);
                Render(3,heel,columnSeat);
            }else{
                Render(2,column.Heel,column.Tip);
                Render(3,column.Heel,columnSeat);
            }
            bool joined=Failure==null;
            Render(4,deckSeat,joined?mid:deckSeat);
            Render(5,columnSeat,joined?mid:columnSeat);
        }

        void Render(int index,Vector3 a,Vector3 b)
        {
            var segment=rods[index];
            var delta=b-a;
            bool visible=delta.sqrMagnitude>.000001f;
            segment.gameObject.SetActive(visible);
            if(!visible)return;
            segment.position=(a+b)*.5f;
            segment.up=delta.normalized;
            segment.localScale=new Vector3(.018f,delta.magnitude*.5f,.018f);
        }
    }
}
