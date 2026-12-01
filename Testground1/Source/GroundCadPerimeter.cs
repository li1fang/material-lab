using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class PerimeterRecipe { public string units,axis,materialSource,material; public HouseWall[] masonry; }
        [Serializable] sealed class WallMeasurement {
            public string id;
            public Vector3 size, collisionSize, position;
            public int colliders, impacts, brokenMortar, detached;
        }
        [Serializable] sealed class PerimeterReport {
            public bool passed;
            public string error,recipeSha256;
            public List<WallMeasurement> walls=new();
        }

        List<ConcreteWallRuntime> AssembleSWalls(HouseWall[] specs,Transform parent,CampusKit kit,string omitImpact=null,Vector3 origin=default,float heading=0)
        {
            var hosts=new List<GameObject>();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            if(specs==null||specs.Length==0)throw new InvalidDataException("Missing masonry schedule.");
            foreach(var spec in specs){
                if(spec==null||string.IsNullOrWhiteSpace(spec.id)||!ids.Add(spec.id))
                    throw new InvalidDataException("Invalid or duplicate wall ID: "+spec?.id);
                if(!float.IsFinite(spec.x)||!float.IsFinite(spec.z)||!float.IsFinite(spec.yaw)||
                    !(Mathf.Abs(spec.width-3.52f)<.0001f && Mathf.Abs(spec.height-1.959f)<.0001f &&
                    Mathf.Abs(spec.depth-.23f)<.0001f))throw new InvalidDataException(spec.id+": outside S wall dimensions");
                var host=new GameObject(spec.id);
                host.transform.SetParent(parent,false);
                hosts.Add(host);
                if(spec.id==omitImpact)continue;
                host.AddComponent<ConcreteWallRuntime>().Mount(origin+Quaternion.Euler(0,heading,0)*new Vector3(spec.x,0,spec.z),Quaternion.Euler(0,spec.yaw+heading,0),
                    0,shader,Specimen.Fill.Masonry,kit,Specimen.MasonryForm.SoftWall);
            }
            var walls=new List<ConcreteWallRuntime>();
            foreach(var host in hosts){
                if(!host.TryGetComponent<ConcreteWallRuntime>(out var receiver))
                    throw new InvalidDataException(host.name+": missing ConcreteWallRuntime");
                walls.Add(receiver);
            }
            return walls;
        }

        static Bounds WallBounds(Transform root,IEnumerable<(Transform transform,Mesh mesh)> shapes)
        {
            Bounds result=default;
            bool first=true;
            foreach(var shape in shapes)foreach(var vertex in shape.mesh.vertices){
                var p=root.InverseTransformPoint(shape.transform.TransformPoint(vertex));
                if(first){result=new Bounds(p,Vector3.zero);first=false;}else result.Encapsulate(p);
            }
            return result;
        }

        void VerifyCadPerimeter(string recipePath,string output,string omit)
        {
            var report=new PerimeterReport();
            try{
                byte[] bytes=File.ReadAllBytes(recipePath);
                using var sha=System.Security.Cryptography.SHA256.Create();
                report.recipeSha256=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                var recipe=JsonUtility.FromJson<PerimeterRecipe>(System.Text.Encoding.UTF8.GetString(bytes));
                if(recipe.units!="m"||recipe.axis!="unity-y-up"||recipe.material!="S"||recipe.materialSource!="Testground 1")
                    throw new InvalidDataException("Unexpected material or coordinate system.");
                houseKit=new CampusKit();
                var walls=AssembleSWalls(recipe.masonry,new GameObject("CAD perimeter").transform,houseKit,omit);
                Physics.SyncTransforms();
                for(int i=0;i<walls.Count;i++){
                    var wall=walls[i];
                    var spec=recipe.masonry[i];
                    var root=wall.transform;
                    var meshes=root.GetComponentsInChildren<MeshFilter>();
                    var hulls=root.GetComponentsInChildren<MeshCollider>();
                    var visual=WallBounds(root,meshes.Select(m=>(m.transform,m.sharedMesh)));
                    var collision=WallBounds(root,hulls.Select(c=>(c.transform,c.sharedMesh)));
                    var row=new WallMeasurement{id=spec.id,size=visual.size,collisionSize=collision.size,
                        position=root.position,colliders=hulls.Length};
                    report.walls.Add(row);
                    var expected=new Vector3(spec.width,spec.height,spec.depth);
                    if((visual.size-expected).magnitude>.002f||(collision.size-expected).magnitude>.002f||
                        (visual.center-Vector3.up*spec.height*.5f).magnitude>.002f||
                        (collision.center-visual.center).magnitude>.002f||
                        (root.position-new Vector3(spec.x,0,spec.z)).magnitude>.001f||
                        Quaternion.Angle(root.rotation,Quaternion.Euler(0,spec.yaw,0))>.01f||
                        hulls.Length==0||hulls.Any(c=>!c.enabled||!wall.Targets.ContainsKey(c)))
                        throw new InvalidDataException(spec.id+": CAD geometry or collision mismatch");
                }
                foreach(var wall in walls){
                    var row=report.walls.Single(r=>r.id==wall.name);
                    var root=wall.transform;
                    var direction=root.forward;
                    for(int n=0;n<8;n++){
                        var origin=root.TransformPoint(new Vector3(.11f,.83f,-2));
                        if(!Physics.Raycast(origin,direction,out var hit,3)||!wall.TryImpact(hit,direction,10))break;
                        row.impacts++;
                        row.brokenMortar=wall.Wall.TrialBrokenMortar().Length;
                        row.detached=wall.Wall.Free;
                        if(row.detached>0&&row.brokenMortar>0)break;
                    }
                    if(row.detached==0||row.brokenMortar==0)throw new InvalidDataException(row.id+": damage not observed");
                }
                report.passed=true;
            }catch(Exception e){report.error=e.Message;}
            File.WriteAllText(output,JsonUtility.ToJson(report,true));
            Application.Quit(report.passed?0:1);
        }
    }
}
