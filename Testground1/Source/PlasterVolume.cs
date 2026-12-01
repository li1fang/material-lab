using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed partial class PlasterVolume
        {
            public sealed class Seat
            {
                public Specimen.Piece piece;
                public Matrix4x4 originalInverse,change;
                public List<PowerWall.Cell> spall;
                Rigidbody group;
                bool active;
                public bool Update(){
                    var matrix=piece.T.localToWorldMatrix*originalInverse;
                    bool visible=piece.T.gameObject.activeInHierarchy;
                    bool changed=matrix!=change || spall!=piece.AfterSpall || group!=piece.Group || active!=visible;
                    change=matrix;spall=piece.AfterSpall;
                    group=piece.Group;active=visible;
                    return changed;
                }
            }
            public sealed class Anchor {public Seat seat;public Vector3 rest,local;public bool lost;}
            public sealed class Cell
            {
                public readonly List<(MeshRenderer renderer,Vector3[] vertices,int[] triangles)> faces=new();
                public readonly List<Cell> children=new();
                public Transform root;
                public Specimen.Piece host;
                public Vector3 socket;
                public bool free,inner;
                Vector3 speed;
                public Anchor[] anchors;
                public Vector3 rest;
                public List<PowerWall.Cell> solids;
                public Material skin,cut;
                public PaintTriangle paint;
                public PowerWall.Cell paintEnvelope;
                public Vector3 paintNormal;
                public bool rollingGear;
                public bool flatFacing;
                public Queue<Anchor> peeledAnchors;
                public bool checkSheetAttachment;
                public readonly List<(Vector3 point,Vector3 direction,float reach)> panelCraters=new();
                public void Detach(Vector3 kick){
                    if(free)return;
                    free=true;speed=kick;
                    foreach(var child in children)child.Detach(kick);
                }
                public void Step(float dt,bool moved){
                    if(!root.gameObject.activeSelf)return;
                    if(!free){
                        if(!moved)return;
                        foreach(var a in anchors)
                            if(!a.lost && (!a.seat.piece.T.gameObject.activeInHierarchy || a.seat.spall!=null &&
                                !a.seat.spall.Any(c=>c.Contains(a.local+a.seat.piece.Cell.Centre,.002f))))a.lost=true;
                        Seat best=null;int surviving=0;
                        foreach(var candidate in anchors){
                            if(candidate.lost)continue;
                            int count=0;
                            foreach(var a in anchors)if(!a.lost && SamePlasterMotion(candidate.seat.change.MultiplyPoint3x4(a.rest),a.seat.change.MultiplyPoint3x4(a.rest)))count++;
                            if(count>surviving){surviving=count;best=candidate.seat;}
                        }
                        if(!LostPlasterGrip(surviving,anchors.Length)){
                            foreach(var a in anchors)if(!SamePlasterMotion(best.change.MultiplyPoint3x4(a.rest),a.seat.change.MultiplyPoint3x4(a.rest)))a.lost=true;
                            root.SetPositionAndRotation(best.change.MultiplyPoint3x4(rest),best.change.rotation);
                            return;
                        }
                        Detach(Vector3.zero);
                    }
                    speed+=Physics.gravity*dt;
                    root.position+=speed*dt;
                    if(root.position.y<.025f)root.gameObject.SetActive(false);
                }
            }
            readonly List<Cell> cells=new();
            readonly Transform parent;
            readonly (Collider c,Specimen.Piece p)[] anchors;
            readonly Dictionary<Specimen.Piece,Seat> seats=new();
            public Bounds Bounds;
            public int ArtworkMeshes,ArtworkTriangles,TextureSlots;
            public string Source;
            bool cutsAcrossNeighbors;
            bool hasSectorBonds;
            public int Count=>cells.Count;
            public int Released=>cells.Count(c=>c.free);
            public int InnerReleased=>cells.Count(c=>c.free && c.inner);
            PlasterVolume(Transform parent,IEnumerable<ConcreteWallRuntime> core){
                this.parent=parent;
                anchors=core.SelectMany(w=>w.Targets.Select(k=>(k.Key,k.Value))).ToArray();
            }
            Cell NewCell(string id,Vector3 at,bool inner,Cell socket=null,Vector3[] supportOffsets=null){
                var c=new Cell{root=new GameObject(id).transform,inner=inner,rest=at};c.root.SetParent(parent,false);c.root.position=at;
                if(socket!=null){
                    c.host=socket.host;c.socket=socket.socket;c.anchors=socket.anchors;socket.children.Add(c);
                }else{
                    Anchor Grip(Vector3 sample){
                        var result=new Anchor();float best=float.PositiveInfinity;
                        foreach(var a in anchors){
                            if(a.c.bounds.SqrDistance(sample)>best)continue;
                            var pos=a.c.ClosestPoint(sample);float d=(pos-sample).sqrMagnitude;if(d>=best)continue;
                            best=d;
                            if(!seats.TryGetValue(a.p,out var seat)){
                                seat=new Seat{piece=a.p,originalInverse=a.p.T.worldToLocalMatrix,change=Matrix4x4.identity};seats.Add(a.p,seat);
                            }
                            result.seat=seat;result.rest=pos;result.local=a.p.T.InverseTransformPoint(pos);
                        }
                        return result;
                    }
                    var defaultOffset=new Vector3(.065f,.07f,.035f);
                    c.anchors=(supportOffsets??new[]{Vector3.zero,defaultOffset,-defaultOffset}).Select(offset=>Grip(at+offset)).ToArray();
                    c.host=c.anchors[0].seat.piece;c.socket=c.anchors[0].local;
                }
                cells.Add(c);return c;
            }
            void Surface(Cell c,Mesh mesh,Material[] mats,Transform pose=null){
                var part=new GameObject(mesh.name).transform;part.SetParent(c.root,false);
                if(pose!=null){
                    part.SetParent(pose,false);part.SetParent(c.root,true);
                }
                part.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=part.gameObject.AddComponent<MeshRenderer>();r.sharedMaterials=mats;
                c.faces.Add((r,mesh.vertices,mesh.triangles));
                if(cells.Count==1&&c.faces.Count==1)Bounds=r.bounds;else Bounds.Encapsulate(r.bounds);
            }
            public void Step(){
                bool moved=false;foreach(var s in seats.Values)moved|=s.Update();
                if(hasSectorBonds){if(moved)StepCurvedAttachment();return;}
                foreach(var c in cells){
                    if(!c.free&&!moved&&!c.checkSheetAttachment&&(c.peeledAnchors?.Count??0)==0)continue;
                    if(c.peeledAnchors!=null)StepBondedSheet(c,moved);
                    else if(c.paintEnvelope!=null&&!c.flatFacing)StepTankPanel(c,moved);
                    else{
                        bool attached=c.flatFacing&&!c.free;
                        c.Step(Time.fixedDeltaTime,moved);
                        if(attached&&c.free)WholePanelsPeeled++;
                    }
                }
            }
            public void Query(Ray ray,ref float limit,ref Cell cell){
                Query(ray,ref limit,ref cell,out _);
            }
            void Query(Ray ray,ref float limit,ref Cell cell,out SurfaceHit hit,IEnumerable<Cell> subset=null){
                hit=default;
                // Dynamic parts can follow a falling core. Per-part renderer bounds include its current pose.
                foreach(var c in subset??cells){
                    if(c.free)continue;
                    for(int k=0;k<c.faces.Count;k++){
                        var face=c.faces[k];
                        if(!face.renderer.bounds.IntersectRay(ray,out float near)||near>limit)continue;
                        var m=face.renderer.transform.worldToLocalMatrix;
                        var o=m.MultiplyPoint3x4(ray.origin);var d=m.MultiplyVector(ray.direction);
                        var v=face.vertices;var tri=face.triangles;
                        for(int i=0;i<tri.Length;i+=3){
                            var a=v[tri[i]];var ab=v[tri[i+1]]-a;var ac=v[tri[i+2]]-a;
                            var normal=Vector3.Cross(d,ac);float det=Vector3.Dot(ab,normal);
                            if(Mathf.Abs(det)<1e-10f)continue;
                            var delta=o-a;float u=Vector3.Dot(delta,normal)/det;if(u<0||u>1)continue;
                            var q=Vector3.Cross(delta,ab);float w=Vector3.Dot(d,q)/det;if(w<0||u+w>1)continue;
                            float t=Vector3.Dot(ac,q)/det;if(t<0||t>limit)continue;
                            limit=t;cell=c;
                            var n=face.renderer.transform.TransformDirection(Vector3.Cross(ab,ac).normalized);
                            hit=new SurfaceHit{face=k,triangle=i,normal=Vector3.Dot(n,ray.direction)>0?-n:n};
                        }
                    }
                }
            }
            static Mesh Wedge(Vector3[] points,Vector3 centre){
                var verts=new List<Vector3>();
                void Quad(int a,int b,int c,int d){
                    if(Vector3.Dot(Vector3.Cross(points[b]-points[a],points[c]-points[a]),(points[a]+points[c])*.5f-centre)<0)(b,d)=(d,b);
                    foreach(int j in new[]{a,b,c,a,c,d})verts.Add(points[j]-centre);
                }
                Quad(0,1,2,3);Quad(4,5,6,7);Quad(0,4,5,1);Quad(1,5,6,2);Quad(2,6,7,3);Quad(3,7,4,0);
                var mesh=new Mesh{name="径向石膏断面"};mesh.vertices=verts.ToArray();mesh.triangles=Enumerable.Range(0,verts.Count).ToArray();
                mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
            }
            public static PlasterVolume Revolve(Transform parent,Vector3 origin,ConcreteWallRuntime core,Material outer,Material inside,
                CupRecipe spec,bool cutVolume,bool coarse,bool bonded=false){
                var art=new PlasterVolume(parent,new[]{core}){cutsAcrossNeighbors=true,hasSectorBonds=bonded};
                float Radius(float t){float s=1-t;var r=spec.radii;return s*s*s*r[0]+3*s*s*t*r[1]+3*s*t*t*r[2]+t*t*t*r[3];}
                int levels=coarse?Mathf.Max(3,spec.bands/2):spec.bands;
                int sectors=coarse?Mathf.Max(12,spec.sectors*2/3):spec.sectors;
                for(int j=0;j<levels;j++)for(int i=0;i<sectors;i++){
                    Vector3 Corner(int side,int row,int depth){
                        float t=(j+row)/(float)levels;
                        float a=2*Mathf.PI*(i+side)/(float)sectors;
                        var r=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                        float inner=spec.coreWidth*.5f/Mathf.Max(Mathf.Abs(r.x),Mathf.Abs(r.z));
                        return origin+r*Mathf.Lerp(inner,Radius(t),depth*.5f)+Vector3.up*(t*spec.height+.003f);
                    }
                    Cell root=null;
                    for(int layer=0;layer<2;layer++){
                        var corners=new[]{Corner(0,0,layer),Corner(1,0,layer),Corner(1,1,layer),Corner(0,1,layer),
                            Corner(0,0,layer+1),Corner(1,0,layer+1),Corner(1,1,layer+1),Corner(0,1,layer+1)};
                        var mid=corners.Aggregate(Vector3.zero,(a,b)=>a+b)/8;
                        Vector3[] grips=null;
                        if(bonded&&layer==0){
                            grips=new[]{Vector3.Lerp(corners[0],corners[2],.28f)-mid,Vector3.Lerp(corners[0],corners[2],.72f)-mid,
                                Vector3.Lerp(corners[1],corners[3],.28f)-mid,Vector3.Lerp(corners[1],corners[3],.72f)-mid};
                        }
                        var c=art.NewCell($"旋转石膏/{j}/{i}/{layer}",mid,layer==0,root,grips);
                        art.Surface(c,Wedge(corners,mid),new[]{layer==0?inside:outer});
                        if(cutVolume){
                            c.solids=new(){Convex(corners.Select(p=>p-mid).ToArray())};
                            c.skin=layer==0?inside:outer;c.cut=inside;
                        }
                        if(layer==0){
                            root=c;
                            if(bonded)art.curveSectors.Add((root,j,i));
                        }
                    }
                }
                return art;
            }
            public static PlasterVolume Tank(Transform parent,Vector3 origin,ConcreteWallRuntime[] core,Material fracture,float scale,bool cutVolume){
                var art=new PlasterVolume(parent,core);
                var source=new RangeTankModel(Resources.Load<TextAsset>("RangeTank"));
                HouseRequire(source.Digest.Equals("2d1204bf6b47b8a7e984990e7fc89965a69f33224200e43b1852045d5e955509",StringComparison.OrdinalIgnoreCase),"Unregistered T-34 sculpture source");
                source.Pose(origin,0,0,0);source.Root.localScale=Vector3.one*scale;
                art.Source=source.Digest;
                foreach(var r in source.Root.GetComponentsInChildren<MeshRenderer>()){
                    art.ArtworkMeshes++;
                    var mesh=r.GetComponent<MeshFilter>().sharedMesh;var verts=mesh.vertices;
                    var slots=r.sharedMaterials;
                    art.TextureSlots+=slots.Where(m=>m).Sum(m=>m.GetTexturePropertyNames().Count(p=>m.GetTexture(p)));
                    var bs=r.bounds;
                    var buckets=new Dictionary<Vector3Int,List<int>[]>();
                    for(int s=0;s<mesh.subMeshCount;s++){
                        var tris=mesh.GetTriangles(s);art.ArtworkTriangles+=tris.Length/3;
                        for(int i=0;i<tris.Length;i+=3){
                            var a=tris[i];var b=tris[i+1];var d=tris[i+2];
                            var mid=r.transform.TransformPoint((verts[a]+verts[b]+verts[d])/3);
                            var key=bs.size.magnitude<1.05f?Vector3Int.zero:Vector3Int.FloorToInt((mid-origin)/.72f);
                            if(!buckets.TryGetValue(key,out var groups)){
                                groups=Enumerable.Range(0,mesh.subMeshCount).Select(_=>new List<int>()).ToArray();buckets.Add(key,groups);
                            }
                            groups[s].Add(a);groups[s].Add(b);groups[s].Add(d);
                        }
                    }
                    foreach(var entry in buckets){
                        var list=entry.Value;var ids=list.SelectMany(t=>t).Distinct().ToArray();
                        var mid=r.transform.TransformPoint(ids.Aggregate(Vector3.zero,(v,k)=>v+verts[k])/ids.Length);
                        var c=art.NewCell("石膏雕塑/"+r.name+"/"+entry.Key,mid,false);
                        c.cut=cutVolume?fracture:null;
                        var m=mesh;
                        if(buckets.Count>1){
                            // Retain the source vertex streams, submeshes, UVs and painted surfaces.
                            m=UnityEngine.Object.Instantiate(mesh);
                            for(int s=0;s<list.Length;s++)m.SetTriangles(list[s],s,false);
                            var bound=new Bounds(verts[ids[0]],Vector3.zero);foreach(var k in ids)bound.Encapsulate(verts[k]);m.bounds=bound;
                            // Close the cut against a recessed plaster back, preserving the original exterior.
                            var inset=Vector3.ClampMagnitude(c.host.T.TransformPoint(c.socket)-mid,.18f);
                            var back=new List<Vector3>();
                            var boundary=new Dictionary<(Vector3,Vector3),bool>();
                            void Edge(Vector3 a,Vector3 b){if(!boundary.Remove((b,a)))boundary[(a,b)]=true;}
                            foreach(var tris in list)for(int i=0;i<tris.Count;i+=3){
                                Vector3 A(int n)=>r.transform.TransformPoint(verts[tris[i+n]])-mid;
                                var a=A(0);var b=A(1);var d=A(2);
                                back.AddRange(new[]{d+inset,b+inset,a+inset});Edge(a,b);Edge(b,d);Edge(d,a);
                            }
                            foreach(var pair in boundary.Keys){
                                var (a,b)=pair;back.AddRange(new[]{b,a,a+inset,b,a+inset,b+inset});
                            }
                            var cut=new Mesh{name="石膏内断面",indexFormat=IndexFormat.UInt32};
                            cut.vertices=back.ToArray();cut.triangles=Enumerable.Range(0,back.Count).ToArray();cut.RecalculateNormals();cut.RecalculateBounds();
                            if(!cutVolume)art.Surface(c,cut,new[]{fracture});
                            else UnityEngine.Object.Destroy(cut);
                        }
                        art.Surface(c,m,slots,r.transform);
                    }
                }
                source.Root.gameObject.SetActive(false);UnityEngine.Object.Destroy(source.Root.gameObject);
                HouseRequire(art.ArtworkMeshes==203&&art.ArtworkTriangles>0,"Incomplete sculpture artwork");
                return art;
            }
        }
    }
}
