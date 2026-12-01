using System;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class GroundVehicle
    {
        const float TreadClearance=.003f, Gravity=9.81f, BreakLandingSpeed=4.65f;
        readonly MeshRenderer[][] sideGear=new MeshRenderer[2][];
        readonly float[] trackX=new float[2], trackHalfWidth=new float[2];
        readonly RaycastHit[] terrainHits=new RaycastHit[32];
        readonly RaycastHit[] contacts=new RaycastHit[4];
        readonly float[] contactHeights=new float[4];
        readonly float[] patchSupportY=new float[4];
        MeshRenderer[] mountedGear;
        Quaternion terrainTilt=Quaternion.identity;
        float fallSpeed, releaseSpeed;
        int airborneStart, beat;
        bool rebounding;
        RegisteredBelt looseBelt;
        int detached=-1;

        internal bool Airborne {get;private set;}
        internal int AirborneBeat {get;private set;}
        internal int LandingBeat {get;private set;}
        internal int LandingSide {get;private set;}
        internal float LandingSpeed {get;private set;}
        internal int ReleaseBeat {get;private set;}
        internal int SettledBeat {get;private set;}
        internal int DetachedSide=>detached;
        internal Transform ResidueRoot=>looseBelt?.Root;
        internal string ResidueId=>looseBelt?.Root.name;
        internal float SpeedAtRelease=>releaseSpeed;
        internal Vector3 ReleasePosition {get;private set;}
        internal long ProjectionTicks {get;private set;}
        internal int ProjectionCount {get;private set;}
        internal Vector3 GroundUp=>terrainTilt*Vector3.up;
        Quaternion BodyRotation=>terrainTilt*Quaternion.Euler(0,Heading,0);
        float Traction=>detached<0?1f:.5f;
        internal float TrackCentre(int side)=>trackX[side];
        internal int RetainedShoes(int side)=>model.TrackShoes(side).Count(r=>r.enabled);

        void InitTrackTerrain()
        {
            for(int side=0;side<2;side++){
                var shoes=model.TrackShoes(side);
                float minimum=shoes.Min(shoe=>shoe.bounds.min.x);
                float maximum=shoes.Max(shoe=>shoe.bounds.max.x);
                trackX[side]=(minimum+maximum)*.5f;
                trackHalfWidth[side]=(maximum-minimum)*.5f;
                sideGear[side]=shoes.Concat(model.TrackWheels(side)).ToArray();
            }
            mountedGear=sideGear[0].Concat(sideGear[1]).ToArray();
            InitTrackCompliance();
        }

        void ResetTrackTerrain()
        {
            if(looseBelt?.Root){looseBelt.Root.gameObject.SetActive(false);UnityEngine.Object.Destroy(looseBelt.Root.gameObject);}
            looseBelt=null;
            if(detached>=0)model.SetTrackDetached(detached,false);
            detached=-1;
            terrainTilt=Quaternion.identity;
            fallSpeed=releaseSpeed=0;
            airborneStart=beat=0;
            Airborne=rebounding=false;
            AirborneBeat=LandingBeat=ReleaseBeat=SettledBeat=0;
            LandingSide=-1;
            LandingSpeed=0;
            ProjectionTicks=0;ProjectionCount=0;
            Array.Clear(contacts,0,contacts.Length);
            Array.Fill(patchSupportY,float.NegativeInfinity);
            ResetTrackCompliance();
        }

        void UpdateTrackTerrain(Func<Collider,bool> blocks)
        {
            long timed=MeasureCompliance?System.Diagnostics.Stopwatch.GetTimestamp():0;
            if(FlexibleTracks)rubbleQueryCount=0;
            beat++;
            Array.Fill(patchSupportY,float.NegativeInfinity);
            Quaternion yaw=Quaternion.Euler(0,Heading,0);
            float length=half.z*.52f;
            float highest=float.NegativeInfinity;
            bool samePlane=true;
            for(int i=0;i<contacts.Length;i++){
                int side=i/2;
                var local=new Vector3(trackX[side],.39f,centre.z+(i%2==0?length:-length));
                var patch=new Vector3(trackHalfWidth[side],.008f,length);
                var point=Position+yaw*local;
                float shoeRise=0;
                var hit=Probe(point,patch,yaw,blocks);
                if(hit.collider&&UseSteelBearing?.Invoke()==true&&YardStrand(hit.collider)){
                    hit=MeasuredSteelSupport(hit,point,patch,yaw,blocks,i,out shoeRise);
                }
                contacts[i]=hit;
                contactHeights[i]=hit.collider?hit.point.y-shoeRise:float.NegativeInfinity;
                highest=Mathf.Max(highest,contactHeights[i]);
                if(!hit.collider||(UseSteelBearing?.Invoke()==true&&YardStrand(hit.collider))||hit.collider!=contacts[0].collider||
                    Vector3.Dot(hit.normal,contacts[0].normal)<.99995f)samePlane=false;
            }

            Quaternion target=terrainTilt;
            // A patch far below an edge contributes after landing, not while
            // the other end of the track is still supported by the upper deck.
            if(float.IsFinite(highest)){
                if(samePlane)target=Quaternion.FromToRotation(Vector3.up,contacts[0].normal);
                else{
                    float Height(int i)=>contactHeights[i]>=highest-.37f?contactHeights[i]:highest;
                    float width=trackX[1]-trackX[0];
                    float riseSide=(Height(2)+Height(3)-Height(0)-Height(1))*.5f;
                    float riseFront=(Height(0)+Height(2)-Height(1)-Height(3))*.5f;
                    var normal=yaw*new Vector3(-riseSide/width,1,-riseFront/(2*length));
                    target=Quaternion.FromToRotation(Vector3.up,normal);
                }
            }
            if(UseSteelBearing?.Invoke()==true)target=SteelSupportTilt(target,yaw,length);
            terrainTilt=LockFirstWallNose?Quaternion.identity:Quaternion.RotateTowards(terrainTilt,target,(Airborne?135f:245f)*Dt);
            model.Root.SetPositionAndRotation(Position,BodyRotation);

            float groundY=float.NegativeInfinity;
            int firstSide=-1;
            if(samePlane){
                long start=System.Diagnostics.Stopwatch.GetTimestamp();
                var contact=contacts[0];
                float gap=PlanarGearGap(ActiveGear(),contact.point,contact.normal);
                ProjectionTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-start;
                ProjectionCount++;
                groundY=Position.y+TreadClearance-gap;
                Array.Fill(patchSupportY,groundY);
                if(Airborne){
                    // Equal plane arrivals select the side whose original gear is closest.
                    firstSide=detached>=0?1-detached:
                        (PlanarGearGap(sideGear[0],contact.point,contact.normal)<=PlanarGearGap(sideGear[1],contact.point,contact.normal)?0:1);
                }
            }else{
                for(int i=0;i<contacts.Length;i++){
                    var hit=contacts[i];
                    if(!hit.collider)continue;
                    float gap=UseSteelBearing?.Invoke()==true&&YardStrand(hit.collider)?ActualRubbleGap(hit.collider,i/2,out _,true,i):
                        detached<0&&IsRubbleSurface?.Invoke(hit.collider)==true
                        ? FlexibleTracks?CachedRubbleGap(hit.collider,i/2):ActualRubbleGap(hit.collider,i/2,out _)
                        : FlexibleTracks?CachedPatchGap(i):PatchGearGap(ActiveSide(i/2),hit);
                    if(!float.IsFinite(gap))continue;
                    float required=Position.y+TreadClearance-gap;
                    patchSupportY[i]=required;
                    if(required>groundY){groundY=required;firstSide=i/2;}
                }
            }

            float y=Position.y;
            fallSpeed-=Gravity*Dt;
            float predicted=y+fallSpeed*Dt;
            int releasing=-1;
            if(groundY>=predicted || (!Airborne&&groundY>=y-.062f&&!rebounding)){
                Position=new Vector3(Position.x,groundY,Position.z);
                bool landed=Airborne&&fallSpeed<0;
                float impact=-fallSpeed;
                Airborne=false;
                fallSpeed=0;
                if(landed&&!rebounding){
                    AirborneBeat=airborneStart;LandingBeat=beat;LandingSide=firstSide;LandingSpeed=impact;
                    if(detached<0&&impact>=BreakLandingSpeed)releasing=firstSide;
                    if(impact>3.5f){fallSpeed=impact*.24f;Airborne=rebounding=true;}
                }else if(landed)rebounding=false;
            }else{
                if(!Airborne){Airborne=true;airborneStart=beat;}
                Position=new Vector3(Position.x,predicted,Position.z);
            }
            if(FlexibleTracks)ShapeMountedTracks(samePlane,releasing,blocks);
            if(releasing>=0)ReleaseTrack(releasing,yaw,blocks);
            AdvanceLooseBelt();
            if(MeasureCompliance)TrackContactTicks=System.Diagnostics.Stopwatch.GetTimestamp()-timed;
        }

        internal float MeasureFlatGearGap()=>PlanarGearGap(ActiveGear(),Vector3.zero,Vector3.up);
        internal Func<Collider,bool> IsCourseSurface {get;set;}
        internal float RearRunningGearZ()
        {
            float rear=hull.bounds.min.z;
            for(int side=0;side<2;side++)
                foreach(var part in ActiveSide(side))rear=Mathf.Min(rear,part.bounds.min.z);
            return rear;
        }

        internal bool TouchingAssembly(Transform assembly)
        {
            bool Owns(Collider collider)=>collider&&collider.transform.IsChildOf(assembly);
            if(Owns(currentBlock))return true;
            for(int i=0;i<contacts.Length;i++)
                if(Owns(contacts[i].collider)&&patchSupportY[i]>=Position.y-.032f)return true;
            var centre=hull.transform.TransformPoint(hull.center);
            return Physics.OverlapBox(centre,hull.size*.5f+Vector3.one*.009f,hull.transform.rotation,
                ~0,QueryTriggerInteraction.Ignore).Any(Owns);
        }
        internal float MeasurePatchGap(Collider surface,Vector3 point,int side)
        {
            var from=point+Vector3.up*.6f;
            return surface.Raycast(new Ray(from,Vector3.down),out var hit,.65f)?PatchGearGap(ActiveSide(side),hit):float.PositiveInfinity;
        }

        MeshRenderer[] ActiveGear()=>detached<0?mountedGear:sideGear[1-detached];
        MeshRenderer[] ActiveSide(int side)=>side==detached?model.TrackWheels(side):sideGear[side];

        bool WasGround(Collider collider)
        {
            // The support query has already found the upward face within reach.
            // A horizontal re-sweep of the pitched hull must not block on it.
            foreach(var hit in contacts)
                if(hit.collider==collider&&Mathf.Abs(hit.point.y-Position.y)<MaxStep+.09f)return true;
            return false;
        }

        bool ReachableIncline(Collider collider,Quaternion yaw,Vector3 direction,float travel)
        {
            if(UnsettledMasonryPanel?.Invoke(collider)==true)return false;
            bool scopedCourse=IsCourseSurface?.Invoke(collider)==true&&!collider.attachedRigidbody;
            if(!scopedCourse&&(collider is not BoxCollider box||box.transform.up.y<.90f||box.transform.up.y>.9999f))return false;
            float nose=half.z+travel;
            for(int side=0;side<2;side++){
                var point=Position+yaw*new Vector3(trackX[side],MaxStep+.06f,centre.z)+direction*nose;
                if(collider.Raycast(new Ray(point,Vector3.down),out var hit,MaxStep+.23f)&&
                   hit.normal.y>.90f&&(!scopedCourse||hit.normal.y<.99995f)&&hit.point.y<=Position.y+MaxStep)return true;
            }
            return false;
        }

        RaycastHit Probe(Vector3 origin,Vector3 halfPatch,Quaternion yaw,Func<Collider,bool> blocks)
        {
            RaycastHit best=default;
            int count=Physics.BoxCastNonAlloc(origin,halfPatch,Vector3.down,terrainHits,yaw,
                Mathf.Max(2.6f,origin.y+1),~0,QueryTriggerInteraction.Ignore);
            for(int i=0;i<count;i++){
                var hit=terrainHits[i];
                if(hit.distance>.0001f&&hit.normal.y>.34f&&blocks(hit.collider)&&
                    UnsettledMasonryPanel?.Invoke(hit.collider)!=true&&(!best.collider||hit.distance<best.distance))
                    best=hit;
            }
            return best;
        }

        float PatchGearGap(MeshRenderer[] gear,RaycastHit contact,bool fastProjection=false)
        {
            var bounds=contact.collider.bounds;
            bounds.Expand(.018f);
            float gap=float.PositiveInfinity;
            var face=contact.point;
            var normal=contact.normal;
            float slopeX=normal.x/normal.y,slopeZ=normal.z/normal.y;
            foreach(var renderer in gear){
                var box=renderer.bounds;
                if(box.max.x<bounds.min.x||box.min.x>bounds.max.x||box.max.z<bounds.min.z||box.min.z>bounds.max.z)continue;
                var mesh=renderer.GetComponent<MeshFilter>().sharedMesh;
                if(!fleetGearVertices.TryGetValue(mesh,out var vertices))
                    fleetGearVertices.Add(mesh,vertices=mesh.vertices);
                var matrix=renderer.localToWorldMatrix;
                if(fastProjection&&box.min.x>=bounds.min.x&&box.max.x<=bounds.max.x&&
                    box.min.z>=bounds.min.z&&box.max.z<=bounds.max.z)
                {
                    float x=matrix.m10+slopeX*matrix.m00+slopeZ*matrix.m20;
                    float y=matrix.m11+slopeX*matrix.m01+slopeZ*matrix.m21;
                    float z=matrix.m12+slopeX*matrix.m02+slopeZ*matrix.m22;
                    float offset=matrix.m13-face.y+slopeX*(matrix.m03-face.x)+slopeZ*(matrix.m23-face.z);
                    foreach(var vertex in vertices)
                        gap=Mathf.Min(gap,x*vertex.x+y*vertex.y+z*vertex.z+offset);
                    continue;
                }
                foreach(var vertex in vertices){
                    var point=matrix.MultiplyPoint3x4(vertex);
                    if(point.x<bounds.min.x||point.x>bounds.max.x||point.z<bounds.min.z||point.z>bounds.max.z)continue;
                    float surface=face.y-(point.x-face.x)*slopeX-(point.z-face.z)*slopeZ;
                    gap=Mathf.Min(gap,point.y-surface);
                }
            }
            return gap;
        }

        void ReleaseTrack(int side,Quaternion yaw,Func<Collider,bool> blocks)
        {
            model.Root.SetPositionAndRotation(Position,BodyRotation);
            var dir=yaw*Vector3.forward;
            var point=Position+yaw*new Vector3(trackX[side],0,2.1f);
            var footprint=new Vector3(.027f,.008f,.027f);
            var ground=Probe(point+Vector3.up*.4f,footprint,yaw,blocks);
            point.y=ground.collider?ground.point.y:Position.y;
            string id="testground-t34-track-"+(trackX[side]<0?"left":"right");
            looseBelt=CreateRegisteredBelt(model.TrackShoes(side),id,dir,point);
            for(int i=0;i<looseBelt.Clones.Length;i++){
                var end=looseBelt.Flats[i];
                ground=Probe(new Vector3(end.x,point.y+.42f,end.z),footprint,yaw,blocks);
                if(ground.collider)looseBelt.Flats[i].y+=ground.point.y-point.y;
            }
            detached=side;
            model.SetTrackDetached(side,true);
            ReleasePosition=Position;
            releaseSpeed=Speed;
            ReleaseBeat=beat;
            Debug.Log($"TESTGROUND_T34_TRACK release {beat} {id} landing={LandingSpeed:F3}");
        }

        void AdvanceLooseBelt()
        {
            if(looseBelt==null||SettledBeat!=0)return;
            float progress=Mathf.SmoothStep(0,1,(beat-ReleaseBeat)/23f);
            for(int i=0;i<looseBelt.Clones.Length;i++){
                var link=looseBelt.Clones[i];
                link.enabled=true;
                link.transform.localScale=looseBelt.Scales[i];
                link.transform.SetPositionAndRotation(Vector3.Lerp(looseBelt.Starts[i],looseBelt.Flats[i],progress),
                    Quaternion.Slerp(looseBelt.Rotations[i],looseBelt.FlatRotation,progress));
            }
            if(progress>=1){
                SettledBeat=beat;
                Debug.Log($"TESTGROUND_T34_TRACK land {beat} {ResidueId}");
            }
        }
    }
}
