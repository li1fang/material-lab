using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        GlassPane glassPane;
        int glassStop=-1;

        void MountGlassTrial()
        {
            var at=new Vector3(-12,0,-1.25f);
            var host=new GameObject("玻璃支承 · 裸钢筋");
            host.transform.SetParent(field,false);
            var support=host.AddComponent<ConcreteWallRuntime>();
            support.Mount(at,Quaternion.identity,0,shader,Specimen.Fill.Steel,
                steelLayout:new Specimen.SteelLayout(new[]{-.58f,.58f},new[]{0f,.55f,1.35f,1.55f}));
            support.Wall.AdmitBareRodShotColliders();
            support.Wall.RebarFloorY=0;
            fixtures.Add(support);
            var paneRoot=new GameObject(GlassPane.Id);
            paneRoot.transform.SetParent(field,false);
            paneRoot.transform.position=at+Vector3.up*.95f;
            glassPane=paneRoot.AddComponent<GlassPane>();
            glassPane.Mount(support.Wall,shader);
            glassStop=galleryStops.Count;
            galleryStops.Add(("单层玻璃",at+new Vector3(0,.04f,-1.84f),0));
            Physics.SyncTransforms();
        }

        IEnumerator ExerciseGlassPane(bool releaseSteel)
        {
            HouseRequire(glassPane&&flatPlaster,"Glass witness requires the Testground pane");
            var front=glassPane.transform.position+new Vector3(.021f,.041f,0);
            var ray=new Ray(front-Vector3.forward*.95f,Vector3.forward);
            var cameraAt=glassPane.transform.position+new Vector3(-.38f,.16f,-1.77f);
            ViewNext(cameraAt,glassPane.transform.position+Vector3.down*.18f);
            var frameSamples=new List<double>();
            void Advance(int count)
            {
                for(int i=0;i<count;i++){
                    long start=Stopwatch.GetTimestamp();
                    NextStep();
                    frameSamples.Add(1000.0*(Stopwatch.GetTimestamp()-start)/Stopwatch.Frequency);
                }
            }
            bool Blocks(Ray sample)=>Physics.SphereCast(sample.origin,.042f,sample.direction,out var h,1.3f,~(1<<2),QueryTriggerInteraction.Ignore)&&glassPane.IsPane(h.collider);
            var initial=glassPane.Reading(Blocks(ray));
            float initialSteel=glassPane.Steel.RodIntegrity;
            yield return new WaitForEndOfFrame();SaveHouseFrame("01-intact");
            if(releaseSteel){
                var at=glassPane.transform.position+new Vector3(-.58f,-.65f,-.95f);
                AimAction(new Ray(at,Vector3.forward),5,0);
                Advance(18);
                float steelLoss=initialSteel-glassPane.Steel.RodIntegrity;
                bool steelHit=contacts.Exists(c=>c.shot==1&&c.bar>=0);
                // Isolate removal of the real steel bearing geometry from the glass fracture input.
                glassPane.Steel.Root.gameObject.SetActive(false);
                Physics.SyncTransforms();
                Advance(1);
                var first=glassPane.Reading(Blocks(ray));
                Advance(96);
                var settled=glassPane.Reading(Blocks(ray));
                yield return new WaitForEndOfFrame();SaveHouseFrame("02-released");
                NextReport(new{passed=true,proof="glass-steel-release",initial,steelLoss,steelHit,first,settled});
            }else{
                var rear=glassPane.transform.position+Vector3.forward*.20f;
                var dark=Shape(PrimitiveType.Cube,rear-Vector3.right*.16f,new Vector3(.10f,.13f,.016f),Paint("10181F"),false,field);
                var pale=Shape(PrimitiveType.Cube,rear+Vector3.right*.16f,new Vector3(.10f,.13f,.016f),Paint("EFF5EC"),false,field);
                yield return new WaitForEndOfFrame();
                var sample=ScreenCapture.CaptureScreenshotAsTexture();
                Color Pixel(GameObject marker){
                    var pixel=eye.WorldToScreenPoint(marker.transform.position);
                    return sample.GetPixel(Mathf.RoundToInt(pixel.x),Mathf.RoundToInt(pixel.y));
                }
                float throughContrast=Pixel(pale).grayscale-Pixel(dark).grayscale;
                Destroy(sample);
                dark.SetActive(false);pale.SetActive(false);
                Destroy(dark);Destroy(pale);
                AimAction(ray,1,0);
                Advance(24);
                var light=glassPane.Reading(Blocks(ray));
                yield return new WaitForEndOfFrame();SaveHouseFrame("02-cracked");
                AimAction(ray,8,0);
                Advance(18);
                var broken=glassPane.Reading(Blocks(ray));
                var edge=new Ray(ray.origin+Vector3.right*.34f,ray.direction);
                bool edgeBlocks=Blocks(edge);
                yield return new WaitForEndOfFrame();SaveHouseFrame("03-opening");
                AimAction(ray,1,0);
                Advance(16);
                bool passedOpening=flying.Any(ball=>ball.shot.number==3&&ball.t.position.z>front.z+.2f);
                Advance(92);
                var settled=glassPane.Reading(Blocks(ray));
                yield return new WaitForEndOfFrame();SaveHouseFrame("04-landed");
                frameSamples.Sort();
                NextReport(new{passed=true,proof="glass-ball",initial,light,broken,settled,edgeBlocks,passedOpening,throughContrast,
                    levels=record.Select(s=>s.power).ToArray(),steelChanged=Mathf.Abs(glassPane.Steel.RodIntegrity-initialSteel)>.00001f,
                    paneHits=contacts.Where(c=>c.target==GlassPane.Id).Select(c=>new{c.shot,c.tick}).ToArray(),
                    maxCutMs=glassPane.MaxCutMs,stepP95Ms=frameSamples[(int)Math.Ceiling(.95*frameSamples.Count)-1],stepMaxMs=frameSamples[^1]});
            }
            Application.Quit(0);
        }
    }

    internal sealed class GlassPane : MonoBehaviour
    {
        internal const string Id="单层玻璃";
        const float Thickness=.009f;
        const float Width=1.16f,Height=.80f;
        sealed class Part
        {
            internal readonly PowerWall.Cell Solid;
            internal readonly MeshCollider Collider;
            internal Part(PowerWall.Cell solid,MeshCollider collider){Solid=solid;Collider=collider;}
        }
        readonly List<Part> fixedParts=new();
        readonly List<GlassLanding> fragments=new();
        readonly List<(Vector3 Point,int BarId)> grips=new();
        readonly List<Mesh> meshes=new();
        Material glass,edge;
        Transform cracks;
        int marks;
        float detachedVolume;
        internal Specimen Steel {get;private set;}
        internal double MaxCutMs {get;private set;}

        internal void Mount(Specimen steel,Shader shader)
        {
            Steel=steel;
            var transparent=Shader.Find("Sprites/Default");
            if(!transparent)throw new InvalidOperationException("Missing the baked transparent shader for glass");
            glass=new Material(transparent){color=new Color(.60f,.86f,.93f,.23f),renderQueue=(int)RenderQueue.Transparent};
            edge=ConcreteWallRuntime.Paint(shader,"9BE2E9");
            cracks=new GameObject("玻璃裂纹").transform;
            cracks.SetParent(transform,false);
            foreach(float sign in new[]{-1f,1f})foreach(float along in new[]{-.29f,0,.29f}){
                AddGrip(new Vector3(sign*Width*.5f,along,0));
                AddGrip(new Vector3(along,sign*Height*.5f,0));
            }
            var solid=new PowerWall.Cell{Faces=PowerWall.Box(new Vector3(Width,Height,Thickness)).ToArray()};
            PowerWall.Measure(solid);
            fixedParts.Add(new Part(solid,Spawn(solid,false,Vector3.zero)));
        }

        void AddGrip(Vector3 point)
        {
            var hit=Steel.NearbyStrands(transform.TransformPoint(point),.025f).FirstOrDefault();
            if(hit.Piece==null)throw new InvalidOperationException("Glass bearing point missed the installed steel");
            grips.Add((point,hit.BarId));
        }

        bool Holds((Vector3 Point,int BarId) grip)=>Steel.Root.gameObject.activeInHierarchy&&
            Steel.NearbyStrands(transform.TransformPoint(grip.Point),.025f).Any(hit=>hit.BarId==grip.BarId);

        internal bool IsPane(Collider collider)=>collider&&fixedParts.Exists(part=>part.Collider==collider);

        internal bool Hit(RaycastHit hit,Vector3 direction,int power)
        {
            var part=fixedParts.Find(item=>item.Collider==hit.collider);
            if(part==null)return false;
            var local=transform.InverseTransformPoint(hit.point);
            if(power<8){
                if(fixedParts.Count==1&&fragments.Count==0&&marks==0)DrawCracks(local);
                return true;
            }
            long start=Stopwatch.GetTimestamp();
            var normal=transform.InverseTransformDirection(hit.normal);
            if(Specimen.CutChip(part.Solid,local,normal,23,.036f+power*.0045f,.031f,out var retained,out var removed,true)){
                Forget(part);
                cracks.gameObject.SetActive(false);
                foreach(var solid in retained)
                    fixedParts.Add(new Part(solid,Spawn(solid,false,Vector3.zero)));
                ReleaseShards(removed,direction*.36f);
                LoseUnsupported();
            }
            MaxCutMs=Math.Max(MaxCutMs,1000.0*(Stopwatch.GetTimestamp()-start)/Stopwatch.Frequency);
            return true;
        }

        internal void LoseUnsupported()
        {
            if(fixedParts.Count==0)return;
            var holding=grips.Where(Holds).ToArray();
            for(int i=fixedParts.Count-1;i>=0;i--){
                var part=fixedParts[i];
                if(holding.Any(g=>part.Solid.Contains(g.Point,.0012f)))continue;
                Forget(part);
                ReleaseShards(part.Solid,Vector3.zero);
            }
            if(fixedParts.Count==0)cracks.gameObject.SetActive(false);
        }

        void Forget(Part part)
        {
            fixedParts.Remove(part);
            part.Collider.gameObject.SetActive(false);
            Destroy(part.Collider.gameObject);
        }

        void ReleaseShards(PowerWall.Cell cell,Vector3 motion)
        {
            var chunks=new List<PowerWall.Cell>{cell};
            foreach(var axis in new[]{new Vector3(.94f,.34f,0).normalized,new Vector3(-.49f,.87f,0).normalized}){
                float plane=Vector3.Dot(axis,cell.Centre);
                var halves=new List<PowerWall.Cell>();
                foreach(var chunk in chunks){
                    var one=Slice(chunk,axis,plane);
                    var two=Slice(chunk,-axis,-plane);
                    if(one==null||two==null)halves.Add(chunk);
                    else{halves.Add(one);halves.Add(two);}
                }
                chunks=halves;
            }
            foreach(var shard in chunks)Spawn(shard,true,motion+(shard.Centre-cell.Centre)*1.25f);
            detachedVolume+=chunks.Sum(shard=>shard.Volume);
        }

        static PowerWall.Cell Slice(PowerWall.Cell source,Vector3 normal,float plane)
        {
            var faces=PowerWall.Clip(source.Faces.ToList(),normal,plane,-10);
            if(faces.Count<4)return null;
            var cell=new PowerWall.Cell{Faces=faces.ToArray()};
            PowerWall.Measure(cell);
            return cell.Volume>1e-7f?cell:null;
        }

        MeshCollider Spawn(PowerWall.Cell cell,bool loose,Vector3 velocity)
        {
            var part=new GameObject(loose?"玻璃落片":"留边玻璃"){layer=loose?2:0};
            part.transform.SetParent(transform,false);
            part.transform.localPosition=cell.Centre;
            var mesh=new Mesh{name="玻璃体积",subMeshCount=2};
            var vertices=new List<Vector3>();
            var faceTriangles=new List<int>();
            var edgeTriangles=new List<int>();
            foreach(var face in cell.Faces){
                var indices=Mathf.Abs(face.Normal.z)>.95f?faceTriangles:edgeTriangles;
                int start=vertices.Count;
                vertices.AddRange(face.Loop.Select(v=>v-cell.Centre));
                for(int i=1;i+1<face.Loop.Length;i++)indices.AddRange(new[]{start,start+i,start+i+1});
            }
            mesh.SetVertices(vertices);
            mesh.SetTriangles(faceTriangles,0);
            mesh.SetTriangles(edgeTriangles,1);
            mesh.RecalculateNormals();
            meshes.Add(mesh);
            part.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials=new[]{glass,edge};
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            var collider=part.AddComponent<MeshCollider>();
            collider.convex=true;
            collider.sharedMesh=mesh;
            if(loose){
                var body=part.AddComponent<Rigidbody>();
                body.mass=Mathf.Max(.025f,cell.Volume*2500f);
                body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
                body.linearVelocity=velocity;
                body.angularVelocity=new Vector3(2,1,-1)+(cell.Centre*2);
                fragments.Add(part.AddComponent<GlassLanding>());
            }
            return collider;
        }

        void DrawCracks(Vector3 hit)
        {
            for(int side=-1;side<=1;side+=2)for(int i=0;i<7;i++){
                float angle=i*.8976f+.19f;
                var direction=new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);
                var across=new Vector3(-direction.y,direction.x,0);
                Vector3 Flat(Vector3 p)=>new(Mathf.Clamp(p.x,-Width*.5f,Width*.5f),Mathf.Clamp(p.y,-Height*.5f,Height*.5f),side*(Thickness*.5f+.0008f));
                var mark=new GameObject("裂纹").AddComponent<LineRenderer>();
                mark.transform.SetParent(cracks,false);
                mark.useWorldSpace=false;
                mark.sharedMaterial=edge;
                mark.shadowCastingMode=ShadowCastingMode.Off;
                mark.positionCount=3;
                mark.SetPositions(new[]{Flat(hit),Flat(hit+direction*.075f+across*.012f),Flat(hit+direction*(.14f+.021f*(i%3)))});
                mark.startWidth=.006f;
                mark.endWidth=.001f;
                marks++;
            }
        }

        internal object Reading(bool blocks)=>new{blocks,cracks=cracks.gameObject.activeSelf?marks:0,
            active=fixedParts.Count,volumeM3=fixedParts.Sum(part=>part.Solid.Volume),supportBars=grips.Where(Holds).Select(g=>g.BarId).Distinct().Count(),
            steelSegments=Steel.Root.GetComponentsInChildren<CapsuleCollider>().Count(c=>c.enabled&&c.gameObject.activeInHierarchy),
            shards=fragments.Count,landed=fragments.Count(fragment=>fragment.Landed),detachedM3=detachedVolume};

        void OnDestroy()
        {
            foreach(var mesh in meshes)Destroy(mesh);
            Destroy(glass);
            Destroy(edge);
        }
    }

    internal sealed class GlassLanding : MonoBehaviour
    {
        internal bool Landed {get;private set;}
        void OnCollisionEnter(Collision collision)
        {
            if(collision.gameObject.name=="地面")Landed=true;
        }
    }
}
