using System;
using System.Collections.Generic;
using System.Linq;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        const float BrickCourse=.245f;
        internal enum MasonryForm { HardWall, SoftWall, Column }
        internal static string MasonryName(MasonryForm form)=>form switch {
            MasonryForm.SoftWall=>"S", MasonryForm.Column=>"P", _=>"H"
        };
        MasonryForm masonryForm;
        float mortarScale=1f, brickScale=1f;
        internal BoxCollider MasonryPoseObstacle {get;set;}
        internal sealed class MasonryUnit
        {
            internal int Id,Row,Section;
            internal Bounds Rest;
            internal Quaternion Rotation;
            internal Piece Left,Right,Focus;
            internal readonly MasonryMotion Motion=new();
            internal float LastPush=float.NegativeInfinity;
            internal bool PoseLimited;
        }

        readonly List<StyledBrickSpan> masonryGeometry=new();
        PhysicsMaterial masonryContact;
        readonly List<MasonryUnit> masonryUnits=new();
        readonly HashSet<MasonryUnit> rebounding=new();
        internal int SplitBricks=>masonryUnits.Count(IsSplit);
        internal bool CheckInitialMasonrySupport()
        {
            Resolve();
            return Free==0;
        }

        const float FullMasonryFoot=1.22f;
        const float SupportMassPerArea=2200f;
        const float MortarHoldPerUnit=24f;

        bool ReleaseOverloadedMasonry(List<Piece> group)
        {
            var feet=group.Where(piece=>piece.Foot>0).ToArray();
            if(feet.Length==group.Count)return false;
            var mass=0f;
            var centroid=Vector3.zero;
            foreach(var piece in group){
                mass+=piece.Mass;
                centroid+=Root.InverseTransformPoint(piece.T.TransformPoint(piece.BrickLocalBounds.center))*piece.Mass;
            }
            centroid/=mass;
            var min=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
            var max=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
            float supportMass=0;
            foreach(var piece in feet){
                var shape=piece.BrickLocalBounds;
                var matrix=Root.worldToLocalMatrix*piece.T.localToWorldMatrix;
                var center=matrix.MultiplyPoint3x4(shape.center);
                var x=matrix.MultiplyVector(Vector3.right*shape.extents.x);
                var z=matrix.MultiplyVector(Vector3.forward*shape.extents.z);
                var retained=Mathf.Clamp01(piece.Foot/FullMasonryFoot);
                var spread=new Vector2(Mathf.Abs(x.x)+Mathf.Abs(z.x),Mathf.Abs(x.z)+Mathf.Abs(z.z))*Mathf.Sqrt(retained);
                var foot=new Vector2(center.x,center.z);
                min=Vector2.Min(min,foot-spread);max=Vector2.Max(max,foot+spread);
                supportMass+=shape.size.x*shape.size.z*retained*SupportMassPerArea;
            }
            var centreOnGround=new Vector2(centroid.x,centroid.z);
            var nearest=new Vector2(Mathf.Clamp(centroid.x,min.x,max.x),Mathf.Clamp(centroid.z,min.y,max.y));
            float lever=Vector2.Distance(centreOnGround,nearest);
            if(mass<=supportMass&&lever<.006f)return false;
            var footingSeams=feet.SelectMany(Incident).Distinct().Where(j=>j.Live&&
                j.MortarNormal!=Vector3.zero&&(j.A.Foot>0)!=(j.B.Foot>0)).ToArray();
            float hold=footingSeams.Sum(j=>j.Concrete)*MortarHoldPerUnit;
            if(mass<=supportMass&&mass*lever<=hold)return false;
            // Open the first course of mortar outside the footprint. A
            // staggered wall naturally leaves a stepped edge along that cut.
            var overhang=centreOnGround-nearest;
            if(lever>.015f){
                var outward=overhang/lever;
                var verge=Vector2.Dot(nearest,outward);
                var unsupported=new HashSet<Piece>(group.Where(piece=>piece.Foot<=0&&
                    Vector2.Dot(new Vector2(piece.Brick.Rest.center.x,piece.Brick.Rest.center.z),outward)>
                    verge+.12f*piece.Brick.Rest.center.y));
                var split=unsupported.SelectMany(Incident).Distinct().Where(j=>j.Live&&j.MortarNormal!=Vector3.zero&&
                    unsupported.Contains(j.A)!=unsupported.Contains(j.B)).ToArray();
                if(split.Length>0){
                    foreach(var seam in split)seam.Concrete=0;
                    Tip(unsupported);
                    return true;
                }
            }
            foreach(var seam in footingSeams)seam.Concrete=0;
            if(footingSeams.Length>0)Tip(group.Where(piece=>piece.Foot<=0));
            return footingSeams.Length>0;

            void Tip(IEnumerable<Piece> released)
            {
                ObserveGravityRelease(feet.Length,released.Count());
                // Approximate the angular speed acquired while the overloaded
                // connection yields, then leave the fall to the rigid bodies.
                var pivotOffset=Root.TransformDirection(new Vector3(overhang.x,0,overhang.y));
                var angular=Vector3.Cross(pivotOffset,Physics.gravity)*(.17f/Mathf.Max(.45f,centroid.y*centroid.y));
                foreach(var piece in released)piece.SupportTip+=Vector3.ClampMagnitude(angular,1.8f);
            }
        }

        internal int LeaveMasonryFootingForProof(bool outer)
        {
            var baseCourse=masonryUnits.Where(unit=>unit.Row==0).ToArray();
            var full=baseCourse.Where(unit=>unit.Rest.size.x>.5f);
            var keep=outer?full.OrderBy(unit=>unit.Rest.center.x).First():
                full.OrderBy(unit=>Mathf.Abs(unit.Rest.center.x)).First();
            var removed=new HashSet<Piece>(baseCourse.Where(unit=>unit!=keep).SelectMany(unit=>new[]{unit.Left,unit.Right}));
            foreach(var piece in removed){
                piece.T.gameObject.SetActive(false);
                foreach(var collider in piece.T.GetComponents<MeshCollider>())app.Targets.Remove(collider);
            }
            Pieces.RemoveAll(removed.Contains);
            joints.RemoveAll(j=>removed.Contains(j.A)||removed.Contains(j.B));
            masonryUnits.RemoveAll(unit=>removed.Contains(unit.Left));
            incidentLinks.Clear();
            IndexLinks();
            Physics.SyncTransforms();
            Resolve();
            return keep.Id;
        }

        internal int LiveSeam => joints.Count(j=>j.Live && j.A.Brick.Section!=j.B.Brick.Section);

        internal int CrossingBricks(float boundary)=>masonryUnits.Count(u=>u.Rest.min.x<boundary-.01f&&u.Rest.max.x>boundary+.01f);
        internal int CrossBedLinks=>joints.Count(j=>j.Live&&j.A.Brick.Section!=j.B.Brick.Section&&j.MortarNormal==Vector3.up);
        void BuildMasonry(CampusKit kit,MasonryForm form,float[] centres,bool bondSections,bool runningBond)
        {
            masonryForm=form;
            if(form==MasonryForm.SoftWall){mortarScale=.60f;brickScale=.70f;}
            masonryContact=new PhysicsMaterial("Clay on clay"){
                dynamicFriction=.56f,staticFriction=.66f,bounciness=.01f,
                frictionCombine=PhysicsMaterialCombine.Maximum,bounceCombine=PhysicsMaterialCombine.Minimum
            };
            if(form==MasonryForm.Column){
                // Five solid strips fill each course. Alternate their direction
                // to tie across the joints in the course below.
                for(int strip=-2;strip<=2;strip++)AddMasonryStrip(kit,1.15f,.575f,strip*.23f,true);
                JoinMasonryColumn();
            }else{
                var offsets=centres??new[]{0f};
                if(runningBond){
                    for(int i=1;i<offsets.Length;i++)
                        if(Mathf.Abs(offsets[i]-offsets[i-1]-3.52f)>.0001f)throw new ArgumentException("Running bond requires consecutive S wall modules");
                    AddMasonryStrip(kit,3.52f*offsets.Length,3.52f/6,0,false,(offsets[0]+offsets[^1])*.5f,sectionCentres:offsets);
                }else for(int i=0;i<offsets.Length;i++)AddMasonryStrip(kit,3.52f,.60f,0,false,offsets[i],i);
                JoinMasonryWall(bondSections);
                masonryUnits.Sort((a,b)=>a.Row!=b.Row?a.Row.CompareTo(b.Row):a.Id.CompareTo(b.Id));
            }
            IndexLinks();
        }

        void AddMasonryStrip(CampusKit kit,float width,float brickWidth,float depth,bool alternate,float centreX=0,int section=0,float[] sectionCentres=null)
        {
            var edge=Vector3.right*width*.5f;
            var geometry=new StyledBrickSpan(kit,Root,-edge,edge,SoftMasonryMaterial.Seed,
                new BrickWallSpec{width=width,brickWidth=brickWidth,height=1.959f,profile="B",
                    seededCuts=masonryForm==MasonryForm.SoftWall&&!SoftMasonryMaterial.HistoricalComparison});
            masonryGeometry.Add(geometry);
            var halves=geometry.root.Cast<Transform>().ToArray();
            if(halves.Length==0||halves.Length%2!=0)throw new InvalidOperationException("Expected paired clay geometry.");
            for(int i=0;i<halves.Length;i+=2){
                Bounds bounds=BoundsInWall(halves[i]);
                bounds.Encapsulate(BoundsInWall(halves[i+1]));
                int row=Mathf.FloorToInt(bounds.center.y/BrickCourse);
                bool turned=alternate&&row%2==1;
                var orientation=turned?Quaternion.Euler(0,90,0):Quaternion.identity;
                var position=orientation*(Vector3.forward*depth)+Vector3.right*centreX;
                bounds.center=orientation*bounds.center+position;
                if(turned)bounds.size=new Vector3(bounds.size.z,bounds.size.y,bounds.size.x);
                if(sectionCentres!=null)section=Mathf.Clamp(Mathf.FloorToInt((bounds.center.x-sectionCentres[0]+1.76f+.00001f)/3.52f),0,sectionCentres.Length-1);
                var unit=new MasonryUnit{Id=masonryUnits.Count,Section=section,Rest=bounds,Row=row,Rotation=orientation};
                unit.Left=AddBrickHalf(unit,halves[i],position);unit.Right=AddBrickHalf(unit,halves[i+1],position);
                // The internal prefracture is a stronger bond than any mortar edge.
                joints.Add(new Joint{A=unit.Left,B=unit.Right,At=bounds.center,Concrete=2.25f*brickScale});
                masonryUnits.Add(unit);
            }
        }

        void JoinMasonryWall(bool bondSections)
        {
            foreach(var a in masonryUnits)foreach(var b in masonryUnits){
                if(!bondSections&&a.Section!=b.Section)continue;
                if(a.Row==b.Row&&a.Rest.center.x<b.Rest.center.x&&Mathf.Abs(a.Rest.max.x-b.Rest.min.x)<.032f){
                    var at=new Vector3((a.Rest.max.x+b.Rest.min.x)*.5f,a.Rest.center.y,0);
                    AddMortar(a,b,at,Vector3.right,1f);
                }
                if(b.Row!=a.Row+1)continue;
                float start=Mathf.Max(a.Rest.min.x,b.Rest.min.x),end=Mathf.Min(a.Rest.max.x,b.Rest.max.x);
                if(end-start<=.045f)continue;
                var bed=new Vector3((start+end)*.5f,(a.Rest.max.y+b.Rest.min.y)*.5f,0);
                AddMortar(a,b,bed,Vector3.up,Mathf.Clamp((end-start)*3.5f,.55f,1.15f));
            }
        }

        void JoinMasonryColumn()
        {
            foreach(var a in masonryUnits)foreach(var b in masonryUnits){
                var lo=Vector3.Max(a.Rest.min,b.Rest.min);
                var hi=Vector3.Min(a.Rest.max,b.Rest.max);
                var overlap=hi-lo;
                var centre=(lo+hi)*.5f;
                if(b.Row==a.Row+1&&overlap.x>.045f&&overlap.z>.045f){
                    float capacity=Mathf.Clamp(overlap.x*overlap.z*(3.5f/.23f),.30f,1.15f);
                    var spread=overlap.x>=overlap.z?Vector3.right*overlap.x:Vector3.forward*overlap.z;
                    AddMortar(a,b,centre,Vector3.up,capacity,spread*.37f);
                }
                if(a.Row!=b.Row||a.Id>=b.Id)continue;
                if(overlap.x>=-.032f&&overlap.x<.002f&&overlap.z>.045f)
                    AddMortar(a,b,centre,Vector3.right*Mathf.Sign(b.Rest.center.x-a.Rest.center.x),overlap.z/.23f,
                        Vector3.forward*overlap.z*.37f);
                if(overlap.z>=-.032f&&overlap.z<.002f&&overlap.x>.045f)
                    AddMortar(a,b,centre,Vector3.forward*Mathf.Sign(b.Rest.center.z-a.Rest.center.z),overlap.x/.23f,
                        Vector3.right*overlap.x*.37f);
            }
        }

        static Bounds BoundsInWall(Transform half)
        {
            var bounds=half.GetComponent<MeshFilter>().sharedMesh.bounds;
            bounds.center+=half.localPosition;
            return bounds;
        }

        Piece AddBrickHalf(MasonryUnit unit,Transform half,Vector3 position)
        {
            var size=unit.Rest.size;
            var rest=unit.Rotation*half.localPosition+position;
            half.SetParent(Root,false);
            half.SetLocalPositionAndRotation(rest,unit.Rotation);
            half.gameObject.layer=app.CollisionLayer;
            var p=new Piece{Id=Pieces.Count,Owner=this,Brick=unit,Rest=rest,T=half,Size=size,
                Foot=unit.Row==0?FullMasonryFoot:0,BrickWeight=Mathf.Max(.75f,73.5f*size.x*size.y*size.z)};
            p.BrickShapes=half.GetComponents<MeshCollider>();
            foreach(var collider in p.BrickShapes){
                collider.sharedMaterial=masonryContact;
                collider.contactOffset=.0018f;
                if(!p.Hull)p.Hull=collider;
                if(p.Hull==collider)p.BrickLocalBounds=collider.sharedMesh.bounds;
                else p.BrickLocalBounds.Encapsulate(collider.sharedMesh.bounds);
                app.Targets.Add(collider,p);
            }
            if(!p.Hull)throw new InvalidOperationException("Clay half has no collision hull.");
            Pieces.Add(p);
            return p;
        }

        void AddMortar(MasonryUnit a,MasonryUnit b,Vector3 centre,Vector3 normal,float capacity)
            =>AddMortar(a,b,centre,normal,capacity,Vector3.forward*.096f);

        void AddMortar(MasonryUnit a,MasonryUnit b,Vector3 centre,Vector3 normal,float capacity,Vector3 spread)
        {
            // Sample both faces. Either can let go while the opposite edge still carries.
            foreach(float side in new[]{-1f,1f}){
                var at=centre+spread*side;
                joints.Add(new Joint{A=ClosestHalf(a,at),B=ClosestHalf(b,at),At=at,
                    MortarNormal=normal,Concrete=.80f*capacity*mortarScale});
            }
        }

        Piece ClosestHalf(MasonryUnit unit,Vector3 at)
        {
            // Bond ownership is intrinsic to the masonry, including in a rotated house wall.
            return (unit.Left.Rest-at).sqrMagnitude<=(unit.Right.Rest-at).sqrMagnitude?unit.Left:unit.Right;
        }

        IEnumerable<Joint> AroundBrick(MasonryUnit unit)=>Incident(unit.Left).Concat(Incident(unit.Right)).Distinct();
        bool IsSplit(MasonryUnit unit)=>Incident(unit.Left).Any(j=>j.MortarNormal==Vector3.zero&&!j.Live);
        internal int PushTargetId(Piece p)=>p.Brick!=null&&!IsSplit(p.Brick)?p.Brick.Left.Id:p.Id;
        internal void TouchMasonryForPush(Piece p,float time)
        {
            if(p.Brick!=null&&!p.Group)p.Brick.LastPush=time;
        }

        internal int LoadMasonryPush(Piece piece,Vector3 point,Vector3 direction,float work,float urgency)
        {
            var original=piece.Rest+piece.Brick.Rotation*piece.T.InverseTransformPoint(point);
            return DamageMasonry(piece,original,direction,work,false,urgency);
        }

        internal void ResolveMasonryPush()=>Resolve();

        internal bool CanCrushMasonry(Piece piece)=>piece.Brick!=null&&!IsSplit(piece.Brick);

        internal bool OpenCrushedMasonrySeam(Piece piece)
        {
            var seam=Incident(piece.Brick.Left).FirstOrDefault(joint=>joint.MortarNormal==Vector3.zero&&joint.Live);
            if(seam==null)return false;
            seam.Concrete=0;
            return true;
        }

        internal bool YieldDrivenMasonryPanel(IReadOnlyList<Piece> contacts,Vector3 worldPoint,Vector3 worldImpulse,float work,float urgency)
        {
            if(masonryForm==MasonryForm.Column||contacts.Count<3||urgency<=0)return false;
            var loaded=contacts.Select(piece=>piece.Brick).Distinct().ToArray();
            if(loaded.Select(unit=>unit.Row).Distinct().Count()<2)return false;
            float left=loaded.Min(unit=>unit.Rest.min.x),right=loaded.Max(unit=>unit.Rest.max.x);
            if(right-left<2*BrickCourse)return false;

            // Follow the living mortar from the bearing patch. A running bond
            // can carry the courses above it, including a staggered edge.
            var panel=new HashSet<Piece>();
            var front=new Queue<Piece>();
            foreach(var piece in contacts)if(!piece.Group&&panel.Add(piece))front.Enqueue(piece);
            while(front.Count>0){
                var piece=front.Dequeue();
                foreach(var joint in Incident(piece)){
                    if(!joint.Live)continue;
                    var next=joint.A==piece?joint.B:joint.A;
                    var bounds=next.Brick.Rest;
                    float lap=Mathf.Min(right,bounds.max.x)-Mathf.Max(left,bounds.min.x);
                    if(next.Group||lap<Mathf.Min(bounds.size.x*.36f,BrickCourse*.7f)||!panel.Add(next))continue;
                    front.Enqueue(next);
                }
            }
            var edge=panel.SelectMany(Incident).Distinct().Where(j=>j.Live&&
                panel.Contains(j.A)!=panel.Contains(j.B)).ToArray();
            float footing=panel.Sum(piece=>piece.Foot);
            if(edge.Length==0||footing<=0)return false;

            var direction=Root.InverseTransformDirection(worldImpulse.normalized);
            if(Mathf.Abs(direction.z)<.8f)return false;
            float sign=Mathf.Sign(direction.z);
            float bottom=panel.Min(piece=>piece.Brick.Rest.min.y);
            float toe=panel.Max(piece=>sign>0?piece.Brick.Rest.max.z:-piece.Brick.Rest.min.z)*sign;
            var pivot=new Vector3(0,bottom,toe);
            float arm=Mathf.Max(BrickCourse*.5f,Root.InverseTransformPoint(worldPoint).y-bottom);
            float lean=sign*Mathf.Atan2(MasonryMotion.PushTravel(work)*urgency,arm)*Mathf.Rad2Deg;
            var turn=Quaternion.Euler(lean,0,0);
            Vector3 Bend(Vector3 point)=>pivot+turn*(point-pivot);

            // The same setback at the contact rotates the connected panel
            // around its back toe. Evaluate its surviving edge under that bend.
            float demand=edge.Sum(joint=>{
                var move=(Bend(joint.At)-joint.At)*(panel.Contains(joint.B)?1:-1);
                float normal=Vector3.Dot(move,joint.MortarNormal);
                float shear=Vector3.ProjectOnPlane(move,joint.MortarNormal).magnitude;
                float strain=4f*Mathf.Max(0,normal-.002f)+3f*Mathf.Max(0,shear-.006f);
                return Mathf.Max(0,joint.Concrete-strain);
            })*.26f+footing*.31f;
            if(work*urgency<demand){
                Debug.Log($"TESTGROUND_MASONRY_PANEL_HELD wall={Root.name} work={work:F3} demand={demand:F3}");
                return false;
            }
            if(!MasonryPanelCanBend(panel,pivot,lean))return false;
            // The keyed upper courses move together. At the ground their bend
            // has to pass through a bed joint, so pay for losing that bed first.
            var toeBed=panel.SelectMany(Incident).Distinct().Where(joint=>joint.Live&&panel.Contains(joint.A)&&
                panel.Contains(joint.B)&&joint.MortarNormal!=Vector3.zero&&
                (joint.A.Brick.Row==0||joint.B.Brick.Row==0)).ToArray();
            float toeDemand=toeBed.Sum(joint=>joint.Concrete)*.26f;
            bool peelToe=work*urgency>=demand+toeDemand;
            foreach(var joint in edge)joint.Concrete=0;
            if(peelToe)foreach(var joint in toeBed)joint.Concrete=0;
            foreach(var piece in panel){
                piece.Foot=0;
                piece.DrivenMasonryPanel=!peelToe||piece.Brick.Row>0;
                piece.T.SetLocalPositionAndRotation(Bend(piece.T.localPosition),turn*piece.T.localRotation);
            }
            foreach(var piece in contacts)piece.Hits++;
            var ids=string.Join(",",panel.Select(piece=>piece.Id).OrderBy(id=>id));
            Debug.Log($"TESTGROUND_MASONRY_PANEL wall={Root.name} work={work:F3} demand={demand:F3} lean={lean:F3} " +
                $"toeDemand={toeDemand:F3} toeOpened={peelToe} halves={panel.Count} ids={ids}");
            return true;
        }

        bool MasonryPanelCanBend(HashSet<Piece> panel,Vector3 pivot,float lean)
        {
            var near=new Collider[96];
            var origin=Root.TransformPoint(pivot);
            for(int step=1;step<=3;step++){
                var bend=Root.rotation*Quaternion.Euler(lean*step/3f,0,0)*Quaternion.Inverse(Root.rotation);
                foreach(var piece in panel)foreach(var hull in piece.BrickShapes){
                    var shape=hull.transform;
                    var at=origin+bend*(shape.position-origin);
                    var rotation=bend*shape.rotation;
                    var bounds=hull.sharedMesh.bounds;
                    int count=Physics.OverlapBoxNonAlloc(at+rotation*bounds.center,bounds.extents,near,rotation,~0,QueryTriggerInteraction.Ignore);
                    if(count==near.Length)return false;
                    for(int i=0;i<count;i++){
                        var other=near[i];
                        if(app.Targets.TryGetValue(other,out var member)&&panel.Contains(member))continue;
                        var otherPose=other.transform;
                        if(!Physics.ComputePenetration(hull,at,rotation,other,otherPose.position,otherPose.rotation,out _,out float depth)||depth<.002f)continue;
                        Physics.ComputePenetration(hull,shape.position,shape.rotation,other,otherPose.position,otherPose.rotation,out _,out float before);
                        if(depth>before+.001f){
                            Debug.Log($"TESTGROUND_MASONRY_PANEL_BLOCK half={piece.Id} obstacle={other.name} depth={depth:F4} before={before:F4}");
                            return false;
                        }
                    }
                }
            }
            return true;
        }

        int DamageMasonry(Piece struck,Vector3 at,Vector3 worldDirection,float work,bool impact,float urgency=0)
        {
            var unit=struck.Brick;
            int broken=0;
            bool split=IsSplit(unit);
            struck.Hits++;
            var inverse=Quaternion.Inverse(unit.Rotation);
            var local=inverse*Root.InverseTransformDirection(worldDirection);
            var shift=unit.Rotation*Vector3.ClampMagnitude(new Vector3(local.x*.22f,0,local.z),1);
            bool loaded=!struck.Group&&shift.sqrMagnitude>.001f;
            if(loaded){
                unit.Focus=struck;
                float lever=(inverse*(at-unit.Rest.center)).x;
                unit.Motion.Load(shift,work,-local.z*lever*work*4f,!impact,urgency);
                SetMasonryPose(unit,split);
                rebounding.Add(unit);
            }

            bool UseLoadTarget(Piece p)=>loaded&&p.Brick==unit&&!p.Group&&(!split||p==struck);
            var targetTurn=Quaternion.Euler(0,unit.Motion.Yaw,0);
            Vector3 SeamPoint(Piece p,Vector3 seam)=>UseLoadTarget(p)?
                Root.TransformPoint(unit.Rest.center+targetTurn*(seam-unit.Rest.center)+unit.Motion.DamageTarget):
                p.T.TransformPoint(Quaternion.Inverse(p.Brick.Rotation)*(seam-p.Rest));
            foreach(var joint in split?Incident(struck):AroundBrick(unit)){
                if(!joint.Live)continue;
                if(joint.MortarNormal==Vector3.zero){
                    // Only a concentrated hit works through the brick itself.
                    if(impact)joint.Concrete=Mathf.Max(0,joint.Concrete-work*.22f);
                    continue;
                }
                // Contact weakens the seam even before the bodies begin to move.
                var relative=joint.At-at;
                float near=1f/(1f+4f*Mathf.Abs(relative.x)+3f*Mathf.Abs(relative.y)+5f*Mathf.Abs(relative.z));
                float weight=Mathf.Lerp(.24f,.45f,impact?1f:urgency);
                // The seam uses the same load target as before. Only the mounted
                // geometry follows it continuously between incoming load packets.
                var a=SeamPoint(joint.A,joint.At);
                var b=SeamPoint(joint.B,joint.At);
                var normal=UseLoadTarget(joint.A)?Root.TransformDirection(targetTurn*joint.MortarNormal):
                    joint.A.T.TransformDirection(joint.MortarNormal);
                var movement=b-a;
                float separation=Vector3.Dot(movement,normal);
                float slide=Vector3.ProjectOnPlane(movement,normal).magnitude;
                float deformation=4f*Mathf.Max(0,separation-.002f)+3f*Mathf.Max(0,slide-.006f);
                joint.Concrete=Mathf.Max(0,joint.Concrete-work*weight*near-deformation);
                if(!joint.Live)broken++;
            }
            float floorWork=work*(impact?.38f:.29f);
            struck.Foot=Mathf.Max(0,struck.Foot-floorWork);
            if(!split){
                var peer=struck==unit.Left?unit.Right:unit.Left;
                peer.Foot=Mathf.Max(0,peer.Foot-floorWork);
            }
            return broken;
        }

        void SetMasonryPose(MasonryUnit unit,bool split)
        {
            var turn=Quaternion.Euler(0,unit.Motion.DisplayYaw,0);
            var rotation=turn*unit.Rotation;
            Vector3 Target(Piece piece)=>unit.Rest.center+turn*(piece.Rest-unit.Rest.center)+unit.Motion.Offset;
            bool Mounted(Piece piece)=>!piece.Group&&(!split||piece==unit.Focus);
            float fraction=1;
            var obstacle=MasonryPoseObstacle;
            if(obstacle){
                var chassis=obstacle.attachedRigidbody;
                var chassisAt=chassis.position;
                var chassisRotation=chassis.rotation;
                bool Fits(float alpha,Piece piece)
                {
                    if(!Mounted(piece))return true;
                    var at=Root.TransformPoint(Vector3.Lerp(piece.T.localPosition,Target(piece),alpha));
                    var pose=Root.rotation*Quaternion.Slerp(piece.T.localRotation,rotation,alpha);
                    foreach(var hull in piece.BrickShapes)
                        if(Physics.ComputePenetration(hull,at,pose,obstacle,chassisAt,chassisRotation,out _,out var depth)&&depth>.001f)
                            return false;
                    return true;
                }
                bool FitsBoth(float alpha)=>Fits(alpha,unit.Left)&&Fits(alpha,unit.Right);
                if(!FitsBoth(1)){
                    float blocked=1;
                    fraction=0;
                    for(int step=0;step<8;step++){
                        float middle=(fraction+blocked)*.5f;
                        if(FitsBoth(middle))fraction=middle;
                        else blocked=middle;
                    }
                }
            }
            unit.PoseLimited=fraction<1;
            void Move(Piece p){
                if(!Mounted(p))return;
                p.T.SetLocalPositionAndRotation(Vector3.Lerp(p.T.localPosition,Target(p),fraction),
                    Quaternion.Slerp(p.T.localRotation,rotation,fraction));
            }
            Move(unit.Left);Move(unit.Right);
        }

        internal void SettleMasonry(float dt,float time,bool pushing)
        {
            if(rebounding.Count==0)return;
            foreach(var unit in rebounding){
                // A short contact gap can occur while an intact brick moves under
                // the capsule. Do not start a rebound while the player still pushes.
                unit.Motion.Advance(dt,pushing&&time-unit.LastPush<=3*GroundWalker.Step);
                SetMasonryPose(unit,IsSplit(unit));
            }
            rebounding.RemoveWhere(unit=>!unit.PoseLimited&&unit.Motion.Settled||(unit.Left.Group&&unit.Right.Group));
        }

        string MasonryDescription(MasonryUnit unit)
        {
            int seams=AroundBrick(unit).Count(j=>j.MortarNormal!=Vector3.zero&&j.Live);
            string state=IsSplit(unit)?"砖身已裂":"整砖";
            return $"{MasonryName(masonryForm)}   ·   砖 {unit.Id+1}   ·   {state}   ·   剩余灰缝连接 {seams}";
        }
    }
}
