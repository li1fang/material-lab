using System;
using System.Collections.Generic;
using System.Linq;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal enum Fill { Reinforced, Steel, Concrete, Volume, Masonry }
        internal sealed class SteelLayout
        {
            internal readonly float[] Columns,Rows;
            internal SteelLayout(float[] columns,float[] rows){Columns=columns;Rows=rows;}
        }
        internal readonly Fill MaterialFill;
        readonly bool fence;
        bool admitBareRodShots;
        float RodWidth=>fence?.045f:MaterialFill==Fill.Steel?.033f:.016f;
        internal void AdmitBareRodShotColliders()
        {
            admitBareRodShots=true;
            foreach(var collider in Root.GetComponentsInChildren<CapsuleCollider>())
                if(collider.enabled)collider.gameObject.layer=app.CollisionLayer;
        }
        internal sealed class Piece
        {
            internal int Id,Hits,Shell=-1,Core=-1;
            internal Specimen Owner;
            internal MasonryUnit Brick;
            internal float BrickWeight;
            internal float Weight=>Brick!=null?BrickWeight:Cell==null?.12f:Cell.Volume*75;
            internal float Mass=>Cell==null&&Brick==null?.12f:Mathf.Max(.18f,Weight);
            internal float ChipVolume;
            internal Transform Chip;
            internal Vector3 ChipStart;
            internal PowerWall.Cell Cell;
            internal List<PowerWall.Cell> AfterSpall;
            internal Vector3 Size,Rest,Offset;
            internal Transform T;
            internal MeshCollider Hull;
            internal Bounds BrickLocalBounds;
            internal MeshCollider[] BrickShapes;
            internal float Foot;
            internal Vector3 SupportTip;
            internal bool DrivenMasonryPanel;
            internal Rigidbody Group;
        }
        sealed class Joint
        {
            internal int FaceId;
            internal Piece A,B;
            internal float Concrete=1,Steel;
            internal Vector3 At;
            internal BarSpan[] Bars;
            internal Vector3 MortarNormal;
            internal bool Live=>Concrete>0 || Steel>0;
        }
        sealed class BarSpan
        {
            internal int Id,Panel;
            internal Vector3 EndA,EndB,Seam;
            internal RebarNode Start, Middle, End;
            internal RebarNode[] Path;
            internal SteelEnd BrokenA,BrokenB;
            internal int CutIndex=-1;
            internal float Fold;
            internal bool Broken;
            internal float Remaining => Broken ? 0 : Mathf.Max(.00001f,1-Fold/BreakFold);
            internal Transform[] Rods;
            internal Transform TipA,TipB;
        }
        sealed class SteelEnd
        {
            internal Transform Root;
            internal Vector3[] Knots;
            internal bool Loose;
            internal Vector3 Tip=>Root.TransformPoint(Knots[^1]);
        }
        void DrawBars(Joint joint)
        {
            if(joint.Bars.Length==0)return;
            drawnRebar.Add(joint);
            void Segment(ref Transform rod,Transform parent,Vector3 a,Vector3 b,float length,bool loose=false){
                // A released member's mesh and collider now belong to its moving rigidbody.
                if(UseLooseRodResistance&&rod&&rod.gameObject.activeSelf&&rod.parent==parent&&
                   parent.GetComponentInParent<Rigidbody>() is { isKinematic:false })return;
                var delta=b-a;
                if(delta.sqrMagnitude<.00000001f){
                    if(rod)rod.gameObject.SetActive(false);
                    return;
                }
                if(!rod){
                    rod=GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
                    var collider=rod.GetComponent<Collider>();collider.enabled=false;UnityEngine.Object.Destroy(collider);
                    rod.GetComponent<Renderer>().sharedMaterial=app.BareSteel;
                    if(MaterialFill==Fill.Steel||loose){
                        rod.gameObject.layer=fence||loose||admitBareRodShots?app.CollisionLayer:2;
                        var strand=rod.gameObject.AddComponent<CapsuleCollider>();strand.radius=.5f;strand.height=2;
                    }
                }
                if(loose&&!rod.GetComponents<Collider>().Any(collider=>collider.enabled)){
                    rod.gameObject.layer=app.CollisionLayer;
                    var strand=rod.gameObject.AddComponent<CapsuleCollider>();strand.radius=.5f;strand.height=2;
                }
                rod.gameObject.SetActive(true);
                rod.SetParent(parent,true);rod.position=(a+b)*.5f;rod.up=delta.normalized;
                float scale=parent.lossyScale.x;
                float width=RodWidth/scale;
                rod.localScale=new Vector3(width,Mathf.Min(length,delta.magnitude)*.5f/scale,width);
            }
            foreach(var bar in joint.Bars){
                if(joint.Concrete<=0&&!bar.Broken)exposedLinks[bar.Id]=(joint,bar);
                else exposedLinks.Remove(bar.Id);
                bar.Rods??=new Transform[bar.Path.Length-1];
                int seamIndex=Array.IndexOf(bar.Path,bar.Middle);
                for(int i=0;i<bar.Rods.Length;i++){
                    var a=bar.Path[i].World;
                    var b=bar.Path[i+1].World;
                    float length=Vector3.Distance(bar.Path[i].Rest,bar.Path[i+1].Rest);
                    if(!bar.Broken){
                        if(i<seamIndex)a=Vector3.MoveTowards(b,a,length);
                        else b=Vector3.MoveTowards(a,b,length);
                    }
                    if(i==bar.CutIndex){
                        if(bar.Rods[i])bar.Rods[i].gameObject.SetActive(false);
                        var left=bar.BrokenA;var right=bar.BrokenB;
                        var startA=left.Root.TransformPoint(left.Knots[^2]);
                        var startB=right.Root.TransformPoint(right.Knots[^2]);
                        Segment(ref bar.TipA,left.Root,MaterialFill==Fill.Steel&&(ImpactSteelVehicle==null||TrackAttachedEnd(left))?a:startA,
                            MaterialFill==Fill.Steel&&(ImpactSteelVehicle==null||TrackAttachedEnd(left))?a+left.Tip-startA:left.Tip,length*.5f,left.Loose);
                        Segment(ref bar.TipB,right.Root,MaterialFill==Fill.Steel&&(ImpactSteelVehicle==null||TrackAttachedEnd(right))?b:startB,
                            MaterialFill==Fill.Steel&&(ImpactSteelVehicle==null||TrackAttachedEnd(right))?b+right.Tip-startB:right.Tip,length*.5f,right.Loose);
                        if(bar.TipA)bar.TipA.name=Root.name+" 钢筋 "+bar.Id+" 断头 A";
                        if(bar.TipB)bar.TipB.name=Root.name+" 钢筋 "+bar.Id+" 断头 B";
                        continue;
                    }
                    if(bar.Broken&&MaterialFill!=Fill.Steel){
                        var side=i<bar.CutIndex?bar.BrokenA:bar.BrokenB;
                        int index=i<bar.CutIndex?i:bar.Rods.Length-i-1;
                        a=side.Root.TransformPoint(side.Knots[index]);b=side.Root.TransformPoint(side.Knots[index+1]);
                        Segment(ref bar.Rods[i],side.Root,a,b,length,side.Loose);
                    }else{
                        var parent=bar.Broken&&i>bar.CutIndex?joint.B.T:joint.A.T;
                        Segment(ref bar.Rods[i],parent,a,b,length);
                    }
                    if(bar.Rods[i])bar.Rods[i].name=Root.name+" 钢筋 "+bar.Id+"/"+i;
                }
            }
        }
        readonly ConcreteWallRuntime app;
        internal readonly Transform Root;
        internal readonly List<Piece> Pieces=new();
        internal readonly float ConcreteStrength;
        internal bool IsConcrete=>MaterialFill==Fill.Concrete||MaterialFill==Fill.Reinforced||MaterialFill==Fill.Volume;
        readonly List<Joint> joints=new();
        readonly List<Mesh> meshes=new();
        internal int Hanging=>Pieces.Count(p=>p.Hits>0&&!p.Group);
        internal int Free=>Pieces.Count(p=>p.Group);
        internal int JoinedPanels;
        internal int LostUpper;
        internal int LiveBars(Piece p)=>Strands(p).Count(bar=>bar.Remaining>0);
        internal bool SteelHeld(Piece p)=>!p.Group&&p.Foot<=0&&LiveBars(p)>0&&
            !Incident(p).Any(j=>j.Concrete>0);
        internal string Describe(Piece p)
        {
            if(p.Brick!=null)return MasonryDescription(p.Brick);
            int remaining=Incident(p).Count(j=>j.Live);
            string state=p.Group?"已失撑":p.Hits>0?"仍挂连":"完好";
            return $"{Root.name}  #{p.Id}    {(SteelHeld(p)?"钢筋挂连":state)}    命中 {p.Hits} 次    连接面 {remaining}    残筋 {LiveBars(p)}";
        }
        static void TextureCoordinates(Mesh mesh,Vector3 centre)
        {
            var points=mesh.vertices;var normals=mesh.normals;var uv=new Vector2[points.Length];
            for(int i=0;i<points.Length;i++){
                Vector3 v=points[i]+centre,n=normals[i];
                float ax=Mathf.Abs(n.x),ay=Mathf.Abs(n.y),az=Mathf.Abs(n.z);
                uv[i]=(ay>ax&&ay>az?new Vector2(v.x,v.z):ax>az?new Vector2(v.z,v.y):new Vector2(v.x,v.y))*1.6f;
            }
            mesh.uv=uv;
        }
        internal Specimen(ConcreteWallRuntime lab,Transform parent,Fill fill,CampusKit masonryKit=null,
            MasonryForm masonryForm=MasonryForm.HardWall,bool fence=false,Course? course=null,Vector3? concreteDimensions=null,
            float concreteStrength=1,float[] stripCentres=null,bool bondSections=true,bool runningBond=false,SteelLayout steelLayout=null,float? concreteCellPitch=null)
        {
            if(!float.IsFinite(concreteStrength)||concreteStrength<=0||
               (concreteStrength!=1&&fill!=Fill.Concrete&&fill!=Fill.Reinforced&&fill!=Fill.Volume))
                throw new ArgumentException("Expected a positive strength for a concrete specimen.");
            if(concreteCellPitch is float pitch && (fill!=Fill.Concrete||!float.IsFinite(pitch)||pitch<=0))
                throw new ArgumentException("A metered concrete casting needs a positive cell pitch.");
            ConcreteStrength=concreteStrength;
            app=lab;MaterialFill=fill;this.fence=fence;
            string label=fill switch {Fill.Steel=>fence?"E":"纯钢筋",Fill.Concrete=>"纯混凝土",Fill.Volume=>"三维配筋立方体",
                Fill.Masonry=>MasonryName(masonryForm),_=>"墙"};
            Root=new GameObject(label){layer=app.CollisionLayer}.transform;Root.SetParent(parent,false);
            if(course.HasValue)BuildCourse(course.Value);
            else if(fill==Fill.Steel)BuildSteel(steelLayout);
            else if(fill==Fill.Volume)BuildVolume();
            else if(fill==Fill.Masonry)BuildMasonry(masonryKit,masonryForm,stripCentres,bondSections,runningBond);
            else BuildWall(concreteDimensions.HasValue
                ?new Vector3(concreteDimensions.Value.x*.5f,concreteDimensions.Value.y,concreteDimensions.Value.z)
                :WallHalfSize,concreteCellPitch);
            if(concreteStrength!=1){
                foreach(var piece in Pieces)piece.Foot*=concreteStrength;
                foreach(var joint in joints)joint.Concrete*=concreteStrength;
            }
        }

        internal Piece ConcreteAtRest(Vector3 worldPoint)
        {
            var local=Root.InverseTransformPoint(worldPoint);
            return Pieces.FirstOrDefault(piece=>piece.Cell!=null&&piece.Cell.Contains(local-piece.Offset));
        }

        internal int IntactConcreteBonds=>joints.Count(joint=>joint.Concrete>0);
        MeshCollider ConvexHull(Transform owner,Mesh mesh)
        {
            var bounds=mesh.bounds;
            if(Mathf.Min(bounds.size.x,Mathf.Min(bounds.size.y,bounds.size.z))<.05f){
                // Cook slivers at unit scale and restore their actual bounds on the collider.
                var t=new GameObject("Hull"){layer=owner.gameObject.layer}.transform;t.SetParent(owner,false);
                t.localPosition=bounds.center;t.localScale=bounds.size;
                Vector3 scale=new(1/bounds.size.x,1/bounds.size.y,1/bounds.size.z);
                var normalized=new Mesh{vertices=mesh.vertices.Select(v=>Vector3.Scale(v-bounds.center,scale)).ToArray(),triangles=mesh.triangles};
                meshes.Add(normalized);mesh=normalized;owner=t;
            }
            var hull=owner.gameObject.AddComponent<MeshCollider>();hull.sharedMesh=mesh;hull.convex=true;hull.contactOffset=.001f;
            return hull;
        }
        Piece[] AddParts(PowerWall.Cell[] family,Vector3 size,Vector3 offset)
        {
            var parts=new Piece[family.Length];
            foreach(var c in family){
                var p=new Piece{Id=Pieces.Count,Owner=this,Cell=c,Size=size,Offset=offset,Rest=offset+c.Centre};
                var t=new GameObject("Fragment "+p.Id){layer=app.CollisionLayer}.transform;t.SetParent(Root,false);t.localPosition=p.Rest;p.T=t;
                var mesh=PowerWall.MeshFor(family,size,new HashSet<int>{c.Id},c.Centre,true);
                TextureCoordinates(mesh,p.Rest);
                meshes.Add(mesh);t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                t.gameObject.AddComponent<MeshRenderer>().sharedMaterials=new[]{app.Concrete,app.Fracture};
                p.Hull=ConvexHull(t,mesh);app.Targets.Add(p.Hull,p);
                p.Foot=c.Points.Any(v=>Mathf.Abs(v.y+size.y*.5f)<.0001f) &&
                       c.Faces.Any(f=>f.Normal.y<-.999f && Mathf.Abs(f.Centre.y+size.y*.5f)<.0001f)?1.6f:0;
                Pieces.Add(p);parts[c.Id]=p;
            }
            return parts;
        }
        static readonly Vector3 WallHalfSize=new(1.76f,1.65f,.22f);
        const float ConcreteCellPitch=.60f;
        void BuildWall(Vector3 size,float? pitch)
        {
            if(MaterialFill==Fill.Concrete&&(pitch.HasValue||size.z>2*ConcreteCellPitch)){
                // A thick casting needs fracture sites through its depth. Keep actual
                // metres on all axes so resizing it cannot stretch the wall's thin cells.
                var dimensions=new Vector3(size.x*2,size.y,size.z);
                var offset=Vector3.up*(size.y*.5f);
                var parts=AddParts(InterlockedWall.MeteredCells(dimensions,pitch??ConcreteCellPitch,1847),dimensions,offset);
                AddConcreteJoints(parts,offset,null,0);
                IndexLinks();
                return;
            }
            int panelCount=size.x*2<=WallHalfSize.x?1:2;
            var panelSize=new Vector3(size.x*2/panelCount,size.y,size.z);
            var panels=new Piece[panelCount][];
            for(int side=0;side<panelCount;side++){
                var hybrid=new InterlockedWall(WallHalfSize,1847);
                if(panelSize!=WallHalfSize)hybrid.FitDimensions(WallHalfSize,panelSize);
                Vector3 offset=new((side-(panelCount-1)*.5f)*panelSize.x,size.y*.5f,0);
                var parts=AddParts(hybrid.Cells,panelSize,offset);panels[side]=parts;
                foreach(var p in parts)(p.Shell,p.Core)=hybrid.Owners[p.Cell.Id];
                AddConcreteJoints(parts,offset,MaterialFill==Fill.Concrete?null:hybrid.Bars,side);
            }
            if(panelCount==1){IndexLinks();return;}
            // Stitch dissimilar boundary polygons at points lying inside both actual hulls.
            var seen=new HashSet<(int,int)>();
            for(int row=0;row<100;row++)for(int z=0;z<8;z++){
                Vector3 at=new(0,size.y*(row+.5f)/100,size.z*((z+.5f)/8-.5f));
                var a=panels[0].FirstOrDefault(p=>p.Cell.Contains(at-p.Offset));
                var b=panels[1].FirstOrDefault(p=>p.Cell.Contains(at-p.Offset));
                if(a!=null&&b!=null&&seen.Add((a.Id,b.Id))){
                    // Preserve the reference seam's total bond budget without inventing a rod.
                    joints.Add(new Joint{A=a,B=b,At=at,Concrete=2});JoinedPanels++;
                }
            }
            IndexLinks();
            if(JoinedPanels==0)throw new InvalidOperationException("Open panel boundary");
        }

        void AddConcreteJoints(Piece[] parts,Vector3 offset,List<PowerWall.Bar> reinforcement,int panel)
        {
            foreach(var piece in parts)foreach(var face in piece.Cell.Faces.Where(face=>face.Other>piece.Cell.Id)){
                var bars=reinforcement?.Where(bar=>bar.A==piece.Cell.Id&&bar.B==face.Other).ToArray()??Array.Empty<PowerWall.Bar>();
                joints.Add(new Joint{A=piece,B=parts[face.Other],At=offset+(bars.Length>0?bars[0].Seam:face.Centre),
                    Bars=bars.Select(bar=>new BarSpan{Panel=panel,EndA=offset+bar.EndA,EndB=offset+bar.EndB,Seam=offset+bar.Seam}).ToArray()});
            }
        }

        internal Rigidbody ReleaseWholeConcretePanel()
        {
            if(MaterialFill!=Fill.Concrete&&MaterialFill!=Fill.Reinforced)
                throw new InvalidOperationException("A bearing specimen must use the concrete material.");
            foreach(var piece in Pieces)piece.Foot=0;
            Resolve();
            var body=Pieces[0].Group;
            if(!body||Pieces.Any(piece=>piece.Group!=body))
                throw new InvalidOperationException("The intact concrete panel did not form a single rigidbody.");
            return body;
        }
        internal static float StrikeWork(int power)=>.31f+.33f*power;

        internal void Strike(Piece p,Vector3 point,Vector3 direction,int power,bool shotImpulse=true,
            bool surfaceContact=true,float impulseScale=1)
        {
            var relative=p.T.InverseTransformPoint(point);
            var original=p.Rest+(p.Brick!=null?p.Brick.Rotation*relative:relative);
            float work=StrikeWork(power);
            if(surfaceContact){FinishContact?.Invoke(point,power,p);CueSurface?.Invoke(point,direction,power,p.Id);}
            if(p.Brick!=null){
                DamageMasonry(p,original,direction,work,shotImpulse);
            }else if(!DamageConcrete(p,point,original,direction,work,power,surfaceContact))return;
            if(surfaceContact&&(shotImpulse||p.Brick==null))app.Chip(point,direction,power,p.Id);
            Resolve();
            if(p.Group&&shotImpulse){
                // Transfer momentum to the portion struck. A loose piece can be driven
                // clear, while a connected assembly shares that impulse across its mass.
                float pieceMass=p.Mass;
                var impulse=p.Brick!=null?direction*Mathf.Lerp(.27f,8.1f,Mathf.Clamp01(power/34f)):
                    direction*(pieceMass*(.45f+.26f*Mathf.Min(power*power,95)));
                p.Group.AddForceAtPosition(impulse*impulseScale,point,ForceMode.Impulse);
            }
            foreach(var j in Incident(p))if(j.Bars!=null)DrawBars(j);
            RefreshRebar();
        }

        bool DamageConcrete(Piece p,Vector3 point,Vector3 original,Vector3 direction,float work,int power,bool surface)
        {
            bool wasHanging=SteelHeld(p);
            Compression?.DamageChanged();
            p.Hits++;
            if(surface&&p.Hits==1&&p.ChipVolume==0&&Peel(p,original-p.Offset,p.T.InverseTransformDirection(direction),power)&&power<=3)return false;
            p.Foot=Mathf.Max(0,p.Foot-work*.67f);
            foreach(var joint in Incident(p)){
                float workAt=work/(1.0f+(joint.At-original).magnitude*.9f);
                joint.Concrete=Mathf.Max(0,joint.Concrete-workAt);
            }
            if(!p.Group&&!wasHanging){
                var localDirection=Root.InverseTransformDirection(direction);
                p.T.localScale=Vector3.one*(1-Mathf.Min(.075f,.025f*p.Hits));
                p.T.localPosition=p.Rest+localDirection*Mathf.Min(.06f,.018f*p.Hits)-Vector3.up*Mathf.Min(.02f,p.Hits*.005f);
                if(SteelHeld(p))p.T.localPosition+=localDirection*.028f+Vector3.down*.025f;
                p.T.localRotation=Quaternion.Euler(Mathf.Min(5,p.Hits*1.4f),0,(p.Id%3-1)*Mathf.Min(4,p.Hits));
            }
            if(!wasHanging&&SteelHeld(p))PoseOnLinks(p);
            TouchLinks(p,point,direction,power);
            return true;
        }
        readonly struct MasonryBodyPose
        {
            readonly Vector3 renderedOrigin,physicalOrigin,centre,velocity;
            readonly Quaternion correction;
            internal readonly Vector3 Spin;

            internal MasonryBodyPose(Rigidbody body)
            {
                renderedOrigin=body.transform.position;
                physicalOrigin=body.position;
                correction=body.rotation*Quaternion.Inverse(body.transform.rotation);
                centre=body.worldCenterOfMass;
                velocity=body.linearVelocity;
                Spin=body.angularVelocity;
            }

            internal void Restore(Transform piece)=>piece.SetPositionAndRotation(
                physicalOrigin+correction*(piece.position-renderedOrigin),correction*piece.rotation);

            internal Vector3 PointVelocity(Vector3 point)=>velocity+Vector3.Cross(Spin,point-centre);
        }

        void Resolve()
        {
            supportDirty=true;
            Compression?.InvalidateSection();
            var seen=new HashSet<Piece>();
            var old=Pieces.Where(p=>p.Group).GroupBy(p=>p.Group).ToDictionary(g=>g.Key,g=>g.Count());
            Dictionary<Rigidbody,MasonryBodyPose> splitPoses=null;
            for(int startIndex=0;startIndex<Pieces.Count;startIndex++){
                var start=Pieces[startIndex];
                if(!seen.Add(start))continue;
                var group=new List<Piece>{start};
                for(int i=0;i<group.Count;i++){
                    var cur=group[i];
                    foreach(var j in Incident(cur)){
                        if(!j.Live)continue;
                        var next=j.A==cur?j.B:j.B==cur?j.A:null;
                        if(next!=null&&seen.Add(next))group.Add(next);
                    }
                }
                if(group.Any(p=>p.Foot>0)){
                    if(MaterialFill==Fill.Masonry&&ReleaseOverloadedMasonry(group)){
                        foreach(var piece in group)seen.Remove(piece);
                        startIndex--;
                    }
                    continue;
                }
                var previous=start.Group;
                if(previous&&group.Count==old[previous])continue;
                MasonryBodyPose physical=default;
                bool splittingMasonry=previous&&MaterialFill==Fill.Masonry;
                if(splittingMasonry){
                    splitPoses??=new Dictionary<Rigidbody,MasonryBodyPose>();
                    if(!splitPoses.TryGetValue(previous,out physical))
                        splitPoses.Add(previous,physical=new MasonryBodyPose(previous));
                    foreach(var p in group)physical.Restore(p.T);
                }
                Vector3 centre=group.Aggregate(Vector3.zero,(s,p)=>s+p.T.position)/group.Count;
                var t=new GameObject("Released fragments"){layer=app.CollisionLayer}.transform;t.SetParent(Root);t.position=centre;
                Vector3 v=previous?previous.GetPointVelocity(centre):Vector3.zero;
                Vector3 spin=previous?previous.angularVelocity:Vector3.zero;
                if(!previous&&MaterialFill==Fill.Masonry)
                    spin=group.Aggregate(Vector3.zero,(sum,p)=>sum+p.SupportTip*p.Mass)/group.Sum(p=>p.Mass);
                foreach(var p in group){
                    if(!p.Group&&p.Hits==0&&p.Rest.y>.8f)LostUpper++;
                    p.T.SetParent(t,true);
                }
                var body=t.gameObject.AddComponent<Rigidbody>();
                bool concrete=IsConcrete;
                body.mass=MaterialFill==Fill.Masonry||MaterialFill==Fill.Steel?Mathf.Max(.18f,group.Sum(p=>p.Weight)):
                    Mathf.Max(.18f,group.Sum(p=>p.Cell.Volume)*75);
                if(MaterialFill==Fill.Masonry){
                    body.linearDamping=.18f;body.angularDamping=.32f;
                    body.interpolation=RigidbodyInterpolation.Interpolate;
                }
                // Predict contact for rotating pieces as well as for straight-line travel.
                body.collisionDetectionMode=MaterialFill==Fill.Masonry||concrete?
                    CollisionDetectionMode.ContinuousSpeculative:CollisionDetectionMode.ContinuousDynamic;
                if(splittingMasonry){
                    body.ResetCenterOfMass();
                    v=physical.PointVelocity(body.worldCenterOfMass);
                    spin=physical.Spin;
                }
                body.linearVelocity=v;body.angularVelocity=spin;
                foreach(var p in group)p.Group=body;
                if(UseLooseRodResistance)RegisterReleasedSteel(body);
                if(IsSoftMasonry){
                    var bearing=body.gameObject.AddComponent<BrickBearingContacts>();
                    bearing.Body=body;bearing.SourcePiece=group.Min(p=>p.Id);bearingBodies.Add(bearing);
                }
                // A released material group can also be the moving side of a contact
                // with a concrete fragment which still belongs to the fixed wall.
                body.gameObject.AddComponent<ConcreteCollisionReceiver>().Initialize(body,this);
            }
            foreach(var p in Pieces)p.SupportTip=Vector3.zero;
            foreach(var b in old.Keys)if(!Pieces.Any(p=>p.Group==b))UnityEngine.Object.Destroy(b.gameObject);
        }
        internal void Dispose(){
            foreach(var m in meshes)UnityEngine.Object.Destroy(m);
            foreach(var span in masonryGeometry)span.Dispose();
            if(masonryContact)UnityEngine.Object.Destroy(masonryContact);
        }
    }
}
