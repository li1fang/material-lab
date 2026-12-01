using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal Action<Vector3,int,Piece> FinishContact;
    }
    public sealed partial class GroundLab
    {
        string beamMode;
        readonly Dictionary<Specimen,BeamSheet> beamSheets=new();
        const float adhesionTravelM=.025f;
        static bool SamePlasterMotion(Vector3 a,Vector3 b)=>(a-b).sqrMagnitude<=adhesionTravelM*adhesionTravelM;
        static bool LostPlasterGrip(int surviving,int total)=>2*surviving<=total;

        sealed class BeamSheet
        {
            sealed class Bond {
                public Specimen.Piece host;
                public Vector3 materialPoint,rest,skinPoint;
                public Vector3 now;
                public bool lost,checkedSpall;
            }
            sealed class Patch {
                public SkinTile tile;
                public Vector2[] polygon;
                public Vector3 normal,centre;
                public float plane;
                public Bond[] bonds;
                public int attached;
                public Matrix4x4 inverse,previous;
                public Quaternion restRot;
                public Vector3 restOffset;
                public Vector3 previousCentre;
                public Bounds swept;
                public float radius;
                public readonly List<Edge> edges=new();
                public int movedAt;
                public bool mixedBricks, witnessedRide;
            }
            sealed class Edge {
                public Patch a,b;
                public Vector2 start,end;
                public LineRenderer line;
                public bool torn;
                public int rimAt=-1;
            }
            sealed class Travel {
                public Transform item;
                public Vector3[] vertices;
                public Matrix4x4 previous;
                public Specimen.Piece source;
                public bool fragment;
                public float radius;
            }
            readonly List<Patch> cells=new();
            readonly List<Edge> edges=new();
            readonly List<Travel> tracks=new();
            readonly HashSet<Transform> tracked=new();
            readonly ConcreteWallRuntime wall;
            readonly Material plaster,dark;
            readonly Transform root;
            readonly string mode;
            readonly Rigidbody originalBody;
            readonly bool masonry;
            readonly bool standard;
            readonly Dictionary<int,List<Patch>> hosted=new();
            readonly Dictionary<int,Matrix4x4> bind=new();
            readonly List<Patch> moving=new();
            readonly (Collider shape,Specimen.Piece piece,Bounds bounds)[] surfaces;
            public int CrossBrick,Sheared,Carried;
            bool disturbed;
            int lastTick;
            public int Exits,Blocked,Extended,Torn,StrikeCount,MultiHost,PartialPeak;
            public readonly HashSet<int> exitSources=new();
            readonly Dictionary<int,Matrix4x4> priorPose=new();
            readonly Dictionary<int,Matrix4x4> pose=new();
            readonly Queue<(Vector3 world,int power,int at)> pending=new();
            public int Attached=>cells.Count(c=>c.tile.release<0);
            public int Total=>cells.Count;
            public IEnumerable<MeshFilter> VisibleMeshes()=>cells.Where(c=>c.tile.mesh.gameObject.activeInHierarchy)
                .Select(c=>c.tile.mesh.GetComponent<MeshFilter>());
            public int Floating=>cells.Count(c=>c.tile.release<0 && c.attached==0);
            public double LastMs;
            public readonly List<int> struck=new();
            readonly List<Patch> removes=new();

            public BeamSheet(ConcreteWallRuntime w,string mode,Transform skinRoot,Material paint,bool standard=false){
                wall=w;this.mode=mode;root=skinRoot;plaster=paint;
                this.standard=standard;
                originalBody=w.Wall.Pieces[0].Group;
                masonry=w.Wall.IsSoftMasonry;
                surfaces=w.Targets.Select(s=>(s.Key,s.Value,s.Key.bounds)).ToArray();
                w.Wall.FinishContact=Impact;
                foreach(var p in w.Wall.Pieces){
                    priorPose[p.Id]=p.T.localToWorldMatrix;
                    bind[p.Id]=p.T.worldToLocalMatrix*w.transform.localToWorldMatrix;
                    pose[p.Id]=w.transform.localToWorldMatrix;
                    hosted[p.Id]=new List<Patch>();
                }
                dark=new Material(paint){color=new Color(.14f,.115f,.10f)};
            }
            // Coordinates of an outside face or the underside of the lintel, in beam metres.
            static Vector2 UV(Vector3 v,Vector3 n)=>n.x!=0?new(v.z,v.y):new(v.x,n.y==0?v.y:v.z);
            static Vector3 Point(Vector2 uv,Vector3 n,float d)=>n.x!=0?new Vector3(d*n.x,uv.y,uv.x):n.y==0?
                new Vector3(uv.x,uv.y,d*n.z):new Vector3(uv.x,d*n.y,uv.y);
            static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
            static bool Inside(Vector2 point,Vector2[] polygon){
                for(int i=0;i<polygon.Length;i++)
                    if(Cross(polygon[(i+1)%polygon.Length]-polygon[i],point-polygon[i])<-.000005f)return false;
                return true;
            }
            public void RegisterBox(SkinTile tile,Vector3 c,Vector3 size,Vector3 n){
                var m=UV(c,n);var r=UV(size,n)*.5f;
                Register(tile,new[]{m-r,m+new Vector2(r.x,-r.y),m+r,m+new Vector2(-r.x,r.y)},n,
                    Vector3.Dot(c,n)+Mathf.Abs(Vector3.Dot(size,n))*.5f);
            }
            void Register(SkinTile tile,Vector2[] polygon,Vector3 n,float plane){
                var mid=polygon.Aggregate(Vector2.zero,(a,b)=>a+b)/polygon.Length;
                var bonds=polygon.Select(v=>Vector2.Lerp(mid,v,.83f)).Append(mid).Select(v=>{
                    var pos=wall.transform.TransformPoint(Point(v,n,plane));
                    float best=float.PositiveInfinity;Vector3 contact=default;Specimen.Piece host=null;
                    foreach(var s in surfaces){
                        if(s.bounds.SqrDistance(pos)>best)continue;
                        var hit=s.shape.ClosestPoint(pos);float d=(hit-pos).sqrMagnitude;
                        if(d<best){best=d;host=s.piece;contact=hit;}
                    }
                    return new Bond{host=host,materialPoint=host.T.InverseTransformPoint(contact),
                        rest=wall.transform.InverseTransformPoint(contact),skinPoint=tile.mesh.InverseTransformPoint(contact)};
                }).ToArray();
                var cell=new Patch{tile=tile,polygon=polygon,normal=n,plane=plane,bonds=bonds,attached=bonds.Length,
                    centre=Point(mid,n,plane),inverse=wall.transform.worldToLocalMatrix,previous=wall.transform.worldToLocalMatrix,
                    restRot=Quaternion.Inverse(wall.transform.rotation)*tile.mesh.rotation,restOffset=wall.transform.InverseTransformPoint(tile.initial)};
                cell.radius=polygon.Max(v=>(Point(v,n,plane)-cell.restOffset).magnitude)+.04f;
                cell.previousCentre=tile.initial;
                cell.swept=new Bounds(tile.initial,Vector3.one*(2*cell.radius));
                cells.Add(cell);tile.externalAttachment=mode!="legacy";
                foreach(int id in bonds.Select(b=>b.host.Id).Distinct())hosted[id].Add(cell);
                cell.mixedBricks=masonry && bonds.Select(b=>b.host.Brick.Id).Distinct().Count()>1;
                if(cell.mixedBricks)CrossBrick++;
                if(bonds.Select(b=>b.host.Id).Distinct().Count()>1)MultiHost++;
            }
            static List<Vector2> Clip(List<Vector2> poly,Vector2 normal,float distance){
                var result=new List<Vector2>();
                for(int i=0;i<poly.Count;i++){
                    var a=poly[i];var b=poly[(i+1)%poly.Count];
                    float da=Vector2.Dot(a,normal)-distance,db=Vector2.Dot(b,normal)-distance;
                    if(da<=0)result.Add(a);
                    if((da<0)!=(db<0))result.Add(Vector2.LerpUnclamped(a,b,da/(da-db)));
                }
                return result;
            }
            public void BuildField(float width,float height,float depth,int side=-1,Aperture opening=null,List<SkinTile> facadeTiles=null,
                Vector3 axis=default,Vector2 offset=default,float thickness=.012f,Material paint=null,string role="face"){
                // One uninterrupted field across the face. The seed and sites depend only on plaster dimensions.
                var rng=new System.Random(731);
                int nx=Mathf.CeilToInt(width/.22f),ny=Mathf.CeilToInt(height/.17f);
                var sites=new List<Vector2>();
                for(int y=0;y<ny;y++)for(int x=0;x<nx;x++)sites.Add(new Vector2(
                    width*((x+.2f+.6f*(float)rng.NextDouble())/nx-.5f),height*(y+.2f+.6f*(float)rng.NextDouble())/ny));
                int first=cells.Count;
                var n=axis==Vector3.zero?side*Vector3.forward:axis;float plane=depth/2+.012f;
                foreach(var s in sites){
                    var poly=new List<Vector2>{new(-width/2,0),new(width/2,0),new(width/2,height),new(-width/2,height)};
                    foreach(var other in sites)if(other!=s && (other-s).sqrMagnitude<.38f)poly=Clip(poly,other-s,Vector2.Dot((other+s)*.5f,other-s));
                    foreach(var piece in OutsideOpening(poly,opening))AddPolygon(piece);
                }
                void AddPolygon(List<Vector2> poly){
                    for(int i=0;i<poly.Count;i++)poly[i]+=offset;
                    var centre=poly.Aggregate(Vector2.zero,(a,b)=>a+b)/poly.Count;
                    var origin=Point(centre,n,plane);
                    var vertices=poly.Select(v=>Point(v,n,plane)-origin).Concat(poly.Select(v=>Point(v,n,plane-thickness)-origin)).ToArray();
                    var indices=new List<int>();int count=poly.Count;
                    for(int i=1;i+1<count;i++){indices.AddRange(new[]{0,i+1,i,count,count+i,count+i+1});}
                    for(int i=0;i<count;i++){int j=(i+1)%count;indices.AddRange(new[]{i,j,count+j,i,count+j,count+i});}
                    var mesh=new Mesh{name="抹灰断片"};
                    if(Vector3.Dot(Vector3.Cross(vertices[indices[1]]-vertices[indices[0]],vertices[indices[2]]-vertices[indices[0]]),n)<0)indices.Reverse();
                    // Separate cap and side normals. The intact finish is a continuous plane.
                    mesh.vertices=indices.Select(i=>vertices[i]).ToArray();
                    mesh.triangles=Enumerable.Range(0,indices.Count).ToArray();mesh.RecalculateNormals();mesh.RecalculateBounds();
                    var go=new GameObject(masonry||standard?wall.name+"/"+role+"/"+cells.Count:"过梁抹灰 "+cells.Count);go.transform.SetParent(root,false);
                    go.transform.SetPositionAndRotation(wall.transform.TransformPoint(origin),wall.transform.rotation);
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=paint?paint:plaster;
                    var tile=new SkinTile{mesh=go.transform,initial=go.transform.position,outward=wall.transform.TransformDirection(n)};
                    Register(tile,poly.ToArray(),n,plane);
                    facadeTiles?.Add(tile);
                }
                // The two copies of a clipped Voronoi edge run in opposite directions.
                var shared=new Dictionary<(Vector2Int,Vector2Int),Patch>();
                Vector2Int Key(Vector2 p)=>Vector2Int.RoundToInt(p*10000f);
                foreach(var a in cells.Skip(first)){
                    for(int j=0;j<a.polygon.Length;j++){
                        var v=a.polygon[j];var w=a.polygon[(j+1)%a.polygon.Length];
                        var k=Key(v);var l=Key(w);
                        if(!shared.TryGetValue((l,k),out var b)){shared[(k,l)]=a;continue;}
                        var edge=new Edge{a=a,b=b,start=v,end=w};edges.Add(edge);a.edges.Add(edge);b.edges.Add(edge);
                    }
                }
            }
            public void CoverBox(Vector3 centre,Vector3 size,Vector3 normal,Material paint,string role,List<SkinTile> tiles){
                var span=UV(size,normal);
                float thickness=Mathf.Abs(Vector3.Dot(size,normal)),plane=Vector3.Dot(centre,normal)+thickness*.5f;
                // BuildField uses a bottom-centred rectangle in surface coordinates.
                BuildField(span.x,span.y,(plane-.012f)*2,1,null,tiles,normal,UV(centre,normal)-Vector2.up*span.y*.5f,thickness,paint,role);
            }
            static IEnumerable<List<Vector2>> OutsideOpening(List<Vector2> poly,Aperture opening){
                if(opening==null){yield return poly;yield break;}
                float lo=opening.center-opening.width/2,hi=opening.center+opening.width/2,sill=opening.sillCourses*.245f;
                if(poly.All(v=>v.x<=lo)||poly.All(v=>v.x>=hi)||poly.All(v=>v.y<=sill)){yield return poly;yield break;}
                var below=Clip(poly,Vector2.up,sill);
                var above=Clip(poly,Vector2.down,-sill);
                foreach(var part in new[]{below,Clip(above,Vector2.right,lo),Clip(above,Vector2.left,-hi)}){
                    float area=0;
                    for(int i=0;i<part.Count;i++)area+=Cross(part[i],part[(i+1)%part.Count]);
                    if(area>1e-7f)yield return part;
                }
            }
            static float Distance(Vector2 p,Edge e){
                var v=e.end-e.start;
                return Vector2.Distance(p,e.start+v*Mathf.Clamp01(Vector2.Dot(p-e.start,v)/Mathf.Max(1e-8f,v.sqrMagnitude)));
            }
            static bool Meets(Vector2 p,Edge e)=>(e.start-p).sqrMagnitude<1e-8f||(e.end-p).sqrMagnitude<1e-8f;
            void Tear(Edge e){
                e.torn=true;Torn++;
                var obj=new GameObject("裂纹");obj.transform.SetParent(e.a.tile.mesh,false);
                var line=obj.AddComponent<LineRenderer>();e.line=line;line.useWorldSpace=false;line.sharedMaterial=dark;
                line.positionCount=2;line.startWidth=.009f;line.endWidth=.004f;
                var offset=e.a.restOffset;
                line.SetPosition(0,Point(e.start,e.a.normal,e.a.plane+.001f)-offset);
                line.SetPosition(1,Point(e.end,e.a.normal,e.a.plane+.001f)-offset);
            }
            public void Impact(Vector3 world,int power,Specimen.Piece p){
                disturbed=true;StrikeCount++;struck.Add(p.Id);
                if(mode=="cracks")pending.Enqueue((world,Mathf.Max(1,Array.FindLastIndex(strengths,v=>v<=power)+1),lastTick+3));
                if(masonry || standard){
                    // Plaster covers only the outside face. Find the struck finish at its actual pose.
                    bool PeelAt(Patch c){
                        var local=c.inverse.MultiplyPoint3x4(world);
                        if(c.tile.release>=0 || Mathf.Abs(Vector3.Dot(local,c.normal)-c.plane)>.055f ||
                            !Inside(UV(local,c.normal),c.polygon))return false;
                        Detach(c,Vector3.zero);
                        return true;
                    }
                    if(!hosted[p.Id].Exists(PeelAt))cells.Exists(PeelAt);
                }
            }
            void Crack(Vector3 world,int power){
                Edge best=null;float score=float.MaxValue;bool continuation=false;
                foreach(var e in edges){
                    if(e.torn||e.a.tile.release>=0||e.b.tile.release>=0)continue;
                    var at=e.a.inverse.MultiplyPoint3x4(world);if(Mathf.Abs(Vector3.Dot(at,e.a.normal)-e.a.plane)>.14f)continue;
                    float d=Distance(UV(at,e.a.normal),e);if(d>.18f+.023f*power)continue;
                    bool IsTip(Vector2 v){
                        int visible=0;
                        foreach(var old in edges){
                            if(!Meets(v,old))continue;
                            // A detached neighbour leaves a visible free lip. It remains a tear
                            // origin on the next strike even after the original line has fallen away.
                            if(old.rimAt>=0 && old.rimAt<StrikeCount && (old.a.tile.release<0)!=(old.b.tile.release<0))return true;
                            if(old.torn && old.line && old.line.enabled)visible++;
                        }
                        return visible==1;
                    }
                    bool tip=IsTip(e.start)||IsTip(e.end);
                    float weight=d-(tip?.42f:0);
                    if(weight<score){best=e;score=weight;continuation=tip;}
                }
                if(best!=null){if(continuation)Extended++;Tear(best);}
            }
            void Locate(Patch c){
                var bonds=c.bonds;
                int previousCount=c.attached;
                // Choose the surviving motion with the largest agreeing set, even when the whole beam moves.
                Bond best=null;int highest=0;
                foreach(var b in bonds){
                    if(b.lost)continue;
                    if(!b.checkedSpall && b.host.AfterSpall!=null){
                        b.checkedSpall=true;
                        if(!b.host.AfterSpall.Any(cell=>cell.Contains(b.materialPoint+b.host.Cell.Centre,.002f)))b.lost=true;
                    }
                    b.now=pose[b.host.Id].MultiplyPoint3x4(b.rest);
                }
                foreach(var b in bonds){
                    if(b.lost)continue;
                    var candidate=pose[b.host.Id];
                    int agreeing=0;
                    foreach(var a in bonds)if(!a.lost&&SamePlasterMotion(candidate.MultiplyPoint3x4(a.rest),a.now))agreeing++;
                    if(agreeing>highest){highest=agreeing;best=b;}
                    if(agreeing==bonds.Length)break;
                }
                if(best==null){c.attached=0;return;}
                var t=best.host.T;
                var matrix=pose[best.host.Id];
                c.attached=0;
                foreach(var a in bonds)if(!a.lost){
                    if(!SamePlasterMotion(matrix.MultiplyPoint3x4(a.rest),a.now))a.lost=true;
                    else c.attached++;
                }
                if((masonry || standard) && c.attached<previousCount){
                    Sheared++;
                    if(LostPlasterGrip(c.attached,bonds.Length)){
                        Detach(c,Vector3.zero);
                        return;
                    }
                }
                Quaternion curl=Quaternion.identity;
                if(c.attached>0 && c.attached<bonds.Length){
                    Vector3 seat=Vector3.zero,loose=Vector3.zero;
                    foreach(var a in bonds){if(a.lost)loose+=a.rest;else seat+=a.rest;}
                    seat/=c.attached;loose/=bonds.Length-c.attached;
                    var axis=Vector3.Cross(loose-seat,c.normal);
                    if(axis.sqrMagnitude>1e-8f){
                        curl=Quaternion.AngleAxis(8f*(bonds.Length-c.attached)/bonds.Length,axis.normalized);
                        matrix=matrix*Matrix4x4.TRS(seat-curl*seat,curl,Vector3.one);
                    }
                }
                c.inverse=matrix.inverse;
                c.tile.mesh.SetPositionAndRotation(matrix.MultiplyPoint3x4(c.restOffset),t.rotation*curl*c.restRot);
            }
            void Detach(Patch c,Vector3 velocity){
                if(c.tile.release>=0)return;
                c.tile.release=lastTick;c.tile.fallVelocity=Vector3.ClampMagnitude(velocity,4)+c.tile.outward*.35f;
                foreach(var e in c.edges){
                    if(e.rimAt<0)e.rimAt=StrikeCount;
                    if(e.line)e.line.enabled=false;
                }
            }
            void Track(Transform t,Matrix4x4 start,Specimen.Piece p,bool fragment){
                if(!t||!tracked.Add(t))return;
                var mf=t.GetComponent<MeshFilter>();if(!mf)return;
                var vertices=mf.sharedMesh.vertices.Distinct().Append(Vector3.zero).ToArray();
                tracks.Add(new Travel{item=t,vertices=vertices,radius=vertices.Max(v=>v.magnitude),source=p,previous=start,fragment=fragment});
            }
            void Sweep(){
                foreach(var tr in tracks){
                    if(!tr.item)continue;
                    var current=tr.item.localToWorldMatrix;
                    if(current==tr.previous)continue;
                    var swept=new Bounds((Vector3)tr.previous.GetColumn(3),Vector3.zero);
                    swept.Encapsulate((Vector3)current.GetColumn(3));
                    swept.Expand(tr.radius*2+.002f);
                    foreach(var c in cells){
                        if(masonry && (c.tile.release>=0 || !c.swept.Intersects(swept)))continue;
                        var before=c.previous*tr.previous;var after=c.inverse*current;
                        var origin=after.MultiplyPoint3x4(Vector3.zero);
                        var from=before.MultiplyPoint3x4(Vector3.zero);
                        float za=Vector3.Dot(from,c.normal)-c.plane,zb=Vector3.Dot(origin,c.normal)-c.plane;
                        if(Mathf.Min(za,zb)>tr.radius||Mathf.Max(za,zb)<-tr.radius)continue;
                        if(Mathf.Min(from.x,origin.x)>c.centre.x+.45f+tr.radius||Mathf.Max(from.x,origin.x)<c.centre.x-.45f-tr.radius)continue;
                        if(masonry && (Mathf.Min(from.y,origin.y)>c.centre.y+.3f+tr.radius||Mathf.Max(from.y,origin.y)<c.centre.y-.3f-tr.radius))continue;
                        foreach(var v in tr.vertices){
                            var a=before.MultiplyPoint3x4(v);var b=after.MultiplyPoint3x4(v);
                            float da=Vector3.Dot(a,c.normal)-c.plane,db=Vector3.Dot(b,c.normal)-c.plane;
                            if(da>0||db<=0)continue;
                            var cut=Vector3.LerpUnclamped(a,b,-da/(db-da));
                            if(!Inside(UV(cut,c.normal),c.polygon))continue;
                            Exits++;exitSources.Add(tr.source.Id);
                            if(c.tile.release<0){
                                if(mode!="legacy")Detach(c,(current.MultiplyPoint3x4(v)-tr.previous.MultiplyPoint3x4(v))/Time.fixedDeltaTime);
                            }
                            if(c.tile.release<0 && c.tile.mesh.gameObject.activeInHierarchy){
                                var world=c.inverse.inverse.MultiplyPoint3x4(cut);
                                if(c.tile.mesh.GetComponent<Renderer>().bounds.SqrDistance(world)<.000025f)Blocked++;
                            }
                            break;
                        }
                    }
                    tr.previous=current;
                }
            }
            public void Step(int tick){
                var start=System.Diagnostics.Stopwatch.GetTimestamp();lastTick=tick;
                if(masonry){
                    StepBrickSkin(tick);
                    LastMs=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                    return;
                }
                if(!standard)foreach(var c in cells)if(c.tile.externalAttachment && c.edges.Count>0 && c.tile.release>=0)c.tile.Step(tick);
                bool changed=disturbed || !originalBody || !originalBody.IsSleeping();
                if(changed){
                    foreach(var p in wall.Wall.Pieces){
                        if(p.Chip)Track(p.Chip,Matrix4x4.TRS(p.ChipStart,p.T.rotation,Vector3.one),p,true);
                        if(p.Group!=originalBody && !tracked.Contains(p.T))Track(p.T,priorPose[p.Id],p,false);
                        priorPose[p.Id]=p.T.localToWorldMatrix;
                        pose[p.Id]=priorPose[p.Id]*Matrix4x4.Translate(-p.Rest);
                    }
                    foreach(var c in cells){
                        c.previous=c.inverse;
                        if(mode!="legacy" && c.tile.release<0)Locate(c);
                    }
                    Sweep();
                    if(mode!="legacy"){
                        removes.Clear();
                        foreach(var c in cells)if(c.tile.release<0 && c.attached==0 &&
                            !CanHang(c))removes.Add(c);
                        foreach(var c in removes)Detach(c,Vector3.zero);
                    }
                    while(pending.Count>0 && pending.Peek().at<=tick){var hit=pending.Dequeue();Crack(hit.world,hit.power);}
                    if(mode!="legacy")PartialPeak=Mathf.Max(PartialPeak,cells.Count(c=>c.tile.release<0&&c.attached>0&&c.attached<c.bonds.Length));
                }
                LastMs=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            }
            void StepBrickSkin(int tick){
                // Mortar can move a half before the material releases its rigidbody.
                moving.Clear();
                foreach(var p in wall.Wall.Pieces){
                    var current=p.T.localToWorldMatrix;
                    var last=priorPose[p.Id];
                    if(current==last)continue;
                    pose[p.Id]=current*bind[p.Id];
                    if(!tracked.Contains(p.T))Track(p.T,last,p,false);
                    priorPose[p.Id]=current;
                    foreach(var c in hosted[p.Id]){
                        if(c.movedAt==tick || c.tile.release>=0)continue;
                        c.movedAt=tick;c.previous=c.inverse;moving.Add(c);
                    }
                }
                foreach(var c in moving){
                    Locate(c);
                    var now=c.tile.mesh.position;
                    c.swept=new Bounds(c.previousCentre,Vector3.zero);
                    c.swept.Encapsulate(now);c.swept.Expand(2*c.radius);
                    c.previousCentre=now;
                }
                if(moving.Count>0 || tracks.Count>0)Sweep();
                foreach(var c in moving){
                    c.previous=c.inverse;
                    if(!c.mixedBricks || c.witnessedRide || c.tile.release>=0 || c.attached!=c.bonds.Length ||
                        Quaternion.Angle(c.tile.mesh.rotation,wall.transform.rotation)<=3f)continue;
                    // Read back the displayed patch against the actual local points on both moving bricks.
                    bool riding=true;
                    foreach(var b in c.bonds){
                        if(Vector3.Distance(c.tile.mesh.TransformPoint(b.skinPoint),b.host.T.TransformPoint(b.materialPoint))>.025f){
                            riding=false;break;
                        }
                    }
                    if(riding){c.witnessedRide=true;Carried++;}
                }
                while(pending.Count>0 && pending.Peek().at<=tick){var hit=pending.Dequeue();Crack(hit.world,hit.power);}
            }
            bool CanHang(Patch c){
                // Plaster can bridge a small hollow via an intact edge to bonded plaster.
                return c.edges.Any(e=>!e.torn && (e.a==c?e.b:e.a) is Patch next && next.attached>0 && next.tile.release<0);
            }
        }
    }
}

