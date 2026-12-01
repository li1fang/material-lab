using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal readonly struct BearingLoad
        {
            internal readonly StrandHit Hit;
            internal readonly Vector3 Direction;
            internal readonly float Impulse,Stroke;

            internal BearingLoad(StrandHit hit,Vector3 direction,float impulse,float stroke)
            {
                Hit=hit;Direction=direction;Impulse=impulse;Stroke=stroke;
            }
        }

        readonly Dictionary<RebarNode,float> sourceDistances=new();
        readonly Queue<RebarNode> bearingFrontier=new();
        readonly HashSet<(BarSpan,int)> bearingFolds=new();
        float bearingStroke;

        internal bool PressPatch(List<BearingLoad> loads)
        {
            float total=0;
            Vector3 centre=Vector3.zero;
            BarSpan first=null;
            foreach(var load in loads){
                if(!exposedLinks.TryGetValue(load.Hit.BarId,out var entry)||entry.bar.Broken)continue;
                first??=entry.bar;
                total+=load.Impulse;
                centre+=load.Hit.Point*load.Impulse;
            }
            if(first==null)return false;
            var failed=BendNetwork(first,centre/total,Vector3.down,34,patch:loads);
            if(failed!=null)Resolve();
            RefreshRebar();
            return true;
        }

        // Each pressure point sees the same unmodified pose and the same intact
        // connections. Superpose their small deflections before solving lengths,
        // ground and hull clearance or deciding which fold actually failed.
        void ApplyBearingField(List<BearingLoad> loads)
        {
            float totalImpulse=0,stroke=0;
            foreach(var load in loads){totalImpulse+=load.Impulse;stroke=Mathf.Max(stroke,load.Stroke);}
            bearingStroke=stroke;
            foreach(var node in nodes)node.Mobility=0;
            foreach(var load in loads){
                if(!exposedLinks.TryGetValue(load.Hit.BarId,out var entry)||entry.bar.Broken)continue;
                var bar=entry.bar;
                var axis=Root.InverseTransformDirection(load.Hit.Segment.up);
                var direction=Vector3.ProjectOnPlane(Root.InverseTransformDirection(load.Direction),axis);
                if(direction.sqrMagnitude<1e-6f)continue;
                float reach=.67f+Mathf.Min(.95f,bar.Middle.FreeSpan*.57f);
                float margin=bar.Middle.FreeSpan>.24f?1.40f:.56f;
                var local=Root.InverseTransformPoint(load.Hit.Point);
                sourceDistances.Clear();
                foreach(var node in new[]{bar.Start,bar.Middle,bar.End}){
                    sourceDistances[node]=Mathf.Abs(Vector3.Dot(local-node.Initial,axis));
                    bearingFrontier.Enqueue(node);
                }
                while(bearingFrontier.Count>0){
                    var node=bearingFrontier.Dequeue();
                    foreach(var edge in node.Edges){
                        if(edge.Cut)continue;
                        var other=node==edge.A?edge.B:edge.A;
                        float d=sourceDistances[node]+(edge.Tie?.045f:edge.Length);
                        if(d>=reach+margin||(sourceDistances.TryGetValue(other,out float old)&&old<=d+.00001f))continue;
                        sourceDistances[other]=d;
                        bearingFrontier.Enqueue(other);
                    }
                }
                foreach(var pair in sourceDistances){
                    var node=pair.Key;
                    float d=pair.Value;
                    float normalized=d<reach?d/reach:1+(d-reach)/margin;
                    node.Distance=Mathf.Min(node.Distance,normalized);
                    if(node.Fixed)continue;
                    node.Mobility=1;
                    float fall=Mathf.Clamp01(1-d/reach);
                    node.Solved+=direction*(stroke*(load.Impulse/totalImpulse)*fall*fall);
                }
            }
        }

        void LimitBearingTravel(RebarEdge[] active)
        {
            // A resting load can move connected rods only through the distance
            // available this beat. Length corrections are not a new impact.
            void Limit(RebarNode node){
                if(node.Mobility<=0)return;
                node.Solved=node.Initial+Vector3.ClampMagnitude(node.Solved-node.Initial,bearingStroke);
            }
            foreach(var edge in active){Limit(edge.A);Limit(edge.B);}
        }

        // Collision separation can move a node a long way within an iteration.
        // Only folds that grew under the applied load itself can initiate a cut.
        void CaptureLoadedFolds()
        {
            bearingFolds.Clear();
            foreach(var entry in meshBars){
                var bar=entry.bar;
                if(bar.Broken||bar.Middle.Distance>=1)continue;
                var along=(bar.End.Rest-bar.Start.Rest).normalized;
                for(int i=0;i<bar.Path.Length;i++){
                    var node=bar.Path[i];
                    float before=Mathf.Max(Turn(node,along,false),ClampedTurn(node,along,false));
                    float loaded=Mathf.Max(Turn(node,along,true),ClampedTurn(node,along,true));
                    if(loaded>=BreakFold&&loaded>before+.0008f)bearingFolds.Add((bar,i));
                }
            }
        }
    }
}
