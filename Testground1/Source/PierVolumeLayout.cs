using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed class PierVolumeLayout
    {
        internal const int Foundation=-5;
        internal readonly Vector3 Size;
        internal readonly PowerWall.Cell[] Cells;
        internal readonly Seam[] Seams;
        internal readonly SteelLink[] Steel;
        internal readonly Vector3[][] SteelPaths;

        internal sealed class Seam
        {
            internal int A,B;
            internal Vector3 At;
            internal float Strength;
        }

        internal sealed class SteelLink
        {
            internal int A,B,Path;
            internal Vector3 At;
            internal bool Hoop=>Path>=4;
        }

        internal PierVolumeLayout(float width,float height,bool round,int seed)
        {
            Size=new Vector3(width,height,width);
            var random=new System.Random(seed);
            int courses=Mathf.CeilToInt(height/.30f);
            float spacing=height/courses;
            for(int attempt=0;attempt<16;attempt++)
            {
                var sites=new List<Vector3>();
                for(int row=0;row<courses;row++)
                {
                    float y=-height/2+(row+.5f)*spacing;
                    float J(float scale)=>((float)random.NextDouble()-.5f)*scale;
                    sites.Add(new Vector3(J(width*.16f),y+J(spacing*.44f),J(width*.16f)));
                    for(int i=0;i<4;i++)
                    {
                        float x=i%2==0?-1:1,z=i<2?-1:1;
                        sites.Add(new Vector3(width*(x*.267f+J(.13f)),y+J(spacing*.65f),width*(z*.267f+J(.13f))));
                    }
                }
                var cells=new PowerWall.Cell[sites.Count];
                for(int i=0;i<cells.Length;i++)
                {
                    var shape=Domain(Size,round);
                    for(int j=0;j<sites.Count&&shape.Count>0;j++)
                    {
                        if(j==i)continue;
                        Vector3 n=(sites[j]-sites[i]).normalized;
                        shape=PowerWall.Clip(shape,n,Vector3.Dot(n,(sites[j]+sites[i])*.5f),j);
                    }
                    var c=new PowerWall.Cell{Id=i,Faces=shape.ToArray()};
                    if(shape.Count<4)break;
                    PowerWall.Measure(c);cells[i]=c;
                }
                float area=round?20*Mathf.Sin(Mathf.PI/10)*width*width/8:width*width;
                if(cells.Any(c=>c==null||c.Volume<width*width*spacing*.008f)||
                    Mathf.Abs(cells.Sum(c=>c.Volume)-area*height)>area*height*.0014f||!PowerWall.PairFaces(cells))continue;
                Cells=cells;break;
            }
            if(Cells==null)throw new InvalidOperationException("No closed column power partition");
            var paths=new List<Vector3[]>();
            foreach(var p in CageRing(width,round,4,.63f))
                paths.Add(new[]{new Vector3(p.x,-height*.496f,p.y),new Vector3(p.x,height*.497f,p.y)});
            for(int i=1;i<courses;i++)
            {
                float y=-height*.5f+spacing*(i-.18f);
                var ring=CageRing(width,round,12,.70f);
                paths.Add(ring.Append(ring[0]).Select(p=>new Vector3(p.x,y,p.y)).ToArray());
            }
            SteelPaths=paths.ToArray();
            var seams=new List<Seam>();var links=new List<SteelLink>();
            foreach(var cell in Cells)
            foreach(var face in cell.Faces.Where(f=>f.Other>cell.Id))
            {
                float area=0;
                for(int i=1;i<face.Loop.Length-1;i++)area+=Vector3.Cross(face.Loop[i]-face.Loop[0],face.Loop[i+1]-face.Loop[0]).magnitude*.5f;
                seams.Add(new Seam{A=cell.Id,B=face.Other,At=face.Centre,
                    Strength=.66f+Mathf.Clamp(area/(width*width)*1.44f,0,.58f)});
                for(int path=0;path<SteelPaths.Length;path++)
                {
                    var points=SteelPaths[path];
                    for(int k=0;k<points.Length-1;k++)
                    {
                        Vector3 from=points[k],delta=points[k+1]-from;
                        float d=Vector3.Dot(face.Normal,delta);
                        if(Mathf.Abs(d)<.00002f)continue;
                        float t=Vector3.Dot(face.Normal,face.Loop[0]-from)/d;
                        if(t<0||t>=1)continue;
                        Vector3 p=from+delta*t;
                        if(cell.Contains(p)&&Cells[face.Other].Contains(p))links.Add(new SteelLink{A=cell.Id,B=face.Other,At=p,Path=path});
                    }
                }
            }
            Seams=seams.ToArray();Steel=links.ToArray();
        }

        static Vector2[] CageRing(float width,bool round,int segments,float ratio)
        {
            float r=width*ratio*.5f;
            if(!round)return new[]{new Vector2(-r,-r),new Vector2(r,-r),new Vector2(r,r),new Vector2(-r,r)};
            return Enumerable.Range(0,segments).Select(i=>{
                float a=(i+.50f)*2*Mathf.PI/segments;
                return new Vector2(r*Mathf.Cos(a),r*Mathf.Sin(a));
            }).ToArray();
        }

        static List<PowerWall.Face> Domain(Vector3 size,bool round)
        {
            if(!round)return PowerWall.Box(size);
            var ring=CageRing(size.x,true,20,1);
            float h=size.y*.5f;
            Vector3 At(int i,float y)=>new(ring[i].x,y,ring[i].y);
            var faces=new List<PowerWall.Face>{
                new(){Other=Foundation,Normal=Vector3.down,Loop=Enumerable.Range(0,ring.Length).Select(i=>At(i,-h)).ToArray()},
                new(){Other=-6,Normal=Vector3.up,Loop=Enumerable.Range(0,ring.Length).Reverse().Select(i=>At(i,h)).ToArray()}
            };
            for(int i=0;i<ring.Length;i++)
            {
                int j=(i+1)%ring.Length;Vector2 edge=ring[j]-ring[i];
                faces.Add(new PowerWall.Face{Other=-10-i,Normal=new Vector3(edge.y,0,-edge.x).normalized,
                    Loop=new[]{At(i,-h),At(i,h),At(j,h),At(j,-h)}});
            }
            return faces;
        }

        internal int Pick(Vector3 point)
        {
            foreach(var cell in Cells)if(cell.Contains(point,.006f))return cell.Id;
            return Cells.OrderBy(c=>(c.Centre-point).sqrMagnitude).First().Id;
        }
    }
}
