using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    // Any mounted concrete can become a support. Actual upward contact reactions
    // identify the pieces carrying a sustained load.
    internal sealed class ConcreteCompression : MonoBehaviour
    {
        internal const float ReferencePressure = 4950f;
        static HashSet<ConcreteCompression> previous = new(), sampled = new();
        static readonly HashSet<ConcreteCompression> foundationChecks = new();
        static readonly List<ConcreteCompression> finishedFoundationChecks = new();
        readonly List<(Specimen.Piece piece,Vector3 point,float impulse)> contacts=new();
        readonly HashSet<Rigidbody> sources=new();
        readonly HashSet<Specimen.Piece> loadedPieces=new();
        Specimen specimen;
        Bounds originalBounds;
        bool dirty=true, damaged, overloading;
        float hold,originalArea;
        Specimen.CompressionSection section;
        bool foundationDirty=true, foundationOverloading;
        float foundationHold;
        Specimen.Piece foundationTarget;
        List<Specimen.FoundationSection> foundations;
        internal bool SuppressFailure;
        internal int Failures {get;private set;}
        internal float Ratio {get;private set;}
        internal float Load {get;private set;}
        internal float Area=>damaged?section.Area:originalArea;
        internal float FullArea=>originalArea;
        internal float Height=>section.Height;
        internal float Clock {get;private set;}
        internal float Capacity {get;private set;}
        internal float SelfWeight {get;private set;}
        internal float FoundationRatio {get;private set;}
        internal int FoundationFailures {get;private set;}
        internal Specimen.Piece FirstFailedPiece {get;private set;}
        internal event Action<Specimen.Piece,Vector3,float> Failed;

        internal static void Mount(ConcreteWallRuntime member)
        {
            var pressure=member.gameObject.AddComponent<ConcreteCompression>();
            pressure.specimen=member.Wall;
            pressure.originalBounds=member.Wall.OriginalCompressionBounds();
            pressure.originalArea=pressure.originalBounds.size.x*pressure.originalBounds.size.z;
            pressure.specimen.Compression=pressure;
        }
        void OnDisable()
        {
            previous.Remove(this);
            sampled.Remove(this);
            foundationChecks.Remove(this);
            contacts.Clear();sources.Clear();
            hold=foundationHold=0;overloading=foundationOverloading=false;
        }

        internal static void BeginStep()
        {
            foreach(var support in previous){
                support.contacts.Clear();
                if(support.overloading||support.foundationOverloading)
                    foreach(var source in support.sources)if(source)source.WakeUp();
            }
        }
        internal static void EndStep(float seconds)
        {
            previous.ExceptWith(sampled);
            finishedFoundationChecks.Clear();
            foreach(var support in previous)support.Advance(seconds);
            foreach(var support in sampled)support.Advance(seconds);
            foreach(var support in foundationChecks)
                if(!previous.Contains(support)&&!sampled.Contains(support))support.Advance(seconds);
            foreach(var support in finishedFoundationChecks)foundationChecks.Remove(support);
            (previous,sampled)=(sampled,previous);
            sampled.Clear();
        }
        internal void InvalidateSection()
        {
            dirty=foundationDirty=true;
            if(damaged&&isActiveAndEnabled)foundationChecks.Add(this);
        }
        internal void DamageChanged()
        {
            damaged=true;
            InvalidateSection();
            foreach(var source in sources)if(source)source.WakeUp();
        }

        internal void Sample(Rigidbody source,Specimen.Piece piece,Vector3 point,Vector3 normal,float speed,float impulse)
        {
            if(!isActiveAndEnabled||normal.y<.65f||impulse<=.0001f)return;
            if(sources.Count>=16)sources.RemoveWhere(body=>!body);
            sources.Add(source);
            // Treat settled weight independently from transient impact.
            if(Mathf.Abs(speed)>.24f)return;
            contacts.Add((piece,point,impulse*normal.y));
            sampled.Add(this);
        }

        void Advance(float dt)
        {
            int priorFailures=Failures;
            AdvanceContact(dt);
            if(damaged&&Failures==priorFailures)AdvanceFoundation(dt);
        }

        void AdvanceContact(float dt)
        {
            Load=0;Ratio=0;Clock=0;Capacity=ReferencePressure*specimen.ConcreteStrength*Area;
            if(contacts.Count==0){
                hold=0;overloading=false;return;
            }
            Load=contacts.Sum(c=>c.impulse)/dt;
            if(!damaged)return;
            var current=new HashSet<Specimen.Piece>(contacts.Select(c=>c.piece));
            if(dirty||!loadedPieces.SetEquals(current)){
                section=specimen.MeasureCompressionSection(current,originalBounds);
                loadedPieces.Clear();
                loadedPieces.UnionWith(current);
                dirty=false;
            }
            float impulse=0;
            var point=Vector3.zero;
            foreach(var c in contacts){
                impulse+=c.impulse;
                point+=c.point*c.impulse;
            }
            if(section.Area<.0001f||section.WeakPiece==null){
                hold=0;overloading=false;return;
            }
            point/=impulse;
            Capacity=ReferencePressure*specimen.ConcreteStrength*section.Area;
            Ratio=SectionRatio(section,point-transform.position,Load);
            hold=SustainedOverload.Accumulate(hold,Ratio,dt);
            Clock=hold;
            if(!SustainedOverload.Fails(hold)){overloading=Ratio>1;return;}
            if(SuppressFailure)return;
            var failure=section.WeakPiece;
            if(failure.Group){InvalidateSection();return;}
            Fracture(section,Ratio,Load);
            hold=0;overloading=false;
        }

        float SectionRatio(Specimen.CompressionSection span,Vector3 local, float load)
        {
            float x=Mathf.Clamp(local.x,span.Bounds.min.x,span.Bounds.max.x);
            float z=Mathf.Clamp(local.z,span.Bounds.min.z,span.Bounds.max.z);
            float lever=Vector2.Distance(new Vector2(x,z),new Vector2(local.x,local.z));
            float width=Mathf.Max(.02f,Mathf.Min(span.Bounds.size.x,span.Bounds.size.z));
            return SustainedOverload.Ratio(SustainedOverload.Demand(load,lever,width),ReferencePressure*specimen.ConcreteStrength*span.Area);
        }

        void AdvanceFoundation(float dt)
        {
            if(foundationDirty){
                foundations=specimen.MeasureFoundations();
                foundationDirty=false;
            }
            SelfWeight=FoundationRatio=0;
            Specimen.CompressionSection overloaded=default;
            float loadAtOverload=0;
            foreach(var support in foundations){
                float weight=support.Mass*Physics.gravity.magnitude;
                float load=weight;
                var moment=support.Centre*weight;
                foreach(var contact in contacts){
                    if(!support.Pieces.Contains(contact.piece))continue;
                    float reaction=contact.impulse/dt;
                    load+=reaction;
                    moment+=(contact.point-transform.position)*reaction;
                }
                float ratio=SectionRatio(support.Section,moment/load,load);
                if(ratio<=FoundationRatio)continue;
                SelfWeight=weight;
                FoundationRatio=ratio;
                overloaded=support.Section;
                loadAtOverload=load;
            }
            var target=FoundationRatio>1?overloaded.WeakPiece:null;
            if(foundationTarget!=target){foundationHold=0;foundationTarget=target;}
            foundationOverloading=target!=null;
            if(!foundationOverloading){
                finishedFoundationChecks.Add(this);
                return;
            }
            foundationHold=SustainedOverload.Accumulate(foundationHold,FoundationRatio,dt);
            if(SuppressFailure||!SustainedOverload.Fails(foundationHold))return;
            FoundationFailures++;
            Fracture(overloaded,FoundationRatio,loadAtOverload);
            foundationHold=0;
        }

        void Fracture(Specimen.CompressionSection span,float ratio,float load)
        {
            var failure=span.WeakPiece;
            var target=transform.position+span.Point;
            specimen.DamageByCompression(failure,target,Vector3.down,5f+Mathf.Min(6f,ratio*1.3f));
            Failures++;
            FirstFailedPiece??=failure;
            Failed?.Invoke(failure,target,load);
            InvalidateSection();
        }
    }

    internal sealed partial class Specimen
    {
        internal ConcreteCompression Compression;
        internal struct CompressionSection
        {
            internal float Area,Height;
            internal Bounds Bounds;
            internal Piece WeakPiece;
            internal Vector3 Point;
        }
        internal sealed class FoundationSection
        {
            internal readonly HashSet<Piece> Pieces=new();
            internal float Mass;
            internal Vector3 Centre;
            internal CompressionSection Section;
        }

        internal List<FoundationSection> MeasureFoundations()
        {
            var results=new List<FoundationSection>();
            var visited=new HashSet<Piece>();
            var queue=new Queue<Piece>();
            foreach(var start in Pieces){
                if(start.Group||start.Foot<=0||!visited.Add(start))continue;
                var foundation=new FoundationSection();
                var span=new CompressionSection();
                float largest=0;
                queue.Enqueue(start);
                while(queue.Count!=0){
                    var piece=queue.Dequeue();
                    foundation.Pieces.Add(piece);
                    foundation.Mass+=piece.Weight;
                    foundation.Centre+=(piece.T.position-Root.position)*piece.Weight;
                    if(piece.Foot>0){
                        if(piece.AfterSpall==null)AccumulateFoot(piece,piece.Cell,ref span,ref largest);
                        else foreach(var remnant in piece.AfterSpall)AccumulateFoot(piece,remnant,ref span,ref largest);
                    }
                    foreach(var joint in Incident(piece)){
                        if(!joint.Live)continue;
                        var next=joint.A==piece?joint.B:joint.A;
                        if(!next.Group&&visited.Add(next))queue.Enqueue(next);
                    }
                }
                if(span.Area<=.0001f||foundation.Mass<=0)continue;
                foundation.Section=span;
                foundation.Centre/=foundation.Mass;
                results.Add(foundation);
            }
            return results;
        }

        void AccumulateFoot(Piece piece,PowerWall.Cell solid,ref CompressionSection span,ref float largest)
        {
            foreach(var face in solid.Faces){
                // Only material on the original bearing face can carry the foundation load.
                if(face.Normal.y>-.999f||Mathf.Abs(face.Centre.y+piece.Size.y*.5f)>.00015f)continue;
                var first=piece.T.TransformPoint(face.Loop[0]-piece.Cell.Centre)-Root.position;
                var last=first;
                var centre=first;
                var bounds=new Bounds(first,Vector3.zero);
                float twice=0;
                for(int i=1;i<face.Loop.Length;i++){
                    var point=piece.T.TransformPoint(face.Loop[i]-piece.Cell.Centre)-Root.position;
                    twice+=(last.x-first.x)*(point.z-first.z)-(last.z-first.z)*(point.x-first.x);
                    bounds.Encapsulate(point);
                    centre+=point;
                    last=point;
                }
                float area=Mathf.Abs(twice)*.5f;
                if(area<.000015f)continue;
                if(span.Area==0)span.Bounds=bounds;else span.Bounds.Encapsulate(bounds);
                span.Area+=area;
                if(area<=largest)continue;
                largest=area;span.WeakPiece=piece;span.Point=centre/face.Loop.Length;
            }
        }
        internal Bounds OriginalCompressionBounds()
        {
            var first=Pieces[0];
            var bounds=new Bounds(Root.TransformVector(first.Cell.Points[0]+first.Offset),Vector3.zero);
            foreach(var piece in Pieces)
                foreach(var point in piece.Cell.Points)bounds.Encapsulate(Root.TransformVector(point+piece.Offset));
            return bounds;
        }

        internal void DamageByCompression(Piece piece,Vector3 contact,Vector3 normal,float work)
        {
            Vector3 materialPoint=piece.Rest+piece.T.InverseTransformPoint(contact);
            int level=Mathf.Clamp(Mathf.RoundToInt((work-.31f)/.33f),4,34);
            if(DamageConcrete(piece,contact,materialPoint,normal,work,level,true)){
                Resolve();
                RefreshRebar();
                Physics.SyncTransforms();
            }
        }

        internal CompressionSection MeasureCompressionSection(HashSet<Piece> bearing,Bounds originalBounds)
        {
            var visited=new HashSet<Piece>();
            var connected=new List<Piece>();
            var queue=new Queue<Piece>();
            var branch=new List<Piece>();
            foreach(var start in bearing){
                if(start.Group||!visited.Add(start))continue;
                bool rooted=false;
                queue.Enqueue(start);
                while(queue.Count>0){
                    var piece=queue.Dequeue();
                    rooted|=piece.Foot>0;
                    branch.Add(piece);
                    foreach(var joint in Incident(piece)){
                        // Rebar can still hang a cracked chunk. Its gap is no longer
                        // part of the continuous concrete section under compression.
                        if(joint.Concrete<=0)continue;
                        var next=joint.A==piece?joint.B:joint.A;
                        if(!next.Group&&visited.Add(next))queue.Enqueue(next);
                    }
                }
                if(rooted)connected.AddRange(branch);
                branch.Clear();
            }
            if(connected.Count==0)return default;
            var geometry=connected.OrderBy(p=>p.Id).SelectMany(p=>(p.AfterSpall??
                    new List<PowerWall.Cell>{p.Cell}).Select(cell=>(piece:p,
                points:cell.Faces.Select(f=>f.Loop.Select(v=>
                    p.T.TransformPoint(v-p.Cell.Centre)-Root.position).ToArray()).ToArray()))).ToArray();
            var best=new CompressionSection{Area=float.PositiveInfinity};
            const int slices=17;
            for(int i=0;i<slices;i++){
                float height=originalBounds.min.y+originalBounds.size.y*(i+.45f)/slices;
                float area=0,largestArea=0;
                bool found=false;
                var bounds=new Bounds();
                var weakPoint=Vector3.zero;
                Piece loaded=null;
                foreach(var (piece,faces) in geometry){
                    var section=SectionPolygon(faces,height);
                    if(section.Count<3)continue;
                    Vector3 centre=section.Aggregate(Vector3.zero,(sum,p)=>sum+p)/section.Count;
                    section.Sort((a,b)=>Mathf.Atan2(a.z-centre.z,a.x-centre.x).CompareTo(Mathf.Atan2(b.z-centre.z,b.x-centre.x)));
                    float twice=0;
                    for(int j=0;j<section.Count;j++){
                        var a=section[j];var b=section[(j+1)%section.Count];
                        twice+=a.x*b.z-b.x*a.z;
                        if(!found){bounds=new Bounds(a,Vector3.zero);found=true;}else bounds.Encapsulate(a);
                    }
                    float contribution=Mathf.Abs(twice)*.5f;
                    if(contribution<.000015f)continue;
                    area+=contribution;
                    // Within the narrowest section, fail a piece carrying a
                    // substantial part of the load so an edge sliver cannot
                    // shield the rest of the section for several cycles.
                    if(contribution>largestArea){largestArea=contribution;loaded=piece;weakPoint=centre;}
                }
                if(area>.0001f&&area<best.Area)
                    best=new CompressionSection{Area=area,Height=height,Bounds=bounds,WeakPiece=loaded,Point=weakPoint};
            }
            return float.IsFinite(best.Area)?best:default;
        }
        static List<Vector3> SectionPolygon(Vector3[][] faces,float height)
        {
            var hits=new List<Vector3>();
            foreach(var loop in faces)for(int i=0;i<loop.Length;i++){
                var a=loop[i];var b=loop[(i+1)%loop.Length];
                if((a.y<height)==(b.y<height))continue;
                var hit=Vector3.LerpUnclamped(a,b,(height-a.y)/(b.y-a.y));
                if(!hits.Exists(p=>(p-hit).sqrMagnitude<1e-9f))hits.Add(hit);
            }
            return hits;
        }
    }
}
