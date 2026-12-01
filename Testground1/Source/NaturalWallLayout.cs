using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    // A clipped Voronoi partition. Each edge owns its three-dimensional seam.
    internal sealed class NaturalWallLayout
    {
        internal const int Across=5,Through=4;
        internal sealed class Edge
        {
            internal int Id,A,B,First,Second=-1;
            internal Vector3[,] Surface;
            internal int Other(int owner)=>owner==First?Second:First;
        }
        internal sealed class Cell
        {
            internal int Id;
            internal Vector2 Centre;
            internal float Area;
            internal int[] Corners;
            internal Edge[] Edges;
        }

        internal readonly Vector2 Size;
        internal readonly float Thickness,MaxArea,MaxSpan;
        internal readonly Vector2[] Nodes;
        internal readonly Cell[] Cells;
        internal readonly Edge[] Edges;

        internal NaturalWallLayout(Vector2 size,float thickness,int seed,bool buildSeams=true)
        {
            Size=size;Thickness=thickness;
            MaxArea=size.x*size.y*.29f;
            MaxSpan=Mathf.Min(size.x,size.y)*.74f;
            var random=new System.Random(seed);
            float total=size.x*size.y;
            for(int attempt=0;attempt<96;attempt++)
            {
                var sites=new List<Vector2>();
                for(int j=0;j<900&&sites.Count<18;j++)
                {
                    var p=new Vector2(((float)random.NextDouble()-.5f)*size.x*.96f,((float)random.NextDouble()-.5f)*size.y*.96f);
                    if(sites.All(q=>Vector2.Distance(p,q)>.105f*Mathf.Min(size.x,size.y)))sites.Add(p);
                }
                if(sites.Count<18)continue;
                var polygons=sites.Select((p,i)=>ClipCell(sites,i)).ToArray();
                var areas=polygons.Select(Area).ToArray();
                if(areas.Min()<total*.013f||areas.Max()>total*.155f||areas.Max()/areas.Min()<3.15f||
                    polygons.Any(p=>Diameter(p)>MaxSpan*.93f)||Mathf.Abs(areas.Sum()-total)>total*.0003f)continue;
                Nodes=BuildAdjacency(polygons,out Cells,out Edges);
                if(Edges.Any(e=>e.Second<0&&!IsBoundary(Nodes[e.A],Nodes[e.B])))continue;
                if(buildSeams)foreach(var edge in Edges)edge.Surface=MakeSeam(edge,seed);
                return;
            }
            throw new InvalidOperationException("No valid seeded natural wall subdivision");
        }

        Vector2[] ClipCell(List<Vector2> sites,int id)
        {
            Vector2 p=sites[id],half=Size*.5f;
            var poly=new List<Vector2>{-half,new(half.x,-half.y),half,new(-half.x,half.y)};
            for(int j=0;j<sites.Count;j++)
            {
                if(j==id)continue;
                Vector2 normal=sites[j]-p,mid=(sites[j]+p)*.5f;
                var clipped=new List<Vector2>();
                for(int k=0;k<poly.Count;k++)
                {
                    Vector2 a=poly[k],b=poly[(k+1)%poly.Count];
                    float da=Vector2.Dot(a-mid,normal),db=Vector2.Dot(b-mid,normal);
                    if(da<=0)clipped.Add(a);
                    if((da<0&&db>0)||(da>0&&db<0))clipped.Add(Vector2.LerpUnclamped(a,b,da/(da-db)));
                }
                poly=clipped;
            }
            Vector2 Quantize(Vector2 q)=>new(Mathf.Round(q.x*1e5f)*1e-5f,Mathf.Round(q.y*1e5f)*1e-5f);
            return poly.Select(Quantize).Distinct().ToArray();
        }

        static Vector2[] BuildAdjacency(Vector2[][] polygons,out Cell[] cells,out Edge[] edges)
        {
            var nodes=new List<Vector2>();var byPoint=new Dictionary<Vector2,int>();
            var links=new List<Edge>();var byEdge=new Dictionary<(int,int),Edge>();
            cells=new Cell[polygons.Length];
            int Node(Vector2 p)
            {
                if(!byPoint.TryGetValue(p,out int id)){id=nodes.Count;nodes.Add(p);byPoint.Add(p,id);}
                return id;
            }
            for(int i=0;i<polygons.Length;i++)
            {
                var polygon=polygons[i];var corners=polygon.Select(Node).ToArray();var ring=new Edge[corners.Length];
                for(int k=0;k<corners.Length;k++)
                {
                    int a=corners[k],b=corners[(k+1)%corners.Length];var pair=(Math.Min(a,b),Math.Max(a,b));
                    if(!byEdge.TryGetValue(pair,out var edge))
                    {
                        edge=new Edge{Id=links.Count,A=pair.Item1,B=pair.Item2,First=i};links.Add(edge);byEdge.Add(pair,edge);
                    }
                    else edge.Second=i;
                    ring[k]=edge;
                }
                cells[i]=new Cell{Id=i,Centre=polygon.Aggregate(Vector2.zero,(a,b)=>a+b)/polygon.Length,
                    Area=Area(polygon),Corners=corners,Edges=ring};
            }
            edges=links.ToArray();return nodes.ToArray();
        }

        bool IsBoundary(Vector2 a,Vector2 b)=>
            (Mathf.Abs(a.x-b.x)<.00002f&&Mathf.Abs(Mathf.Abs(a.x)-Size.x*.5f)<.00002f)||
            (Mathf.Abs(a.y-b.y)<.00002f&&Mathf.Abs(Mathf.Abs(a.y)-Size.y*.5f)<.00002f);

        Vector3[,] MakeSeam(Edge edge,int seed)
        {
            var grid=new Vector3[Through+1,Across+1];
            Vector2 a=Nodes[edge.A],b=Nodes[edge.B],dir=b-a;
            var cross=new Vector2(-dir.y,dir.x).normalized;
            float phase=StableNoise(seed,edge.Id)*Mathf.PI*2;
            for(int z=0;z<=Through;z++)for(int j=0;j<=Across;j++)
            {
                float u=(float)j/Across,depth=(float)z/Through;
                Vector2 p=j==0?a:j==Across?b:Vector2.LerpUnclamped(a,b,u);
                if(edge.Second>=0)
                {
                    Vector2 shift=Warp(p,depth);
                    float wave=Mathf.Sin(u*Mathf.PI)*Mathf.Sin(7.2f*u+3.1f*depth+phase);
                    p+=shift+cross*(wave*Mathf.Min(.016f,dir.magnitude*.040f));
                }
                grid[z,j]=new Vector3(p.x,p.y,Thickness*(depth-.5f));
            }
            return grid;
        }

        Vector2 Warp(Vector2 p,float depth)
        {
            if(IsBoundary(p,p))return Vector2.zero;
            float x=p.x/Size.x+.5f,y=p.y/Size.y+.5f;
            float falloff=Mathf.Max(0,Mathf.Sin(x*Mathf.PI)*Mathf.Sin(y*Mathf.PI));
            return falloff*(depth-.5f)*new Vector2(.094f*Mathf.Sin(y*3f+.46f),.061f*Mathf.Cos(x*4f-.8f));
        }

        internal static float StableNoise(int seed,int id)
        {
            uint n=unchecked((uint)seed*747796405u+(uint)id*2891336453u);
            n^=n>>16;n*=2246822519u;n^=n>>13;
            return (n&65535u)/65535f;
        }

        internal int Pick(Vector2 point)
        {
            foreach(var cell in Cells)
            {
                bool contained=false;
                for(int i=0;i<cell.Corners.Length;i++)
                {
                    var edge=cell.Edges[i];var ring=edge.Surface;
                    for(int j=0;j<Across;j++)
                    {
                        Vector3 a=ring[0,j],b=ring[0,j+1];
                        if((a.y>point.y)!=(b.y>point.y)&&point.x<a.x+(b.x-a.x)*(point.y-a.y)/(b.y-a.y))contained=!contained;
                    }
                }
                if(contained)return cell.Id;
            }
            return Cells.OrderBy(c=>(c.Centre-point).sqrMagnitude).First().Id;
        }

        internal IEnumerable<int> Neighbors(int id)=>Cells[id].Edges.Select(e=>e.Other(id)).Where(other=>other>=0);

        internal bool Fits(IEnumerable<int> cluster)
        {
            var parts=cluster.Select(id=>Cells[id]).ToArray();
            return parts.Sum(c=>c.Area)<=MaxArea&&Diameter(parts.SelectMany(c=>c.Corners).Distinct().Select(id=>Nodes[id]).ToArray())<=MaxSpan;
        }

        internal static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;

        internal static float Area(Vector2[] polygon)
        {
            float twice=0;
            for(int i=0;i<polygon.Length;i++)twice+=Cross(polygon[i],polygon[(i+1)%polygon.Length]);
            return twice*.5f;
        }

        internal static float Diameter(Vector2[] polygon)
        {
            float d=0;
            for(int i=0;i<polygon.Length;i++)for(int j=i+1;j<polygon.Length;j++)d=Mathf.Max(d,(polygon[i]-polygon[j]).sqrMagnitude);
            return Mathf.Sqrt(d);
        }
    }
}
