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
            // Damage comes from the convex panel. This clips and carries only the paint in its footprint.
            float TransferTankPaint(Cell panel,PowerWall.Cell cut,Vector3 normal,Transform falling,bool project=false)
            {
                var outward=panel.root.TransformDirection(normal);
                var entry=(project?panel.paintEnvelope:cut).Faces.Where(f=>f.Other!=InteriorFace&&Vector3.Dot(f.Normal,normal)>.97f)
                    .OrderByDescending(f=>Vector3.Dot(f.Centre,normal)).FirstOrDefault();
                if(entry==null)return 0;
                var outline=project?ProjectChipOutline(cut,entry):entry.Loop;
                if(outline.Length<3)return 0;
                var loop=outline.Select(panel.root.TransformPoint).ToArray();
                var centre=loop.Aggregate(Vector3.zero,(sum,p)=>sum+p)/loop.Length;
                var bounds=new Bounds(centre,Vector3.zero);
                const float outerOffset=.62f,innerOffset=.63f;
                var planes=new List<Plane>{new(outward,centre+outward*outerOffset),new(-outward,centre-outward*innerOffset)};
                for(int i=0;i<loop.Length;i++){
                    var a=loop[i];var b=loop[(i+1)%loop.Length];
                    var side=new Plane(Vector3.Cross(b-a,outward).normalized,a);
                    if(side.GetDistanceToPoint(centre)>0)side.Flip();
                    planes.Add(side);
                    bounds.Encapsulate(a+outward*outerOffset);bounds.Encapsulate(a-outward*innerOffset);
                }
                float total=0;
                foreach(var paint in tankArt){
                    if(!paint.enabled||!bounds.Intersects(paint.bounds))continue;
                    var name=paint.name;
                    bool rollingGear=name.Contains(" shoe ")||name.Contains(" wheel ")||name.Contains(" axle carrier ");
                    if(panel.rollingGear!=rollingGear)continue;
                    var filter=paint.GetComponent<MeshFilter>();
                    var original=filter.sharedMesh;
                    var buffer=new PanelPaintMesh(original,paint.transform);
                    float area=buffer.Split(bounds,planes);
                    if(area<=0)continue;
                    total+=area;
                    var carried=new GameObject("石膏碎块·原表面").transform;
                    carried.SetPositionAndRotation(paint.transform.position,paint.transform.rotation);
                    carried.localScale=paint.transform.lossyScale;
                    carried.SetParent(falling,true);
                    carried.gameObject.AddComponent<MeshFilter>().sharedMesh=buffer.Build(buffer.Fallen);
                    carried.gameObject.AddComponent<MeshRenderer>().sharedMaterials=paint.sharedMaterials;
                    filter.sharedMesh=buffer.Build(buffer.Stays);
                    rebuiltTankArt.Add(filter.sharedMesh);
                    if(rebuiltTankArt.Remove(original))UnityEngine.Object.Destroy(original);
                    paint.enabled=buffer.Stays.Any(slot=>slot.Count>0);
                }
                return total;
            }

            // A repeat may start on an inner cut face. Project its actual removed volume
            // onto the same outer panel used for the intact painted surface.
            static Vector3[] ProjectChipOutline(PowerWall.Cell cut,PowerWall.Face face)
            {
                var origin=face.Loop[0];
                var u=(face.Loop[1]-origin).normalized;
                var v=Vector3.Cross(face.Normal,u);
                var points=cut.Points.Select(point=>new Vector2(Vector3.Dot(point-origin,u),Vector3.Dot(point-origin,v)))
                    .Distinct().OrderBy(p=>p.x).ThenBy(p=>p.y).ToArray();
                if(points.Length<3)return System.Array.Empty<Vector3>();
                List<Vector2> Chain(IEnumerable<Vector2> source){
                    var result=new List<Vector2>();
                    foreach(var point in source){
                        while(result.Count>=2){
                            var a=result[^1]-result[^2];var b=point-result[^1];
                            if(a.x*b.y-a.y*b.x>1e-8f)break;
                            result.RemoveAt(result.Count-1);
                        }
                        result.Add(point);
                    }
                    result.RemoveAt(result.Count-1);
                    return result;
                }
                return Chain(points).Concat(Chain(points.Reverse())).Select(p=>origin+u*p.x+v*p.y).ToArray();
            }

            sealed class PanelPaintMesh
            {
                readonly Mesh source;
                readonly List<Vector3> points,normals,world;
                readonly List<Vector4>[] uv;
                readonly List<Color> colors;
                public readonly List<int>[] Stays,Fallen;
                public PanelPaintMesh(Mesh source,Transform pose){
                    this.source=source;
                    points=source.vertices.ToList();normals=source.normals.ToList();colors=source.colors.ToList();
                    world=points.Select(pose.TransformPoint).ToList();
                    uv=Enumerable.Range(0,5).Select(channel=>{
                        var list=new List<Vector4>();source.GetUVs(channel,list);return list;
                    }).ToArray();
                    Stays=Enumerable.Range(0,source.subMeshCount).Select(_=>new List<int>()).ToArray();
                    Fallen=Enumerable.Range(0,source.subMeshCount).Select(_=>new List<int>()).ToArray();
                }
                int Interpolate(int a,int b,float t){
                    int next=points.Count;
                    points.Add(Vector3.LerpUnclamped(points[a],points[b],t));
                    world.Add(Vector3.LerpUnclamped(world[a],world[b],t));
                    if(normals.Count>0)normals.Add(Vector3.LerpUnclamped(normals[a],normals[b],t).normalized);
                    if(colors.Count>0)colors.Add(Color.LerpUnclamped(colors[a],colors[b],t));
                    foreach(var stream in uv)if(stream.Count>0)stream.Add(Vector4.LerpUnclamped(stream[a],stream[b],t));
                    return next;
                }
                static void Fan(List<int> polygon,List<int> result){
                    for(int i=1;i+1<polygon.Count;i++){
                        result.Add(polygon[0]);result.Add(polygon[i]);result.Add(polygon[i+1]);
                    }
                }
                public float Split(Bounds footprint,List<Plane> planes){
                    float area=0;
                    for(int slot=0;slot<source.subMeshCount;slot++){
                        var idx=source.GetTriangles(slot);
                        for(int i=0;i<idx.Length;i+=3){
                            var box=new Bounds(world[idx[i]],Vector3.zero);
                            box.Encapsulate(world[idx[i+1]]);box.Encapsulate(world[idx[i+2]]);
                            if(!footprint.Intersects(box)){
                                Stays[slot].Add(idx[i]);Stays[slot].Add(idx[i+1]);Stays[slot].Add(idx[i+2]);continue;
                            }
                            var overlap=new List<int>{idx[i],idx[i+1],idx[i+2]};
                            var retained=new List<int>();
                            foreach(var plane in planes){
                                if(overlap.Count<3)break;
                                var inside=new List<int>();var outside=new List<int>();
                                for(int k=0;k<overlap.Count;k++){
                                    int a=overlap[k],b=overlap[(k+1)%overlap.Count];
                                    float da=plane.GetDistanceToPoint(world[a]),db=plane.GetDistanceToPoint(world[b]);
                                    if(da<=0)inside.Add(a);else outside.Add(a);
                                    if((da<=0)==(db<=0))continue;
                                    int edge=Interpolate(a,b,da/(da-db));inside.Add(edge);outside.Add(edge);
                                }
                                Fan(outside,retained);overlap=inside;
                            }
                            if(overlap.Count<3){
                                Stays[slot].Add(idx[i]);Stays[slot].Add(idx[i+1]);Stays[slot].Add(idx[i+2]);continue;
                            }
                            for(int k=1;k+1<overlap.Count;k++)area+=Vector3.Cross(world[overlap[k]]-world[overlap[0]],world[overlap[k+1]]-world[overlap[0]]).magnitude*.5f;
                            Fan(overlap,Fallen[slot]);Stays[slot].AddRange(retained);
                        }
                    }
                    return area;
                }
                public Mesh Build(List<int>[] slots){
                    var vertices=new List<int>();var map=new Dictionary<int,int>();
                    var compact=new List<int>[slots.Length];
                    for(int i=0;i<slots.Length;i++){
                        compact[i]=new List<int>(slots[i].Count);
                        foreach(int index in slots[i]){
                            if(!map.TryGetValue(index,out int next)){next=vertices.Count;map.Add(index,next);vertices.Add(index);}
                            compact[i].Add(next);
                        }
                    }
                    var mesh=new Mesh{name="石膏 T-34 原表面",subMeshCount=slots.Length,
                        indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                    mesh.SetVertices(vertices.Select(i=>points[i]).ToList());
                    if(normals.Count>0)mesh.SetNormals(vertices.Select(i=>normals[i]).ToList());
                    if(colors.Count>0)mesh.SetColors(vertices.Select(i=>colors[i]).ToList());
                    for(int k=0;k<uv.Length;k++)if(uv[k].Count>0)mesh.SetUVs(k,vertices.Select(i=>uv[k][i]).ToList());
                    for(int i=0;i<compact.Length;i++)mesh.SetTriangles(compact[i],i,false);
                    if(normals.Count==0)mesh.RecalculateNormals();
                    mesh.RecalculateBounds();return mesh;
                }
            }
        }
    }
}
