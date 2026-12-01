using System;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        const int TrackStations=7;
        const float FullDroop=.050f, MaxCompression=.095f;
        readonly float[,] trackOffsets=new float[2,TrackStations];
        readonly Collider[] rubbleQuerySurfaces=new Collider[4];
        readonly int[] rubbleQuerySides=new int[4];
        readonly float[] rubbleQueryGaps=new float[4];
        readonly RaycastHit[] rubbleQueryHits=new RaycastHit[4];
        readonly float[] patchGaps=new float[4];
        readonly float[] rubbleLocalAt=new float[4], rubbleLift=new float[4];
        const int GuardSlots=4;
        readonly float[] guardAt=new float[2*GuardSlots],guardLift=new float[2*GuardSlots];
        readonly Collider[] guardSurfaces=new Collider[GuardSlots];
        readonly RaycastHit[] stationHits=new RaycastHit[24];
        readonly float[] trackBedY=new float[2];
        int rubbleQueryCount;
        float trackMinZ,trackMaxZ;
        internal bool FlexibleTracks {get;set;}
        internal bool MeasureCompliance {get;set;}
        internal long TrackContactTicks {get;private set;}
        internal int TrackContactProbes {get;private set;}
        internal float MaxTrackDroop {get;private set;}
        internal float MaxTrackCompression {get;private set;}
        internal int TrackExactRubbleQueries {get;private set;}
        internal int TrackFallbackSides {get;private set;}
        internal Collider[] TrackDetailSurfaces=Array.Empty<Collider>();

        void InitTrackCompliance()
        {
            for(int side=0;side<2;side++)trackBedY[side]=model.TrackShoes(side).Min(shoe=>shoe.bounds.min.y);
            var wheels=model.TrackWheels(0).Where(wheel=>wheel.gameObject.name.Contains("road wheel")).ToArray();
            trackMinZ=wheels.Min(wheel=>wheel.bounds.center.z)-.145f;
            trackMaxZ=wheels.Max(wheel=>wheel.bounds.center.z)+.145f;
        }

        void ResetTrackCompliance()
        {
            Array.Clear(trackOffsets,0,trackOffsets.Length);
            rubbleQueryCount=TrackContactProbes=TrackExactRubbleQueries=0;
            TrackContactTicks=0;
            MaxTrackDroop=MaxTrackCompression=0;
            TrackFallbackSides=0;
            if(MeasureCompliance)model.ResetTrackRoll();
        }

        float CachedRubbleGap(Collider surface,int side)
        {
            for(int i=0;i<rubbleQueryCount;i++)
                if(rubbleQuerySurfaces[i]==surface&&rubbleQuerySides[i]==side)return rubbleQueryGaps[i];
            int slot=rubbleQueryCount++;
            rubbleQuerySurfaces[slot]=surface;
            rubbleQuerySides[slot]=side;
            return rubbleQueryGaps[slot]=ActualRubbleGap(surface,side,out rubbleQueryHits[slot],true);
        }

        float CachedPatchGap(int patch)
        {
            var hit=contacts[patch];
            if(patch%2==1)
            {
                var previous=contacts[patch-1];
                if(hit.collider==previous.collider&&Vector3.Dot(hit.normal,previous.normal)>.999999f&&
                    Mathf.Abs(Vector3.Dot(hit.point-previous.point,hit.normal))<.000001f)
                    return patchGaps[patch-1];
            }
            return patchGaps[patch]=PatchGearGap(ActiveSide(patch/2),hit,true);
        }

        void ShapeMountedTracks(bool samePlane,int releasing,Func<Collider,bool> blocks)
        {
            float bodyRaise=Position.y-model.Root.position.y;
            model.Root.SetPositionAndRotation(Position,BodyRotation);
            TrackContactProbes=0;
            bool flat=FlatUnderTracks(samePlane);
            MaxTrackDroop=MaxTrackCompression=0;
            TrackFallbackSides=0;
            TrackExactRubbleQueries=rubbleQueryCount;
            float up=model.Root.up.y;
            for(int hit=0;hit<rubbleQueryCount;hit++)
            {
                if(!rubbleQueryHits[hit].collider)continue;
                rubbleLocalAt[hit]=model.Root.InverseTransformPoint(rubbleQueryHits[hit].point).z;
                rubbleLift[hit]=Mathf.Clamp((TreadClearance-rubbleQueryGaps[hit]-bodyRaise)/up,-FullDroop,MaxCompression);
            }
            for(int side=0;side<2;side++)
            {
                if(detached==side)continue;
                Array.Clear(guardLift,side*GuardSlots,GuardSlots);
                bool shaped=false;
                for(int i=0;i<TrackStations;i++)
                {
                    float z=Mathf.Lerp(trackMinZ,trackMaxZ,i/(TrackStations-1f));
                    var bottom=model.Root.TransformPoint(new Vector3(trackX[side],trackBedY[side],z));
                    float target=flat?0:TrackStationHeight(bottom,blocks,up);
                    if(releasing==side)target=trackOffsets[side,i];
                    // Let unloaded segments settle downward; a real top face can lift a segment immediately.
                    float offset=trackOffsets[side,i]=target>trackOffsets[side,i]&&!flat?target:
                        Mathf.MoveTowards(trackOffsets[side,i],target,.70f*Dt);
                    MaxTrackDroop=Mathf.Max(MaxTrackDroop,-offset);
                    MaxTrackCompression=Mathf.Max(MaxTrackCompression,offset);
                    shaped|=Mathf.Abs(offset)>.0001f;
                }
                int currentSide=side;
                if(!shaped&&rubbleQueryCount==0)continue;
                float Height(float z)=>Profile(currentSide,z,up);
                model.ShapeTrack(side,Height);
                if(releasing==side||!ConstrainShapedTrack(side,up,true))continue;
                model.ShapeTrack(side,Height);
                if(ConstrainShapedTrack(side,up,false))
                {
                    model.RestoreTrack(side);
                    TrackFallbackSides++;
                }
            }
        }

        bool ConstrainShapedTrack(int side,float up,bool revise)
        {
            int count=0;
            foreach(var surface in TrackDetailSurfaces)Include(surface);
            for(int i=side*2;i<side*2+2;i++)
            {
                var hit=contacts[i];
                if(hit.collider is BoxCollider&&hit.normal.y>.9999f)Include(hit.collider);
                else if(hit.collider&&IsRubbleSurface?.Invoke(hit.collider)==true)Include(hit.collider);
            }
            bool corrected=false;
            for(int i=0;i<count;i++)
            {
                var surface=guardSurfaces[i];
                float gap;
                Vector3 point;
                if(surface is BoxCollider box)
                    gap=HorizontalShoeGap(box,side,out point);
                else if(IsRubbleSurface?.Invoke(surface)==true)
                {
                    TrackExactRubbleQueries++;
                    gap=ActualRubbleGap(surface,side,out var actual,true);
                    point=actual.point;
                }
                else continue;
                if(!revise){if(gap<-.006f)return true;continue;}
                if(gap>=.001f)continue;
                int patch=side*GuardSlots+i;
                guardAt[patch]=model.Root.InverseTransformPoint(point).z;
                guardLift[patch]=Mathf.Min((.007f-gap)/up,.065f);
                corrected=true;
            }
            return corrected;

            void Include(Collider surface)
            {
                if(!surface||count==GuardSlots)return;
                for(int i=0;i<count;i++)if(guardSurfaces[i]==surface)return;
                var local=model.Root.InverseTransformPoint(surface.bounds.center);
                float radius=surface.bounds.extents.magnitude;
                if(Mathf.Abs(local.x-trackX[side])>radius+trackHalfWidth[side]||
                    local.z-radius>trackMaxZ+.21f||local.z+radius<trackMinZ-.23f)return;
                guardSurfaces[count++]=surface;
            }
        }

        float HorizontalShoeGap(BoxCollider face,int side,out Vector3 point)
        {
            var bounds=face.bounds;
            point=default;
            float gap=.003f;
            foreach(var shoe in model.TrackShoes(side))
            {
                var shoeBounds=shoe.bounds;
                if(shoeBounds.min.y>bounds.max.y+gap||shoeBounds.max.x<bounds.min.x||shoeBounds.min.x>bounds.max.x||
                    shoeBounds.max.z<bounds.min.z||shoeBounds.min.z>bounds.max.z)continue;
                var mesh=shoe.GetComponent<MeshFilter>().sharedMesh;
                if(!fleetGearVertices.TryGetValue(mesh,out var vertices))fleetGearVertices.Add(mesh,vertices=mesh.vertices);
                var matrix=shoe.localToWorldMatrix;
                foreach(var vertex in vertices)
                {
                    var candidate=matrix.MultiplyPoint3x4(vertex);
                    float distance=candidate.y-bounds.max.y;
                    if(distance>=gap||candidate.x<bounds.min.x||candidate.x>bounds.max.x||
                        candidate.z<bounds.min.z||candidate.z>bounds.max.z)continue;
                    gap=distance;
                    point=new Vector3(candidate.x,bounds.max.y,candidate.z);
                }
            }
            return gap;
        }

        bool FlatUnderTracks(bool samePlane)
        {
            if(!samePlane||Airborne||contacts[0].collider is not BoxCollider face)return false;
            for(int side=0;side<2;side++)
                for(int end=0;end<2;end++)
                {
                    var point=model.Root.TransformPoint(new Vector3(trackX[side],0,end==0?trackMinZ:trackMaxZ));
                    var local=face.transform.InverseTransformPoint(point)-face.center;
                    if(Mathf.Abs(local.x)>face.size.x*.5f||Mathf.Abs(local.z)>face.size.z*.5f)return false;
                }
            return true;
        }

        float TrackStationHeight(Vector3 bottom,Func<Collider,bool> blocks,float up)
        {
            TrackContactProbes++;
            var start=bottom+Vector3.up*.15f;
            int count=Physics.RaycastNonAlloc(start,Vector3.down,stationHits,.212f,~0,QueryTriggerInteraction.Ignore);
            float ground=float.NegativeInfinity;
            for(int i=0;i<count;i++)
            {
                var hit=stationHits[i];
                if(hit.normal.y>.34f&&blocks(hit.collider))ground=Mathf.Max(ground,hit.point.y);
            }
            return Mathf.Clamp((ground+TreadClearance-bottom.y)/up,-FullDroop,MaxCompression);
        }

        float Profile(int side,float z,float up)
        {
            float x=Mathf.InverseLerp(trackMinZ,trackMaxZ,z)*(TrackStations-1);
            int i=Mathf.Min((int)x,TrackStations-2);
            float height=Mathf.Lerp(trackOffsets[side,i],trackOffsets[side,i+1],x-i);
            for(int hit=0;hit<rubbleQueryCount;hit++)
            {
                if(rubbleQuerySides[hit]!=side||!rubbleQueryHits[hit].collider)continue;
                float influence=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.09f,.28f,Mathf.Abs(z-rubbleLocalAt[hit])));
                height=Mathf.Lerp(height,Mathf.Max(height,rubbleLift[hit]),influence);
            }
            // A probe can straddle a step edge. Give the full length of a
            // rigid shoe clearance at continuous box tops between the probes.
            if(height<.004f)
            {
                var bottom=model.Root.TransformPoint(new Vector3(trackX[side],trackBedY[side],z));
                for(int patch=side*2;patch<side*2+2;patch++)
                {
                    var hit=contacts[patch];
                    if(hit.collider is not BoxCollider face||hit.normal.y<.7f)continue;
                    float level=hit.point.y-(hit.normal.x*(bottom.x-hit.point.x)+hit.normal.z*(bottom.z-hit.point.z))/hit.normal.y;
                    if(level<bottom.y-FullDroop||level>bottom.y+MaxCompression)continue;
                    var local=face.transform.InverseTransformPoint(new Vector3(bottom.x,level,bottom.z))-face.center;
                    var scale=face.transform.lossyScale;
                    float dx=(Mathf.Abs(local.x)-face.size.x*.5f)*scale.x,dz=(Mathf.Abs(local.z)-face.size.z*.5f)*scale.z;
                    float nearby=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.033f,.083f,Mathf.Max(dx,dz)));
                    float limit=(level+TreadClearance-bottom.y)/up;
                    height=Mathf.Lerp(height,Mathf.Max(height,limit),nearby);
                }
            }
            float lift=0;
            for(int patch=side*GuardSlots;patch<(side+1)*GuardSlots;patch++)
            {
                float span=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.115f,.30f,Mathf.Abs(z-guardAt[patch])));
                lift=Mathf.Max(lift,guardLift[patch]*span);
            }
            return Mathf.Min(height+lift,MaxCompression);
        }
    }
}
