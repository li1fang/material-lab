using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed partial class PlasterVolume
        {
            const int OuterFace=-1, InteriorFace=-10;
            internal static readonly bool LegacyGeometry=System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"--plaster-geometry-control")>=0;
            struct SurfaceHit { public int face,triangle; public Vector3 normal; }
            sealed class Crater
            {
                public Cell cell;
                public Vector3 entry,direction;
                public float radius;
            }
            readonly List<Crater> craters=new();
            readonly List<FallingChip> chips=new();
            public readonly List<CutReading> Cuts=new();
            public sealed class CutReading {
                public string piece;
                public float removedM3,remainingM3,conservationErrorM3,elapsedMs,splitMs,meshMs;
                public float[] point,normal;
                public int force, landedTick=-1;
                public float peakFlip,landingSpeed,releaseSpeed,thicknessM,settledTravelM;
                public int frontCorners;
                public bool rim,rectangular;
                public int shot;
            }
            sealed class FallingChip {
                public Transform shape;
                public Vector3[] points;
                public Vector3 speed,axis,origin;
                public CutReading reading;
                public Quaternion startRotation;
                public float settledSeconds,spin,rollingSeconds;
                public bool done,rollOnSupportLoss;
            }
            static PowerWall.Cell Convex(Vector3[] points){
                var bounds=new Bounds(points[0],Vector3.zero);
                foreach(var p in points)bounds.Encapsulate(p);
                var faces=PowerWall.Box(bounds.size+Vector3.one*.002f);
                foreach(var f in faces)for(int i=0;i<f.Loop.Length;i++)f.Loop[i]+=bounds.center;
                var planes=new List<(Vector3 normal,float depth)>();
                for(int i=0;i<points.Length;i++)for(int j=i+1;j<points.Length;j++)for(int k=j+1;k<points.Length;k++){
                    var n=Vector3.Cross(points[j]-points[i],points[k]-points[i]).normalized;
                    if(n==Vector3.zero)continue;
                    float d=Vector3.Dot(n,points[i]);
                    if(points.Any(v=>Vector3.Dot(n,v)>d+.00002f)){
                        if(points.Any(v=>Vector3.Dot(n,v)<d-.00002f))continue;
                        n=-n;d=-d;
                    }
                    if(planes.Any(p=>Vector3.Dot(n,p.normal)>.99999f&&Mathf.Abs(d-p.depth)<.00002f))continue;
                    planes.Add((n,d));faces=PowerWall.Clip(faces,n,d,OuterFace);
                }
                var solid=new PowerWall.Cell{Faces=faces.ToArray()};
                PowerWall.Measure(solid);return solid;
            }
            public sealed class PaintTriangle {
                public Vector3 a,b,c;
                public readonly Vector4[][] uv=new Vector4[5][];
                public Color[] colors;
                public (float u,float v) Coordinates(Vector3 point){
                    var x=b-a;var y=c-a;var z=point-a;
                    float xx=Vector3.Dot(x,x),yy=Vector3.Dot(y,y),xy=Vector3.Dot(x,y),xz=Vector3.Dot(x,z),yz=Vector3.Dot(y,z);
                    float den=xx*yy-xy*xy;
                    return den<=1e-12f?(0,0):((yy*xz-xy*yz)/den,(xx*yz-xy*xz)/den);
                }
            }
            static Mesh SolidMesh(IEnumerable<PowerWall.Cell> solids,Vector3 origin,PaintTriangle paint=null){
                var v=new List<Vector3>();
                var exterior=new List<int>();var cut=new List<int>();
                var uv=Enumerable.Range(0,5).Select(_=>new List<Vector4>()).ToArray();
                var colors=new List<Color>();
                var all=solids.Select(s=>(solid:s,bounds:CellBounds(s))).ToArray();
                foreach(var (solid,_) in all)foreach(var f in solid.Faces){
                    var centre=f.Centre;
                    if(f.Other==InteriorFace){
                        var probe=centre+f.Normal*.00012f;
                        if(all.Any(p=>p.solid!=solid&&p.bounds.Contains(probe)&&p.solid.Contains(probe,0)))continue;
                    }
                    var tris=f.Other==InteriorFace?cut:exterior;
                    int start=v.Count;
                    foreach(var p in f.Loop){
                        v.Add(p-origin);
                        if(paint==null)continue;
                        var (u,w)=paint.Coordinates(p);
                        for(int i=0;i<uv.Length;i++)if(paint.uv[i]!=null){
                            var tex=paint.uv[i];uv[i].Add(tex[0]*(1-u-w)+tex[1]*u+tex[2]*w);
                        }
                        if(paint.colors!=null)colors.Add(paint.colors[0]*(1-u-w)+paint.colors[1]*u+paint.colors[2]*w);
                    }
                    for(int i=1;i+1<f.Loop.Length;i++)tris.AddRange(new[]{start,start+i,start+i+1});
                }
                var mesh=new Mesh{name="石膏体积断面",subMeshCount=2};
                mesh.SetVertices(v);mesh.SetTriangles(exterior,0);mesh.SetTriangles(cut,1);
                for(int i=0;i<uv.Length;i++)if(uv[i].Count>0)mesh.SetUVs(i,uv[i]);
                if(colors.Count>0)mesh.SetColors(colors);
                mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
            }

            static Bounds CellBounds(PowerWall.Cell solid)
            {
                var b=new Bounds(solid.Points[0],Vector3.zero);
                foreach(var p in solid.Points)b.Encapsulate(p);
                return b;
            }
            PaintTriangle ExtractTriangle(Cell cell,SurfaceHit hit,Vector3 normal,out Cell patch){
                var face=cell.faces[hit.face];var render=face.renderer;
                var mf=render.GetComponent<MeshFilter>();var original=mf.sharedMesh;
                int remaining=hit.triangle,slot=0;
                for(;slot<original.subMeshCount;slot++){
                    int size=(int)original.GetIndexCount(slot);
                    if(remaining<size)break;
                    remaining-=size;
                }
                if(slot==original.subMeshCount){patch=null;return null;}
                var indices=original.GetTriangles(slot).ToList();
                var ids=indices.Skip(remaining).Take(3).ToArray();
                var world=ids.Select(i=>render.transform.TransformPoint(face.vertices[i])).ToArray();
                var at=(world[0]+world[1]+world[2])/3;
                // The source exterior triangles keep their material and UVs after a local cut.
                patch=NewCell(cell.root.name+"/局部体积",at,false,cell);
                patch.skin=render.sharedMaterials[slot];patch.cut=cell.cut;
                var local=world.Select(p=>p-at).ToArray();
                var inner=local.Select(p=>p-normal*.16f).ToArray();
                patch.solids=new(){Convex(local.Concat(inner).ToArray())};
                foreach(var f in patch.solids[0].Faces)if(Vector3.Dot(f.Normal,normal)<.999f)f.Other=InteriorFace;
                var paint=new PaintTriangle{a=local[0],b=local[1],c=local[2]};
                for(int i=0;i<5;i++){
                    var data=new List<Vector4>();original.GetUVs(i,data);
                    if(data.Count==original.vertexCount)paint.uv[i]=ids.Select(id=>data[id]).ToArray();
                }
                var colors=original.colors;
                if(colors.Length==original.vertexCount)paint.colors=ids.Select(id=>colors[id]).ToArray();
                patch.paint=paint;
                if(!ownedMeshes.Contains(original)){
                    original=UnityEngine.Object.Instantiate(original);ownedMeshes.Add(original);
                }
                indices.RemoveRange(remaining,3);
                original.SetTriangles(indices,slot,false);
                mf.sharedMesh=original;
                cell.faces[hit.face]=(render,face.vertices,original.triangles);
                return paint;
            }
            readonly HashSet<Mesh> ownedMeshes=new();
            Transform ReleaseChip(Cell cell,PowerWall.Cell chip,Vector3 normal,int force,CutReading reading)
                =>ReleaseChip(cell,new[]{chip},chip.Centre,normal,force,reading);

            Transform ReleaseChip(Cell cell,IReadOnlyList<PowerWall.Cell> solids,Vector3 centre,Vector3 normal,int force,CutReading reading,bool rollOnSupportLoss=false){
                var go=new GameObject("落地石膏");
                var t=go.transform;t.SetParent(parent,false);
                t.SetPositionAndRotation(cell.root.TransformPoint(centre),cell.root.rotation);
                var mesh=SolidMesh(solids,centre,cell.paint);
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials=new[]{cell.skin,cell.cut};
                var tangent=Vector3.Cross(normal,Mathf.Abs(normal.y)>.85f?Vector3.right:Vector3.up).normalized;
                float heavy=Mathf.InverseLerp(4,21,force);
                var velocity=normal*(.36f+.027f*force+.65f*heavy)+Vector3.up*(.24f+.31f*heavy);
                if(rollOnSupportLoss)velocity=normal*1.33f;
                reading.releaseSpeed=velocity.magnitude;
                chips.Add(new FallingChip{shape=t,points=solids.SelectMany(chip=>chip.Points).Select(p=>p-centre).ToArray(),reading=reading,startRotation=t.rotation,
                    speed=velocity,axis=rollOnSupportLoss?-tangent:tangent,spin=rollOnSupportLoss?255:390+220*heavy,
                    origin=t.position,rollOnSupportLoss=rollOnSupportLoss});
                return t;
            }
            public void AnimateChips(float dt,int tick,System.Action<CutReading,Vector3> landed){
                for(int i=chips.Count-1;i>=0;i--){
                    var chip=chips[i];
                    if(chip.done){
                        chip.settledSeconds+=dt;
                        if(chip.settledSeconds<6)continue;
                        foreach(var mesh in chip.shape.GetComponentsInChildren<MeshFilter>())UnityEngine.Object.Destroy(mesh.sharedMesh);
                        UnityEngine.Object.Destroy(chip.shape.gameObject);
                        chips.RemoveAt(i);continue;
                    }
                    var t=chip.shape;
                    Vector3 Low()=>chip.points.Select(t.TransformPoint).OrderBy(p=>p.y).First();
                    var before=Low();
                    chip.speed+=Physics.gravity*dt;t.position+=chip.speed*dt;
                    t.Rotate(chip.axis,chip.spin*dt,Space.World);
                    chip.reading.peakFlip=Mathf.Max(chip.reading.peakFlip,Quaternion.Angle(chip.startRotation,t.rotation));
                    var after=Low();
                    if(!Physics.Raycast(after+Vector3.up*Mathf.Max(.025f,before.y-after.y+.018f),
                        Vector3.down, out var hit, Mathf.Max(.025f,before.y-after.y+.018f),~(1<<2),QueryTriggerInteraction.Ignore) ||
                        (hit.collider.name!="三门小院地面"&&hit.collider.name!="地面"))continue;
                    t.position+=Vector3.up*(hit.point.y-after.y+.002f);
                    if(chip.rollOnSupportLoss&&chip.rollingSeconds<.53f){
                        if(chip.rollingSeconds==0)chip.reading.landingSpeed=Mathf.Max(0,-Vector3.Dot(chip.speed,hit.normal));
                        chip.rollingSeconds+=dt;
                        chip.speed=Vector3.ProjectOnPlane(chip.speed,hit.normal)*Mathf.Exp(-2.65f*dt);
                        chip.spin*=Mathf.Exp(-2.1f*dt);
                        continue;
                    }
                    chip.done=true;chip.reading.landedTick=tick;
                    if(!chip.rollOnSupportLoss)chip.reading.landingSpeed=Mathf.Max(0,-Vector3.Dot(chip.speed,hit.normal));
                    chip.reading.settledTravelM=Vector3.ProjectOnPlane(t.position-chip.origin,Vector3.up).magnitude;
                    landed(chip.reading,hit.point);
                }
            }
            void CutSolidStrike(Cell c,SurfaceHit face,Ray ray,Vector3 point,int force,int shot,bool rimFracture,
                System.Action<CutReading,Vector3,Vector3> emit){
                    int seed=17+primaryCuts;
                    var crater=rimFracture?FindCrater(ray,point):null;
                    int first=Cuts.Count;
                    Cut(c,face,point,force,seed,shot,false,emit);
                    // One cutter is shared across an adjacent sector edge at the same world-space point.
                    if(cutsAcrossNeighbors){
                        float reach=.085f+.0036f*force;
                        foreach(var near in cells){
                            if(near==c||near.free||near.inner!=c.inner||near.solids==null)continue;
                            if(near.faces.Any(f=>f.renderer.bounds.SqrDistance(point)<reach*reach))
                                Cut(near,face,point,force,seed,shot,false,emit);
                        }
                    }
                    if(!rimFracture||Cuts.Count==first)return;
                    if(crater==null){
                        if(craters.Count==48)craters.RemoveAt(0);
                        craters.Add(new Crater{cell=c,entry=c.root.InverseTransformPoint(point),
                            direction=c.root.InverseTransformDirection(ray.direction),radius=.10f+.004f*force});
                    }else{
                        foreach(var (cell,surface,edge) in FindRim(crater,point,seed))
                            Cut(cell,surface,edge,force,seed+19,shot,true,emit);
                    }
            }
            int strikes,primaryCuts;
            Crater FindCrater(Ray ray,Vector3 point){
                for(int i=craters.Count-1;i>=0;i--){
                    var pit=craters[i];
                    if(pit.cell.free)continue;
                    var direction=pit.cell.root.TransformDirection(pit.direction);
                    var delta=point-pit.cell.root.TransformPoint(pit.entry);
                    float depth=Vector3.Dot(direction,delta);
                    if(Vector3.Dot(direction,ray.direction)>.86f&&depth>.025f&&depth<.42f&&
                        (delta-direction*depth).sqrMagnitude<.065f*.065f)return pit;
                }
                return null;
            }
            List<(Cell cell,SurfaceHit hit,Vector3 point)> FindRim(Crater pit,Vector3 current,int seed){
                var entry=pit.cell.root.TransformPoint(pit.entry);
                var axis=pit.cell.root.TransformDirection(pit.direction);
                var u=Vector3.Cross(axis,Mathf.Abs(axis.y)<.85f?Vector3.up:Vector3.right).normalized;
                var v=Vector3.Cross(axis,u);
                float reach=pit.radius*1.9f;
                float slope=Vector3.Dot(current-entry,axis);
                var near=cells.Where(c=>!c.free&&c.faces.Any(f=>f.renderer.bounds.SqrDistance(entry)<reach*reach)).ToArray();
                var edges=new List<(Cell,SurfaceHit,Vector3)>();
                // Trace from inside the hole out to intact material. Only a shoulder on
                // the current mesh can shed another chip; the old cut point alone cannot.
                for(int side=0;side<6&&edges.Count<2;side++){
                    float angle=seed*.39f+side*2.4f;
                    var across=u*Mathf.Cos(angle)+v*Mathf.Sin(angle);
                    float lower=0,upper=reach;
                    bool Probe(float offset,out Cell cell,out SurfaceHit hit,out Vector3 point){
                        var ray=new Ray(entry-axis*.10f+across*offset,axis);
                        float distance=.10f+Mathf.Min(.040f,slope-.020f);
                        cell=null;
                        Query(ray,ref distance,ref cell,out hit,near);
                        point=ray.GetPoint(distance);
                        return cell!=null;
                    }
                    if(!Probe(upper,out var edgeCell,out var edgeHit,out var edgePoint))continue;
                    for(int step=0;step<4;step++){
                        float middle=(lower+upper)*.5f;
                        if(Probe(middle,out var cell,out var hit,out var point)){
                            upper=middle;edgeCell=cell;edgeHit=hit;edgePoint=point;
                        }else lower=middle;
                    }
                    if(upper<.026f||edgeCell.solids==null||Vector3.Dot(edgeHit.normal,-axis)<.38f||
                        edges.Any(edge=>(edge.Item3-edgePoint).sqrMagnitude<.085f*.085f))continue;
                    edges.Add((edgeCell,edgeHit,edgePoint));
                }
                return edges;
            }
            void Cut(Cell c,SurfaceHit hit,Vector3 point,int force,int seed,int shot,bool rim,System.Action<CutReading,Vector3,Vector3> emit){
                long start=System.Diagnostics.Stopwatch.GetTimestamp();
                if(c.solids==null)ExtractTriangle(c,hit,hit.normal,out c);
                if(c==null)return;
                float radius=rim?.045f+.0023f*force:.071f+.0036f*force;
                float depth=rim?.031f+.0019f*force:.052f+.0042f*force;
                var local=c.root.InverseTransformPoint(point);
                var normal=c.root.InverseTransformDirection(hit.normal);
                long splitStart=System.Diagnostics.Stopwatch.GetTimestamp();
                SplitPanel(c,local,normal,seed,radius,depth,out var keep,out var removed);
                long meshStart=System.Diagnostics.Stopwatch.GetTimestamp();
                if(removed.Count==0){
                    if(c.faces.Count==0)Surface(c,SolidMesh(keep,Vector3.zero,c.paint),new[]{c.skin,c.cut});
                    return;
                }
                float before=c.solids.Sum(s=>s.Volume),after=keep.Sum(s=>s.Volume),loss=removed.Sum(s=>s.Volume);
                c.solids=keep;
                foreach(var f in c.faces){
                    var mesh=f.renderer.GetComponent<MeshFilter>().sharedMesh;
                    if(ownedMeshes.Remove(mesh))UnityEngine.Object.Destroy(mesh);
                    f.renderer.enabled=false;UnityEngine.Object.Destroy(f.renderer.gameObject);
                }
                c.faces.Clear();
                if(keep.Count!=0){
                    var mesh=SolidMesh(keep,Vector3.zero,c.paint);
                    ownedMeshes.Add(mesh);Surface(c,mesh,new[]{c.skin,c.cut});
                }
                UpdateVehicleHulls(c);
                var reading=new CutReading{piece=rim?c.root.name+"/坑缘/"+Cuts.Count:c.root.name,removedM3=loss,remainingM3=after,
                    conservationErrorM3=Mathf.Abs(before-after-loss),force=force,shot=shot,rim=rim,
                    point=new[]{point.x,point.y,point.z},normal=new[]{hit.normal.x,hit.normal.y,hit.normal.z}};
                // The shared cut can yield several pieces inside a single physical chip.
                var largest=removed.OrderByDescending(s=>s.Volume).First();
                reading.thicknessM=largest.Points.Max(p=>Vector3.Dot(p,normal))-largest.Points.Min(p=>Vector3.Dot(p,normal));
                ReleaseChip(c,largest,hit.normal,force,reading);
                long end=System.Diagnostics.Stopwatch.GetTimestamp();
                reading.splitMs=DurationMs(splitStart,meshStart);
                reading.meshMs=DurationMs(meshStart,end);
                reading.elapsedMs=DurationMs(start,end);
                if(!rim)primaryCuts++;
                Cuts.Add(reading);emit(reading,point,hit.normal);
            }
            static float DurationMs(long start,long end)=>(float)((end-start)*1000d/System.Diagnostics.Stopwatch.Frequency);
        }
    }
}

