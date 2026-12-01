using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal enum WallCut { Shared, Spatial }

    internal sealed class PowerWall
    {
        internal const int Front=-1,Back=-2;
        const float Epsilon=.000008f;
        internal sealed class Face
        {
            internal int Other;
            internal Vector3 Normal;
            internal Vector3[] Loop;
            internal Vector3 Centre=>Loop.Aggregate(Vector3.zero,(a,b)=>a+b)/Loop.Length;
        }
        internal sealed class Cell
        {
            internal int Id;
            internal Vector3 Centre;
            internal Face[] Faces;
            internal float Volume;
            internal Vector3[] Points;
            internal bool Has(int label)=>Array.Exists(Faces,f=>f.Other==label);
            internal bool Contains(Vector3 p,float margin=.000075f)
            {
                foreach(var face in Faces)
                    if(!(Vector3.Dot(face.Normal,p-face.Loop[0])<=margin))return false;
                return true;
            }
        }
        internal sealed class Bar
        {
            internal int A,B,Axis,Row;
            internal Vector3 Seam,EndA,EndB;
        }
        internal readonly Vector3 Size;
        internal readonly Cell[] Cells;
        internal readonly Bar[] Bars;
        internal readonly float MaxSpan,MaxVolume;

        internal PowerWall(Vector3 size,int seed,WallCut cut=WallCut.Spatial)
        {
            Size=size;MaxSpan=Mathf.Min(1.1f,Mathf.Min(size.x,size.y)*.78f);
            MaxVolume=size.x*size.y*size.z*.30f;
            if(cut==WallCut.Shared)
            {
                Cells=SharedCells(size,seed);
                Bars=Steel(Cells,size);
                return;
            }
            var rand=new System.Random(seed);
            for(int pass=0;pass<40;pass++)
            {
                var sites=new List<(Vector3 p,float w)>();
                void Layer(int across,int rows,float depth,float jitter)
                {
                    for(int y=0;y<rows;y++)for(int x=0;x<across;x++)
                    {
                        float X=((x+.5f+((float)rand.NextDouble()-.5f)*jitter)/across-.5f)*size.x;
                        float Y=((y+.5f+((float)rand.NextDouble()-.5f)*jitter)/rows-.5f)*size.y;
                        sites.Add((new Vector3(X,Y,depth),((float)rand.NextDouble()-.5f)*.023f));
                    }
                }
                // These two strata are sampled independently. Core sites form
                // some through-thickness pieces and interrupt any laminate seam.
                Layer(3,2,-size.z*.34f,1.10f);
                Layer(2,3,size.z*.34f,1.07f);
                Layer(3,3,0,.80f);
                Vector3 Metric(Vector3 v)=>new(v.x,v.y,v.z*4.15f);
                var cells=new Cell[sites.Count];
                for(int i=0;i<sites.Count;i++)
                {
                    var shape=Box(size);
                    for(int j=0;j<sites.Count&&shape.Count>0;j++)
                    {
                        if(i==j)continue;
                        Vector3 a=sites[i].p,b=sites[j].p,n=Metric(b-a);
                        float limit=(Vector3.Dot(b,Metric(b))-sites[j].w-Vector3.Dot(a,Metric(a))+sites[i].w)*.5f;
                        shape=Clip(shape,n.normalized,limit/n.magnitude,j);
                    }
                    cells[i]=new Cell{Id=i,Faces=shape.ToArray()};
                    if(shape.Count==0)break;
                    Measure(cells[i]);
                }
                if(cells.Any(c=>c==null||c.Volume<.00125f||c.Faces.Length<4)||
                    !cells.Any(c=>c.Has(Front)&&!c.Has(Back))||!cells.Any(c=>c.Has(Back)&&!c.Has(Front))||
                    !cells.Any(c=>c.Has(Front)&&c.Has(Back)))continue;
                float expected=size.x*size.y*size.z;
                if(Mathf.Abs(cells.Sum(c=>c.Volume)-expected)>expected*.0008f)continue;
                if(!PairFaces(cells))continue;
                var bars=Steel(cells,size);
                if(!cells.Any(c=>c.Has(Front)&&bars.Any(b=>b.A==c.Id||b.B==c.Id)))continue;
                Cells=cells;Bars=bars;return;
            }
            throw new InvalidOperationException("No closed, mixed-depth power partition for this wall");
        }

        static Cell[] SharedCells(Vector3 size,int seed)
        {
            var plan=new NaturalWallLayout(new Vector2(size.x,size.y),size.z,seed,buildSeams:false);
            float half=size.z*.5f;
            return plan.Cells.Select(part=>{
                var points=part.Corners.Select(i=>plan.Nodes[i]).ToArray();
                Vector3 At(Vector2 p,float z)=>new(p.x,p.y,z);
                var faces=new List<Face>{
                    new(){Other=Front,Normal=Vector3.back,Loop=points.Reverse().Select(p=>At(p,-half)).ToArray()},
                    new(){Other=Back,Normal=Vector3.forward,Loop=points.Select(p=>At(p,half)).ToArray()}
                };
                for(int i=0;i<points.Length;i++)
                {
                    Vector2 a=points[i],b=points[(i+1)%points.Length],delta=b-a;
                    // Use the same corner positions for the two owners of each seam.
                    int neighbor=part.Edges[i].Other(part.Id);
                    faces.Add(new Face{Other=neighbor<0?-3:neighbor,
                        Normal=new Vector3(delta.y,-delta.x,0).normalized,
                        Loop=new[]{At(a,-half),At(b,-half),At(b,half),At(a,half)}});
                }
                var cell=new Cell{Id=part.Id,Faces=faces.ToArray()};
                Measure(cell);
                return cell;
            }).ToArray();
        }

        internal static List<Face> Box(Vector3 size)
        {
            Vector3 p=size*.5f;var parts=new List<Face>();
            void Side(int id,Vector3 n,Vector3 u,Vector3 v,float depth,float w,float h)
            {
                Vector3 o=n*depth;
                parts.Add(new Face{Other=id,Normal=n,Loop=new[]{o-u*w-v*h,o+u*w-v*h,o+u*w+v*h,o-u*w+v*h}});
            }
            Side(Front,Vector3.back,Vector3.left,Vector3.up,p.z,p.x,p.y);
            Side(Back,Vector3.forward,Vector3.right,Vector3.up,p.z,p.x,p.y);
            Side(-3,Vector3.left,Vector3.forward,Vector3.up,p.x,p.z,p.y);
            Side(-4,Vector3.right,Vector3.back,Vector3.up,p.x,p.z,p.y);
            Side(-5,Vector3.down,Vector3.right,Vector3.forward,p.y,p.x,p.z);
            Side(-6,Vector3.up,Vector3.right,Vector3.back,p.y,p.x,p.z);
            return parts;
        }

        internal static List<Face> Clip(List<Face> source,Vector3 normal,float limit,int neighbor)
        {
            var result=new List<Face>();var cut=new List<Vector3>();
            foreach(var face in source)
            {
                var pts=new List<Vector3>();var loop=face.Loop;
                for(int i=0;i<loop.Length;i++)
                {
                    Vector3 a=loop[i],b=loop[(i+1)%loop.Length];
                    float da=Vector3.Dot(a,normal)-limit,db=Vector3.Dot(b,normal)-limit;
                    if(da<=Epsilon)pts.Add(a);
                    if((da<-Epsilon&&db>Epsilon)||(da>Epsilon&&db<-Epsilon))
                    {
                        var p=Vector3.LerpUnclamped(a,b,da/(da-db));pts.Add(p);cut.Add(p);
                    }
                    else if(Mathf.Abs(da)<=Epsilon)cut.Add(a-normal*da);
                }
                var ring=Distinct(pts);
                if(ring.Length>=3)result.Add(new Face{Other=face.Other,Normal=face.Normal,Loop=ring});
            }
            var border=Distinct(cut);
            if(border.Length>=3&&result.Count>0)
            {
                Vector3 c=border.Aggregate(Vector3.zero,(a,b)=>a+b)/border.Length;
                Vector3 axis=Vector3.Cross(normal,Mathf.Abs(normal.y)<.8f?Vector3.up:Vector3.right).normalized;
                Vector3 other=Vector3.Cross(normal,axis);
                var ring=border.OrderBy(p=>Mathf.Atan2(Vector3.Dot(other,p-c),Vector3.Dot(axis,p-c))).ToArray();
                result.Add(new Face{Other=neighbor,Normal=normal,Loop=ring});
            }
            return result;
        }

        static void AddDistinct(List<Vector3> points,Vector3 p)
        {
            // Preserve the first representative and the exact tolerance used by both sides of a seam.
            foreach(var q in points)
                if(!((q-p).sqrMagnitude>Epsilon*Epsilon*9))return;
            points.Add(p);
        }

        static Vector3[] Distinct(List<Vector3> input)
        {
            var result=new List<Vector3>(input.Count);
            foreach(var p in input)AddDistinct(result,p);
            return result.ToArray();
        }

        internal static void Measure(Cell c)
        {
            var points=new List<Vector3>();
            foreach(var face in c.Faces)
                foreach(var point in face.Loop)AddDistinct(points,point);
            c.Points=points.ToArray();
            var sum=Vector3.zero;
            foreach(var point in c.Points)sum+=point;
            c.Centre=sum/c.Points.Length;
            c.Volume=0;
            foreach(var f in c.Faces)for(int i=1;i<f.Loop.Length-1;i++)
                c.Volume+=Mathf.Abs(Vector3.Dot(f.Loop[0]-c.Centre,Vector3.Cross(f.Loop[i]-c.Centre,f.Loop[i+1]-c.Centre)))/6;
        }

        internal static bool PairFaces(Cell[] cells)
        {
            foreach(var c in cells)foreach(var face in c.Faces.Where(f=>f.Other>=0))
            {
                var peer=Array.Find(cells[face.Other].Faces,f=>f.Other==c.Id);
                if(peer==null||peer.Loop.Length!=face.Loop.Length||
                    face.Loop.Any(p=>peer.Loop.All(q=>(p-q).sqrMagnitude>.00000008f)))return false;
                // Render each internal seam from one geometric face, with the latter
                // cell seeing its reverse. The collider uses the same points.
                if(c.Id<face.Other){peer.Loop=face.Loop.Reverse().ToArray();peer.Normal=-face.Normal;}
            }
            return true;
        }

        static Bar[] Steel(Cell[] cells,Vector3 size)
        {
            var binds=new List<Bar>();
            foreach(var cell in cells)foreach(var f in cell.Faces.Where(f=>f.Other>cell.Id))
            {
                var peer=cells[f.Other];
                for(int axis=0;axis<2;axis++)
                {
                    int rows=axis==0?8:9;
                    Vector3 direction=axis==0?Vector3.right:Vector3.up;
                    float component=Vector3.Dot(f.Normal,direction);
                    if(Mathf.Abs(component)<.12f)continue;
                    for(int row=0;row<rows;row++)
                    {
                        float t=(row+.63f)/rows-.5f;
                        Vector3 origin=axis==0?new Vector3(0,t*size.y,-size.z*.12f):new Vector3(t*size.x,0,size.z*.12f);
                        Vector3 p=origin+direction*(Vector3.Dot(f.Normal,f.Loop[0]-origin)/component);
                        if(!cell.Contains(p)||!peer.Contains(p))continue;
                        Vector3 u=direction*Mathf.Sign(component);
                        Vector3 End(Cell part,Vector3 d)
                        {
                            float extent=.122f;
                            while(extent>.012f&&!part.Contains(p+d*extent))extent*=.72f;
                            return p+d*extent;
                        }
                        binds.Add(new Bar{A=cell.Id,B=peer.Id,Axis=axis,Row=row,Seam=p,EndA=End(cell,-u),EndB=End(peer,u)});
                    }
                }
            }
            return binds.ToArray();
        }

        internal int PickFront(Vector3 at)
        {
            foreach(var cell in Cells)
                if(cell.Has(Front)&&cell.Contains(new Vector3(at.x,at.y,-Size.z*.5f)))return cell.Id;
            return Cells.Where(c=>c.Has(Front)).OrderBy(c=>(c.Centre-at).sqrMagnitude).First().Id;
        }

        internal bool WithinBudget(IEnumerable<int> ids)
        {
            var parts=ids.Select(id=>Cells[id]).ToArray();
            if(parts.Sum(p=>p.Volume)>MaxVolume)return false;
            var points=parts.SelectMany(p=>p.Points).ToArray();
            for(int i=0;i<points.Length;i++)for(int j=i+1;j<points.Length;j++)
                if((points[j]-points[i]).sqrMagnitude>MaxSpan*MaxSpan)return false;
            return true;
        }

        internal Mesh MeshFor(ISet<int> ids,Vector3 origin,bool showRough,Vector3? chip=null)
            =>MeshFor(Cells,Size,ids,origin,showRough,chip);

        internal static Mesh MeshFor(Cell[] cells,Vector3 size,ISet<int> ids,Vector3 origin,bool showRough,Vector3? chip=null)
        {
            var positions=new List<Vector3>();var outer=new List<int>();var cut=new List<int>();
            void Triangle(Vector3 a,Vector3 b,Vector3 c,List<int> triangles)
            {
                if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-14f)return;
                int index=positions.Count;triangles.Add(index);triangles.Add(index+1);triangles.Add(index+2);
                positions.Add(a-origin);positions.Add(b-origin);positions.Add(c-origin);
            }
            foreach(int id in ids.OrderBy(x=>x))foreach(var face in cells[id].Faces)
            {
                if(ids.Contains(face.Other))continue;
                var triangles=face.Other>=0?cut:outer;var loop=face.Loop;
                if(chip.HasValue&&face.Other==Front)
                {
                    // Small inward crater in the rendered cover. The structural
                    // convex hull and steel intersections retain their shape.
                    Vector3 pit=Vector3.Lerp(chip.Value,face.Centre,.30f);
                    pit.z=-size.z*.5f;
                    var rim=loop.Select(p=>Vector3.MoveTowards(pit,p,Mathf.Min(.068f,(p-pit).magnitude*.44f))).ToArray();
                    for(int i=0;i<loop.Length;i++)
                    {
                        int j=(i+1)%loop.Length;
                        Triangle(loop[i],loop[j],rim[j],outer);
                        Triangle(loop[i],rim[j],rim[i],outer);
                        Triangle(rim[i],rim[j],pit+Vector3.forward*.023f,cut);
                    }
                    continue;
                }
                if(!showRough||face.Other<0)
                {
                    for(int j=1;j<loop.Length-1;j++)Triangle(loop[0],loop[j],loop[j+1],triangles);
                    continue;
                }
                // Only the internal surfaces get a small stable relief. The two
                // owners derive the same perturbation and share its perimeter.
                int a=Math.Min(id,face.Other),b=Math.Max(id,face.Other);
                Vector3 centre=face.Centre+cells[a].Faces.First(f=>f.Other==b).Normal*
                    (.009f*(NaturalWallLayout.StableNoise(a+17,b)-.5f));
                for(int j=0;j<loop.Length;j++)Triangle(centre,loop[j],loop[(j+1)%loop.Length],triangles);
            }
            var mesh=new Mesh{name="3D power cells",subMeshCount=2};mesh.SetVertices(positions);
            mesh.SetTriangles(outer,0);mesh.SetTriangles(cut,1);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
    }
}
