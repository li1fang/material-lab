using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        readonly Dictionary<Piece,List<Joint>> incidentLinks=new();
        readonly Dictionary<int,(Joint face,BarSpan bar)> exposedLinks=new();
        internal const float BreakFold=1.04f;
        const float KnotPrecision=.0001f;
        readonly List<RebarNode> nodes=new();
        readonly List<RebarEdge> edges=new();
        readonly List<(Joint face,BarSpan bar)> meshBars=new();
        readonly HashSet<Joint> drawnRebar=new();
        internal float? RebarFloorY { get; set; }

        sealed class RebarNode
        {
            internal Vector3 Rest,Local,Solved,Initial,Before,ClampLocal;
            internal Transform Frame;
            internal Transform Clamp;
            internal Piece Cover,Follower;
            internal float Depth,Distance,FreeSpan,Mobility;
            internal RebarNode Support;
            internal bool Fixed,Crossing,Gripped,Embedded;
            internal readonly List<Joint> Seams=new();
            internal readonly List<RebarEdge> Edges=new();
            internal readonly List<int> Bars=new();
            internal Vector3 World=>Frame.TransformPoint(Local);
        }
        sealed class RebarEdge
        {
            internal RebarNode A,B;
            internal float Length;
            internal bool Tie,Cut;
        }
        sealed class RebarLine
        {
            internal int Panel,Axis,Min,Max;
            internal Vector3 Fixed;
            internal readonly SortedDictionary<int,RebarNode> Knots=new();
            internal readonly List<BarSpan> Bars=new();
        }
        static int GridKey(float metre)=>Mathf.RoundToInt(metre/KnotPrecision);

        void BuildRebar()
        {
            var tracks=new Dictionary<(int panel,int axis,int u,int v),RebarLine>();
            foreach(var entry in meshBars){
                var bar=entry.bar;
                var delta=bar.EndB-bar.EndA;
                int axis=0;
                for(int i=1;i<3;i++)if(Mathf.Abs(delta[i])>Mathf.Abs(delta[axis]))axis=i;
                var key=(bar.Panel,axis,GridKey(bar.Seam[(axis+1)%3]),GridKey(bar.Seam[(axis+2)%3]));
                if(!tracks.TryGetValue(key,out var line)){
                    var fixedPoint=bar.Seam;fixedPoint[axis]=0;
                    line=new RebarLine{Panel=bar.Panel,Axis=axis,Fixed=fixedPoint,Min=int.MaxValue,Max=int.MinValue};
                    tracks.Add(key,line);
                }
                line.Bars.Add(bar);
                line.Min=Mathf.Min(line.Min,GridKey(Mathf.Min(bar.EndA[axis],bar.EndB[axis])));
                line.Max=Mathf.Max(line.Max,GridKey(Mathf.Max(bar.EndA[axis],bar.EndB[axis])));
            }
            RebarNode Knot(RebarLine line,int offset){
                if(line.Knots.TryGetValue(offset,out var node))return node;
                var p=line.Fixed;p[line.Axis]=offset*KnotPrecision;
                node=new RebarNode{Rest=p,Local=p,Frame=Root};
                line.Knots.Add(offset,node);nodes.Add(node);
                return node;
            }
            void Tie(RebarNode a,RebarNode b,bool crossing){
                var edge=new RebarEdge{A=a,B=b,Length=Vector3.Distance(a.Rest,b.Rest),Tie=crossing};
                a.Edges.Add(edge);b.Edges.Add(edge);edges.Add(edge);
                if(crossing)a.Crossing=b.Crossing=true;
            }
            var lines=tracks.Values.ToArray();
            foreach(var line in lines){
                var ordered=line.Bars.OrderBy(b=>b.Seam[line.Axis]).ThenBy(b=>b.Id).ToArray();
                for(int i=0;i<ordered.Length;i++){
                    var bar=ordered[i];int axis=line.Axis;
                    float seam=bar.Seam[axis];
                    float low=i==0?float.NegativeInfinity:(ordered[i-1].Seam[axis]+seam)*.5f;
                    float high=i+1==ordered.Length?float.PositiveInfinity:(ordered[i+1].Seam[axis]+seam)*.5f;
                    float Clip(float x)=>x<seam?Mathf.Max(x,low):Mathf.Min(x,high);
                    // Fence endpoints are the crossing positions, with the two rod layers offset in Z.
                    bar.Start=Knot(line,GridKey(MaterialFill==Fill.Steel?bar.EndA[axis]:Clip(bar.EndA[axis])));
                    bar.Middle=Knot(line,GridKey(seam));
                    bar.End=Knot(line,GridKey(MaterialFill==Fill.Steel?bar.EndB[axis]:Clip(bar.EndB[axis])));
                    var face=meshBars[bar.Id].face;
                    bar.Middle.Seams.Add(face);
                    if(MaterialFill==Fill.Steel){bar.Start.Cover=face.A;bar.End.Cover=face.B;}
                }
            }
            for(int i=0;i<lines.Length;i++)
            for(int j=i+1;j<lines.Length;j++){
                var a=lines[i];var b=lines[j];
                if(a.Panel!=b.Panel||a.Axis==b.Axis)continue;
                int common=3-a.Axis-b.Axis;
                if(Mathf.Abs(a.Fixed[common]-b.Fixed[common])>.058f)continue;
                int u=GridKey(b.Fixed[a.Axis]),v=GridKey(a.Fixed[b.Axis]);
                if(u<a.Min||u>a.Max||v<b.Min||v>b.Max)continue;
                Tie(Knot(a,u),Knot(b,v),true);
            }
            foreach(var line in lines){
                RebarNode previous=null;
                foreach(var node in line.Knots.Values){
                    if(previous!=null)Tie(previous,node,false);
                    previous=node;
                }
                foreach(var bar in line.Bars){
                    var extentA=bar.Start.Rest[line.Axis];var extentB=bar.End.Rest[line.Axis];
                    int min=GridKey(Mathf.Min(extentA,extentB)),max=GridKey(Mathf.Max(extentA,extentB));
                    var path=line.Knots.Where(pair=>pair.Key>=min&&pair.Key<=max).Select(pair=>pair.Value);
                    bar.Path=(extentA<=extentB?path:path.Reverse()).ToArray();
                    var face=meshBars[bar.Id].face;
                    foreach(var node in bar.Path)
                    {
                        node.Follower??=(node.Rest-bar.Start.Rest).sqrMagnitude<=(node.Rest-bar.End.Rest).sqrMagnitude?face.A:face.B;
                        node.Bars.Add(bar.Id);
                    }
                }
            }
            if(MaterialFill!=Fill.Steel)
                foreach(var node in nodes)
                    foreach(var piece in Pieces){
                        var at=node.Rest-piece.Offset;
                        if(!piece.Cell.Contains(at))continue;
                        float depth=piece.Cell.Faces.Min(face=>Vector3.Dot(face.Normal,face.Loop[0]-at));
                        if(node.Cover==null||depth>node.Depth){node.Depth=depth;node.Cover=piece;}
                    }
            RefreshRebarPins();
        }

        void RefreshRebarPins()
        {
            var hanging=new HashSet<Piece>();
            if(MaterialFill!=Fill.Steel)
                foreach(var piece in Pieces)
                    if(!piece.Group&&piece.Foot<=0&&incidentLinks[piece].Any(face=>face.Steel>0)&&
                        !incidentLinks[piece].Any(face=>face.Concrete>0))
                        hanging.Add(piece);
            foreach(var node in nodes){
                var cover=node.Cover;
                bool embedded=cover!=null&&(
                    MaterialFill==Fill.Steel?cover.Foot>0:
                    !node.Seams.Any(face=>face.Concrete<=0)&&
                    (cover.AfterSpall==null||cover.AfterSpall.Any(solid=>solid.Contains(node.Rest-cover.Offset)))&&
                    (node.Depth>.037f||!Incident(cover).Any(face=>face.Concrete<=0&&face.Bars!=null&&
                        face.Bars.Any(bar=>(bar.Seam-node.Rest).sqrMagnitude<.023f))));
                var world=node.Clamp?node.Clamp.TransformPoint(node.ClampLocal):
                    embedded?cover.T.TransformPoint(node.Rest-cover.Rest):node.World;
                // A loose mesh section keeps its deformed coordinates in the released body's frame.
                var carrier=cover??node.Follower;
                node.Frame=carrier!=null&&carrier.Group?carrier.Group.transform:Root;
                node.Local=node.Frame.InverseTransformPoint(world);
                node.Gripped=embedded&&hanging.Contains(cover);
                node.Fixed=node.Clamp||embedded&&!node.Gripped;
                node.Embedded=embedded;
            }
        }

        internal void ClampRebar(Transform block,Bounds region)
        {
            foreach(var node in nodes){
                if(!region.Contains(node.Rest))continue;
                node.Clamp=block;
                node.ClampLocal=block.InverseTransformPoint(node.World);
            }
            RefreshRebarPins();
        }

        void BarPoints(Joint face,BarSpan bar,out Vector3 a,out Vector3 mid,out Vector3 b)
        {
            a=bar.Start.World;mid=bar.Middle.World;b=bar.End.World;
        }

        SteelEnd CaptureSteelEnd(Joint face,BarSpan bar,bool left)
        {
            var path=(left?bar.Path.Take(bar.CutIndex+1):bar.Path.Skip(bar.CutIndex+1).Reverse()).ToArray();
            var end=path[^1];
            var opposite=bar.Path[left?bar.CutIndex+1:bar.CutIndex];
            float cutLength=Vector3.Distance(end.Rest,opposite.Rest);
            var points=new List<Vector3>{path[0].World};
            for(int i=1;i<path.Length;i++)
                points.Add(Vector3.MoveTowards(points[^1],path[i].World,Vector3.Distance(path[i-1].Rest,path[i].Rest)));
            float tipLength=Mathf.Max(cutLength*.02f,cutLength*.5f-RodWidth*.5f);
            var direction=(opposite.World-end.World).normalized;
            points.Add(points[^1]+direction*tipLength);

            Transform owner=null;
            if(MaterialFill==Fill.Steel)
                owner=(left?face.A:face.B).T;
            else{
                // Follow the uncut steel to a surviving bond. A cracked neighbour
                // supplies no ownership merely because the span was drawn on it.
                var pending=new Queue<RebarNode>();
                var seen=new HashSet<RebarNode>();
                foreach(var knot in path){pending.Enqueue(knot);seen.Add(knot);}
                while(pending.Count>0&&owner==null){
                    var knot=pending.Dequeue();
                    if(knot.Embedded&&knot.Cover!=null){owner=knot.Cover.T;break;}
                    foreach(var edge in knot.Edges){
                        if(edge.Cut)continue;
                        var next=edge.A==knot?edge.B:edge.A;
                        if(seen.Add(next))pending.Enqueue(next);
                    }
                }
            }
            bool loose=!owner;
            if(loose){
                owner=new GameObject("Released steel · "+bar.Id+(left?"A":"B")){layer=app.CollisionLayer}.transform;
                owner.SetParent(Root,false);
                owner.position=points.Aggregate(Vector3.zero,(sum,point)=>sum+point)/points.Count;
                var body=owner.gameObject.AddComponent<Rigidbody>();
                body.mass=Mathf.Max(.018f,.85f*(Vector3.Distance(path[0].Rest,end.Rest)+tipLength));
                var carrier=(left?face.A:face.B).Group;
                if(carrier){body.linearVelocity=carrier.GetPointVelocity(owner.position);body.angularVelocity=carrier.angularVelocity;}
                body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
            }
            return new SteelEnd{Root=owner,Knots=points.Select(owner.InverseTransformPoint).ToArray(),Loose=loose};
        }

        static (int edge,float excess) ForcedSeparation(BarSpan bar)
        {
            int last=-1,best=-1;
            float excess=0;
            for(int i=0;i<bar.Path.Length;i++){
                var node=bar.Path[i];
                if(!node.Fixed&&!node.Gripped)continue;
                if(last>=0){
                    var a=bar.Path[last];
                    float available=Vector3.Distance(a.Rest,node.Rest);
                    float required=Vector3.Distance(a.Solved,node.Solved);
                    float overrun=required-available-Mathf.Max(.001f,.04f*available);
                    if(overrun>excess){best=(last+i-1)/2;excess=overrun;}
                }
                last=i;
            }
            return (best,excess);
        }

        static float Turn(RebarNode node,Vector3 axis,bool settled)
        {
            Vector3 At(RebarNode knot)=>settled?knot.Solved:knot.Before;
            bool Sample(Vector3 side,out Vector3 point,out float sampledLength){
                // A fixed gauge length keeps tiny intervals near a cell boundary
                // from reporting a sharp fold before the rod has visibly bent.
                const float gauge=.052f;
                float distance=0;
                var current=node;
                point=At(node);
                sampledLength=0;
                while(distance<gauge){
                    RebarEdge step=null;
                    RebarNode next=null;
                    foreach(var edge in current.Edges){
                        if(edge.Cut||edge.Tie)continue;
                        var other=edge.A==current?edge.B:edge.A;
                        if(Vector3.Dot(other.Rest-current.Rest,side)<=0)continue;
                        step=edge;next=other;break;
                    }
                    if(step==null||!node.Fixed&&current!=node&&current.Fixed){
                        sampledLength=distance;
                        return distance>=.009f;
                    }
                    if(distance+step.Length>=gauge){
                        point=Vector3.Lerp(At(current),At(next),(gauge-distance)/step.Length);
                        sampledLength=gauge;
                        return true;
                    }
                    current=next;
                    distance+=step.Length;
                    point=At(current);
                }
                sampledLength=distance;
                return true;
            }
            if(!Sample(-axis,out var before,out var beforeLength)||!Sample(axis,out var after,out var afterLength))return 0;
            float length=(beforeLength+afterLength)*.5f;
            return Vector3.Angle(At(node)-before,after-At(node))*Mathf.Deg2Rad*
                Mathf.Clamp(.052f/Mathf.Max(.018f,length),.75f,2.1f);
        }

        static float ClampedTurn(RebarNode node,Vector3 axis,bool settled)
        {
            RebarNode Find(Vector3 direction){
                var current=node;
                while((current.Rest-node.Rest).sqrMagnitude<.065f){
                    RebarNode next=null;
                    foreach(var edge in current.Edges){
                        if(edge.Tie||edge.Cut)continue;
                        var other=edge.A==current?edge.B:edge.A;
                        if(Vector3.Dot(other.Rest-current.Rest,direction)<=.00001f)continue;
                        next=other;break;
                    }
                    if(next==null)return null;
                    if(next.Fixed||next.Gripped)return next;
                    current=next;
                }
                return null;
            }
            if(node.Fixed||node.Gripped)return 0;
            var a=Find(-axis);var b=Find(axis);
            if(a==null||b==null||(a.Clamp==b.Clamp&&a.Cover==b.Cover))return 0;
            var along=settled?b.Solved-a.Solved:b.Before-a.Before;
            float transverse=Vector3.ProjectOnPlane(along,axis).magnitude;
            float freeLength=Vector3.Distance(a.Rest,b.Rest);
            return Mathf.Atan2(transverse,Mathf.Max(.018f,freeLength))*
                Mathf.Clamp(.235f/Mathf.Max(.035f,freeLength),.65f,2.3f);
        }

        void FindRebarSupports()
        {
            var pending=new Queue<RebarNode>();
            foreach(var node in nodes){
                bool supports=node.Fixed||(RebarFloorY.HasValue&&node.World.y<=RebarFloorY.Value+RodWidth);
                node.Support=supports?node:null;
                node.FreeSpan=supports?0:float.PositiveInfinity;
                if(supports)pending.Enqueue(node);
            }
            while(pending.Count>0){
                var node=pending.Dequeue();
                foreach(var edge in node.Edges){
                    if(edge.Cut)continue;
                    var other=edge.A==node?edge.B:edge.A;
                    float length=node.FreeSpan+edge.Length;
                    if(length+.00001f>=other.FreeSpan)continue;
                    other.FreeSpan=length;other.Support=node.Support;pending.Enqueue(other);
                }
            }
        }

        Joint BendNetwork(BarSpan hit,Vector3 point,Vector3 direction,int power,float share=1,Vector3? loadedAxis=null,List<BearingLoad> patch=null)
        {
            if(hit.Broken||power<=0)return null;
            var axis=loadedAxis??(hit.End.Rest-hit.Start.Rest).normalized;
            var transverse=Vector3.ProjectOnPlane(Root.InverseTransformDirection(direction.normalized),axis);
            if(patch==null&&transverse.sqrMagnitude<.000001f)return null;
            foreach(var node in nodes)node.Before=Root.InverseTransformPoint(node.World);
            RefreshRebarPins();
            foreach(var node in nodes){
                node.Distance=float.PositiveInfinity;
                node.Initial=node.Solved=Root.InverseTransformPoint(node.World);
            }
            FindRebarSupports();
            var local=Root.InverseTransformPoint(point);
            float reach,relaxReach;
            var up=Root.InverseTransformDirection(Vector3.up);
            if(patch!=null){
                ApplyBearingField(patch);
                reach=1;relaxReach=2;
            }else{
            var frontier=new Queue<RebarNode>();
            // Load the rod at the contact's fractional position; connected rods see
            // the same displacement field through actual crossing constraints.
            foreach(var node in new[]{hit.Start,hit.Middle,hit.End}){
                node.Distance=Mathf.Abs(Vector3.Dot(local-node.Solved,axis));
                frontier.Enqueue(node);
            }
            reach=.67f+Mathf.Min(.95f,hit.Middle.FreeSpan*.57f);
            relaxReach=reach+(hit.Middle.FreeSpan>.24f?1.40f:.56f);
            while(frontier.Count>0){
                var node=frontier.Dequeue();
                foreach(var edge in node.Edges){
                    if(edge.Cut)continue;
                    var next=edge.A==node?edge.B:edge.A;
                    float distance=node.Distance+(edge.Tie?.045f:edge.Length);
                    if(distance>=relaxReach||distance+.00001f>=next.Distance)continue;
                    next.Distance=distance;frontier.Enqueue(next);
                }
            }
            float stroke=(.022f+.0105f*Mathf.Min(34,power))*share;
            var horizontal=Vector3.ProjectOnPlane(transverse,up);
            var turnAxis=Vector3.Cross(up,horizontal).normalized;
            float freeBend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.19f,.49f,hit.Middle.FreeSpan));
            foreach(var node in nodes){
                node.Mobility=0;
                if(node.Fixed||float.IsInfinity(node.Distance))continue;
                float lateral=Mathf.Abs(Vector3.Dot(node.Rest-hit.Middle.Rest,turnAxis));
                float lateralWeight=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.45f,.76f,lateral));
                node.Mobility=Mathf.Lerp(1,lateralWeight,freeBend);
                float distance=node.Distance;
                if(node.Support!=null&&hit.Middle.Support!=null&&node.FreeSpan>hit.Middle.FreeSpan)
                    distance=Mathf.Max(0,distance-.88f*(node.FreeSpan-hit.Middle.FreeSpan));
                if(distance>=reach)continue;
                float falloff=1-distance/reach;
                float travel=stroke*falloff*falloff;
                var move=transverse*travel;
                if(node.Support!=null&&node.Support!=node&&horizontal.sqrMagnitude>.01f){
                    var arm=node.Solved-node.Support.Solved;
                    float bend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.15f,.53f,node.FreeSpan));
                    if(Vector3.Dot(arm,up)>.01f&&bend>0){
                        var contactArm=hit.Middle.Support==null?arm:hit.Middle.Initial-hit.Middle.Support.Initial;
                        float lean=Vector3.ProjectOnPlane(arm,up).magnitude/Mathf.Max(.05f,arm.magnitude);
                        float weight=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.52f,.91f,lean));
                        float angle=travel*horizontal.magnitude*118*(1+1.45f*weight)/Mathf.Max(.35f,contactArm.magnitude);
                        var tilt=Quaternion.AngleAxis(angle,turnAxis)*arm-arm;
                        move=Vector3.Lerp(move,tilt,bend);
                    }
                }
                node.Solved+=move*node.Mobility;
            }
            }
            var activeEdges=edges.Where(edge=>!edge.Cut&&
                (edge.A.Distance<relaxReach||edge.B.Distance<relaxReach)).ToArray();
            var grips=nodes.Where(node=>node.Gripped).GroupBy(node=>node.Cover)
                .Where(group=>group.Any(node=>node.Distance<relaxReach))
                .Select(group=>(piece:group.Key,knots:group.ToArray())).ToArray();
            void LoadHangingWeight(float amount){
                foreach(var grip in grips){
                    float sag=Mathf.Clamp(.011f+grip.piece.Mass*.027f,.012f,.045f)*amount;
                    foreach(var node in grip.knots)node.Solved-=up*sag;
                }
            }
            bool hasHull=ImpactSteelVehicle!=null && ImpactSteelVehicle.Driving;
            var obstacle=hasHull?new ImpactRodObstacle(this,ImpactSteelVehicle):default;
            void Relax(int passes){
                for(int pass=0;pass<passes;pass++){
                    foreach(var edge in activeEdges){
                        if(edge.Cut)continue;
                        float a=edge.A.Mobility,b=edge.B.Mobility;
                        if(a+b<.0001f)continue;
                        var delta=edge.B.Solved-edge.A.Solved;
                        Vector3 correction;
                        if(edge.Tie)correction=delta-(edge.B.Rest-edge.A.Rest);
                        else{
                            float length=delta.magnitude;
                            if(length<.000001f)continue;
                            correction=delta*(1-edge.Length/length);
                        }
                        correction/=Mathf.Max(1,a+b);
                        edge.A.Solved+=a*correction;
                        edge.B.Solved-=b*correction;
                    }
                    foreach(var grip in grips){
                        Vector3 translation=Vector3.zero;
                        foreach(var node in grip.knots)translation+=node.Solved-node.Initial;
                        translation/=grip.knots.Length;
                        foreach(var node in grip.knots)node.Solved=node.Initial+translation;
                    }
                    if(patch!=null)LimitBearingTravel(activeEdges);
                    if(hasHull){obstacle.Separate(activeEdges);if(ImpactSteelVehicle.UseSteelBearing?.Invoke()==true)obstacle.SeparateTips(meshBars);}
                    if(RebarFloorY.HasValue)
                        foreach(var node in nodes){
                            if(node.Fixed||node.Distance>=relaxReach)continue;
                            float clearance=Root.TransformPoint(node.Solved).y-RebarFloorY.Value-RodWidth*.5f;
                            if(clearance<0)node.Solved-=up*clearance;
                        }
                }
            }
            if(grips.Length>0)LoadHangingWeight(Mathf.Clamp01((power-3)*.065f));
            if(patch!=null)CaptureLoadedFolds();
            Relax(24);

            var opened=new List<(Joint face,BarSpan bar)>();
            for(int split=0;split<(patch==null?6:1);split++){
                (Joint face,BarSpan bar) failed=default;
                int cutIndex=-1;
                float worst=BreakFold,forcedGrowth=0;
                foreach(var entry in meshBars){
                    var bar=entry.bar;
                    if(bar.Broken||entry.face.Concrete>0||bar.Middle.Distance>=reach)continue;
                    var separation=ForcedSeparation(bar);
                    if(separation.edge>=0){
                        if(separation.excess>forcedGrowth){failed=entry;forcedGrowth=separation.excess;cutIndex=separation.edge;}
                        continue;
                    }
                    if(forcedGrowth>0)continue;
                    var along=(bar.End.Rest-bar.Start.Rest).normalized;
                    bar.Fold=0;
                    for(int i=0;i<bar.Path.Length;i++){
                        var node=bar.Path[i];
                        float fold=Mathf.Max(Turn(node,along,true),ClampedTurn(node,along,true));
                        bar.Fold=Mathf.Max(bar.Fold,fold);
                        if(patch!=null&&!bearingFolds.Contains((bar,i)))continue;
                        if(fold<=worst||node.Distance>=reach||bar.Path.Length<2||
                            fold<Mathf.Max(Turn(node,along,false),ClampedTurn(node,along,false))+.0008f)continue;
                        int jointEdge=i==bar.Path.Length-1?i-1:i;
                        if(i>0&&i<bar.Path.Length-1&&
                            (bar.Path[i-1].Solved-local).sqrMagnitude<(bar.Path[i+1].Solved-local).sqrMagnitude)
                            jointEdge=i-1;
                        failed=entry;worst=fold;cutIndex=jointEdge;
                    }
                }
                if(failed.bar==null)break;
                var broken=failed.bar;
                var left=broken.Path[cutIndex];var right=broken.Path[cutIndex+1];
                var cut=left.Edges.FirstOrDefault(edge=>!edge.Tie&&!edge.Cut&&(edge.A==right||edge.B==right));
                if(cut==null)break;
                cut.Cut=true;
                broken.CutIndex=cutIndex;
                broken.Broken=true;failed.face.Steel--;
                opened.Add(failed);
                // After a cut the neighbours settle under the weights they still carry.
                LoadHangingWeight(.8f);
                Relax(8);
            }
            foreach(var grip in grips)
                grip.piece.T.position+=Root.TransformVector(grip.knots[0].Solved-grip.knots[0].Initial);
            foreach(var node in nodes)
                if(!node.Fixed&&node.Distance<relaxReach)
                    node.Local=node.Frame.InverseTransformPoint(Root.TransformPoint(node.Solved));
            if(MaterialFill==Fill.Steel)
                foreach(var node in nodes)
                    if(node.Cover!=null&&!node.Fixed&&!node.Cover.Group&&node.Distance<relaxReach)
                        node.Cover.T.localPosition=node.Cover.Rest+(node.Solved-node.Rest);
            foreach(var (face,bar) in opened){
                bar.BrokenA=CaptureSteelEnd(face,bar,true);
                bar.BrokenB=CaptureSteelEnd(face,bar,false);
            }
            return opened.Count==0?null:opened[0].face;
        }

        void RefreshRebar()
        {
            if(nodes.Count==0)return;
            RefreshRebarPins();
            foreach(var joint in drawnRebar)DrawBars(joint);
        }

        internal (Vector3 position,Vector3 rest,bool crossing,bool pinned)[] ReadRebarNodes()=>
            nodes.Select(node=>(node.World,Root.TransformPoint(node.Rest),node.Crossing,node.Fixed)).ToArray();

        internal (int id,Vector3 centre)[] ReadExposedRebar()=>
            exposedLinks.Values.Select(entry=>(entry.bar.Id,entry.bar.Middle.World)).ToArray();

        internal float LongestRodOverrun()
        {
            float excess=0;
            void Measure(Transform rod,float rest){
                if(rod&&rod.gameObject.activeInHierarchy)
                    excess=Mathf.Max(excess,rod.TransformVector(Vector3.up*2).magnitude-rest);
            }
            foreach(var (_,bar) in meshBars){
                if(bar.Rods==null)continue;
                for(int i=0;i<bar.Rods.Length;i++){
                    float length=Vector3.Distance(bar.Path[i].Rest,bar.Path[i+1].Rest);
                    Measure(bar.Rods[i],length);
                    if(i==bar.CutIndex){Measure(bar.TipA,length*.5f);Measure(bar.TipB,length*.5f);}
                }
            }
            return excess;
        }

        void IndexLinks()
        {
            int barId=0;
            foreach(var piece in Pieces)incidentLinks.Add(piece,new List<Joint>());
            for(int faceId=0;faceId<joints.Count;faceId++){
                var face=joints[faceId];
                face.FaceId=faceId;
                incidentLinks[face.A].Add(face);
                incidentLinks[face.B].Add(face);
                if(face.Bars==null)continue;
                foreach(var bar in face.Bars){bar.Id=barId++;meshBars.Add((face,bar));}
                face.Steel=face.Bars.Length;
            }
            if(meshBars.Count>0)BuildRebar();
        }

        IEnumerable<Joint> Incident(Piece piece)=>incidentLinks[piece];

        internal readonly struct StrandState
        {
            internal readonly int FaceId,PieceId,OtherId,BarId;
            internal readonly float Remaining;
            internal readonly Vector3 Seam,World,WorldA,WorldB,SupportVector;
            internal StrandState(int face,int piece,int other,int bar,float remaining,Vector3 seam,Vector3 a,Vector3 mid,Vector3 b,Vector3 owner)
            {
                FaceId=face;PieceId=piece;OtherId=other;BarId=bar;
                Remaining=remaining;Seam=seam;WorldA=a;WorldB=b;World=mid;
                SupportVector=remaining>0?World-owner:Vector3.zero;
            }
        }

        internal IEnumerable<StrandState> Strands(Piece piece)
        {
            if(!incidentLinks.TryGetValue(piece,out var faces))yield break;
            foreach(var face in faces){
                if(face.Bars==null)continue;
                foreach(var bar in face.Bars){
                    BarPoints(face,bar,out var a,out var mid,out var b);
                    if(bar.Broken)mid=(bar.BrokenA.Tip+bar.BrokenB.Tip)*.5f;
                    yield return new StrandState(face.FaceId,piece.Id,face.A==piece?face.B.Id:face.A.Id,
                        bar.Id,bar.Remaining,bar.Seam,a,mid,b,piece.T.position);
                }
            }
        }

        void TouchLinks(Piece piece,Vector3 hit,Vector3 direction,int power)
        {
            // A toy ball selects painted connection dots in a short screen-like stroke.
            const float dotRadius=.075f,strokeLength=.32f;
            direction=direction.normalized;
            BarSpan selected=null;
            float closest=dotRadius*dotRadius;
            foreach(var face in incidentLinks[piece]){
                if(face.Bars==null||face.Concrete>0)continue;
                foreach(var bar in face.Bars){
                    if(bar.Broken)continue;
                    BarPoints(face,bar,out _,out var mid,out _);
                    var delta=mid-hit;
                    float along=Mathf.Clamp(Vector3.Dot(delta,direction),0,strokeLength);
                    float distance=(delta-along*direction).sqrMagnitude;
                    if(distance<=closest){selected=bar;closest=distance;}
                }
            }
            if(selected!=null)BendNetwork(selected,hit,direction,power);
        }

        void PoseOnLinks(Piece piece)
        {
            Vector3 centre=Vector3.zero;
            int count=0;
            foreach(var bar in Strands(piece)){
                if(bar.Remaining<=0)continue;
                centre+=bar.Seam;
                count++;
            }
            if(count==0)return;
            Vector3 arm=piece.Rest-centre/count;
            var axis=Vector3.Cross(arm,Vector3.down);
            if(axis.sqrMagnitude<.000001f)return;
            var tilt=Quaternion.AngleAxis(14,axis.normalized);
            piece.T.localRotation=tilt;
            piece.T.localPosition=centre/count+tilt*Vector3.Scale(arm,piece.T.localScale);
        }
    }
}
