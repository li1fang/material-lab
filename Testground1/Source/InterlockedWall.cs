using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    // Each output solid belongs both to a shared prism and to a depth-dependent cell.
    internal sealed class InterlockedWall
    {
        internal readonly PowerWall.Cell[] Cells;
        internal readonly List<PowerWall.Bar> Bars=new();
        internal readonly List<(int shell,int core)> Owners=new();

        internal InterlockedWall(Vector3 size,int seed,bool volume=false)
        {
            var shell=new PowerWall(size,seed,WallCut.Shared);
            var slab=volume?null:new PowerWall(size,seed,WallCut.Spatial);
            var core=volume?VolumeCells(size,seed):slab.Cells;
            var cells=new List<PowerWall.Cell>();
            var ids=new Dictionary<(int,int),int>();
            int separator=core.Length;
            foreach(var a in shell.Cells)foreach(var b in core){
                // Fracture faces from the two partitions retain their original neighbor IDs.
                var faces=b.Faces.Select(f=>new PowerWall.Face{Other=f.Other,Normal=f.Normal,Loop=f.Loop}).ToList();
                foreach(var plane in a.Faces.Where(f=>f.Other>=0)){
                    faces=PowerWall.Clip(faces,plane.Normal,Vector3.Dot(plane.Normal,plane.Loop[0]),separator+plane.Other);
                    if(faces.Count<4)break;
                }
                if(faces.Count<4)continue;
                var c=new PowerWall.Cell{Id=cells.Count,Faces=faces.ToArray()};
                PowerWall.Measure(c);
                if(c.Volume<1e-9f)continue;
                ids.Add((a.Id,b.Id),c.Id);Owners.Add((a.Id,b.Id));cells.Add(c);
            }
            Cells=cells.ToArray();
            foreach(var c in Cells){
                var (a,b)=Owners[c.Id];
                foreach(var f in c.Faces.Where(f=>f.Other>=0)){
                    var peer=f.Other<separator?(a,f.Other):(f.Other-separator,b);
                    if(!ids.TryGetValue(peer,out int id))throw new InvalidOperationException("Unpaired fracture face");
                    f.Other=id;
                }
            }
            float expected=size.x*size.y*size.z;
            if(Mathf.Abs(Cells.Sum(c=>c.Volume)-expected)>expected*.001f)throw new InvalidOperationException("Fracture volume mismatch");
            if(volume)return; // The cube assigns its three-axis cage to the same fused interfaces.
            foreach(var c in Cells)foreach(var f in c.Faces.Where(f=>f.Other>c.Id)){
                var (a,b)=Owners[c.Id];var (nextA,nextB)=Owners[f.Other];
                bool acrossShell=a!=nextA;
                int left=acrossShell?a:b,right=acrossShell?nextA:nextB;
                foreach(var bar in (acrossShell?shell:slab).Bars){
                    if(bar.A!=Math.Min(left,right)||bar.B!=Math.Max(left,right))continue;
                    if(!c.Contains(bar.Seam)||!Cells[f.Other].Contains(bar.Seam))continue;
                    Vector3 Trim(PowerWall.Cell owner,Vector3 end){
                        var delta=end-bar.Seam;float extent=1;
                        foreach(var face in owner.Faces){
                            float slope=Vector3.Dot(face.Normal,delta);
                            if(slope>1e-6f)extent=Mathf.Min(extent,Vector3.Dot(face.Normal,face.Loop[0]-bar.Seam)/slope);
                        }
                        return bar.Seam+delta*Mathf.Clamp01(extent);
                    }
                    Bars.Add(new PowerWall.Bar{A=c.Id,B=f.Other,Seam=bar.Seam,Axis=bar.Axis,Row=bar.Row,
                        EndA=Trim(c,left<right?bar.EndA:bar.EndB),EndB=Trim(Cells[f.Other],left<right?bar.EndB:bar.EndA)});
                }
            }
        }

        // Bake the same cuts in metres so the prefab root can stay at unit scale.
        internal void FitDimensions(Vector3 source,Vector3 destination)
        {
            var scale=new Vector3(destination.x/source.x,destination.y/source.y,destination.z/source.z);
            var inverse=new Vector3(1/scale.x,1/scale.y,1/scale.z);
            foreach(var cell in Cells){
                foreach(var face in cell.Faces){
                    face.Loop=face.Loop.Select(point=>Vector3.Scale(point,scale)).ToArray();
                    face.Normal=Vector3.Scale(face.Normal,inverse).normalized;
                }
                PowerWall.Measure(cell);
            }
            foreach(var bar in Bars){
                bar.Seam=Vector3.Scale(bar.Seam,scale);
                bar.EndA=Vector3.Scale(bar.EndA,scale);
                bar.EndB=Vector3.Scale(bar.EndB,scale);
            }
        }

        internal static PowerWall.Cell[] MeteredCells(Vector3 size,float pitch,int seed)
            =>VolumeCells(size,seed,Vector3Int.Max(Vector3Int.one,Vector3Int.CeilToInt(size/pitch)));

        static PowerWall.Cell[] VolumeCells(Vector3 size,int seed,Vector3Int? meteredGrid=null)
        {
            var random=new System.Random(seed);
            var grid=meteredGrid??new Vector3Int(3,3,3);
            for(int attempt=0;attempt<12;attempt++){
                var sites=new List<(Vector3 position,float weight)>();
                float j()=>.48f*((float)random.NextDouble()-.5f);
                for(int z=0;z<grid.z;z++)
                for(int y=0;y<grid.y;y++)
                for(int x=0;x<grid.x;x++){
                    var sample=new Vector3((x+.5f+j())/grid.x-.5f,(y+.5f+j())/grid.y-.5f,(z+.5f+j())/grid.z-.5f);
                    sites.Add((Vector3.Scale(sample,size),j()*.05f));
                }
                var cells=new PowerWall.Cell[sites.Count];
                for(int i=0;i<sites.Count;i++){
                    var shape=PowerWall.Box(size);
                    var a=sites[i];
                    var neighbors=Enumerable.Range(0,sites.Count);
                    if(meteredGrid.HasValue)neighbors=neighbors.OrderBy(k=>(sites[k].position-a.position).sqrMagnitude);
                    foreach(int k in neighbors){
                        if(shape.Count==0)break;
                        if(i==k)continue;
                        var b=sites[k];
                        var delta=b.position-a.position;
                        float limit=(b.position.sqrMagnitude-a.position.sqrMagnitude+a.weight-b.weight)*.5f;
                        if(meteredGrid.HasValue&&shape.All(face=>face.Loop.All(point=>Vector3.Dot(point,delta)<=limit)))continue;
                        shape=PowerWall.Clip(shape,delta.normalized,limit/delta.magnitude,k);
                    }
                    if(shape.Count<4)break;
                    var cell=new PowerWall.Cell{Id=i,Faces=shape.ToArray()};
                    PowerWall.Measure(cell);cells[i]=cell;
                }
                if(cells.All(c=>c!=null&&c.Volume>0)&&PowerWall.PairFaces(cells))return cells;
            }
            throw new InvalidOperationException("No closed volumetric power partition");
        }
    }
}
