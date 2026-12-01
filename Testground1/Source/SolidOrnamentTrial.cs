using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        static readonly Vector3 OrnamentCoreSize=new(.60f,1.35f,.54f);
        const float OrnamentCoreCellPitch=.29f;
        int ornamentStop=-1;
        string materialSuiteBuild;
        ConcreteWallRuntime ornamentCore;
        PlasterVolume ornamentPlaster;
        MaterialTimings materialTimings;

        sealed class MaterialTimings
        {
            readonly List<double> queries=new(),cuts=new(),debris=new(),thin=new(),ticks=new();
            static void Record(List<double> data,long start)=>data.Add(1000d*(Stopwatch.GetTimestamp()-start)/Stopwatch.Frequency);
            public void RecordQuery(long start)=>Record(queries,start);
            public void RecordCut(long start)=>Record(cuts,start);
            public void RecordDebris(long start)=>Record(debris,start);
            public void RecordThin(long start)=>Record(thin,start);
            public void RecordTick(long start)=>Record(ticks,start);
            static object Summary(List<double> data)
            {
                data.Sort();
                return new{samples=data.Count,p95Ms=data.Count==0?0:data[(int)Math.Ceiling(.95*data.Count)-1],maxMs=data.Count==0?0:data[^1]};
            }
            public object Read()=>new{surfaceQuery=Summary(queries),cutAndMesh=Summary(cuts),debrisUpdate=Summary(debris),thinProcessing=Summary(thin),simulationStep=Summary(ticks)};
        }

        void MountSolidOrnament()
        {
            materialSuiteBuild=GetHouseArg(Environment.GetCommandLineArgs(),"--material-build");
            HouseRequire(curveStop>=0&&glassStop>=0&&flatSamples.All(s=>s.coat!=null)&&!flatTiles&&materialSuiteBuild!=null,
                "Unified Testground requires all mounted standard materials and a build ID");
            var origin=new Vector3(2,0,-1.8f);
            ornamentCore=MountOrnamentCore("装饰柱/混凝土块芯",origin);
            ornamentCore.Wall.Root.name=ornamentCore.name;
            ornamentPlaster=PlasterVolume.SolidOrnament(coatRoot,origin,ornamentCore,lime,Paint("B39C7D"));
            sculptures.Add(ornamentPlaster);
            ornamentStop=galleryStops.Count;
            galleryStops.Add(("实心装饰柱",origin+new Vector3(0,.04f,-2.4f),0));
        }

        ConcreteWallRuntime MountOrnamentCore(string name,Vector3 origin)=>
            GalleryCore(name,origin,0,OrnamentCoreSize,false,concreteCellPitch:OrnamentCoreCellPitch);

        IEnumerator ExerciseMaterialSuite()
        {
            HouseRequire(ornamentStop>=0,"Missing complete Testground suite");
            materialTimings=new MaterialTimings();
            PlasterVolume.BeginClipBenchmark();
            var scene=gameObject.scene.handle;
            var visited=new List<string>();
            void Visit(int id){GalleryGo(id);HouseRequire(gameObject.scene.handle==scene,"Testground changed while moving between specimens");visited.Add(galleryStops[id].label);}
            void Advance(int count){for(int i=0;i<count;i++){long start=Stopwatch.GetTimestamp();NextStep();materialTimings.RecordTick(start);}}
            void Shoot(Ray sight,int level){AimAction(sight,level,0);Advance(28);}
            static Ray Front(Vector3 point)=>new(point-Vector3.forward*1.45f,Vector3.forward);
            static float Depth(PlasterVolume art,Ray ray){float distance=2.9f;PlasterVolume.Cell cell=null;art.Query(ray,ref distance,ref cell);return distance;}
            Visit(ornamentStop);
            Advance(1);
            var origin=ornamentCore.transform.position;
            var fill=ornamentPlaster.ReadOrnamentFill(ornamentCore);
            var cap=Front(origin+new Vector3(-.19f,1.425f,0));
            var trunk=Front(origin+new Vector3(.053f,.76f,0));
            float backingDepth=origin.z-OrnamentCoreSize.z*.5f-trunk.origin.z;
            float TrunkDepth(){float distance=backingDepth-.0002f;PlasterVolume.Cell seen=null;ornamentPlaster.Query(trunk,ref distance,ref seen);return distance;}
            ViewNext(origin+new Vector3(1.35f,1.98f,-2.45f),origin+Vector3.up*.87f);
            yield return new WaitForEndOfFrame();SaveHouseFrame("01-solid-ornament");
            var capDepths=new List<float>{Depth(ornamentPlaster,cap)};
            for(int i=0;i<3;i++){Shoot(cap,3);capDepths.Add(Depth(ornamentPlaster,cap));}
            var trunkBefore=TrunkDepth();
            Shoot(trunk,1);
            var trunkLight=TrunkDepth();
            for(int i=0;i<4&&TrunkDepth()<backingDepth-.0003f;i++)Shoot(trunk,8);
            int coreHits=contacts.Count(c=>c.target==ornamentCore.name);
            var trunkAfter=TrunkDepth();
            var capAfter=Depth(ornamentPlaster,cap);
            yield return new WaitForEndOfFrame();SaveHouseFrame("02-opened-ornament");

            var walls=new List<object>();
            for(int i=0;i<2;i++){
                Visit(i*2);
                var (wall,coat,_,face)=flatSamples[i];
                var sight=Front(wall.transform.position+new Vector3(.11f,.83f,0));
                float max=face-sight.origin.z+.001f;
                bool intact=coat.OccupiesRay(sight,max);
                Shoot(sight,1);
                bool exposed=!coat.OccupiesRay(sight,max);
                Shoot(sight,8);
                walls.Add(new{id=wall.name,intact,exposed,coreHits=contacts.Count(c=>c.target==wall.name),cuts=coat.Cuts.Count});
            }

            Visit(curveStop);
            var round=Front(curveCore.transform.position+new Vector3(.095f,.82f,0));
            float curveBefore=Depth(curvePlaster,round);
            Shoot(round,3);
            float curveAfter=Depth(curvePlaster,round);
            Visit(glassStop);
            var glass=Front(glassPane.transform.position+new Vector3(.021f,.041f,0));
            Shoot(glass,1);
            Shoot(glass,8);
            AimAction(glass,1,0);
            Advance(14);
            int probeShot=record[^1].number;
            bool glassPassed=flying.Any(ball=>ball.shot.number==probeShot&&ball.t.position.z>glassPane.transform.position.z+.15f);
            var glassHits=contacts.Count(c=>c.target==GlassPane.Id);
            Visit(ornamentStop);
            var capOnReturn=Depth(ornamentPlaster,cap);
            var trunkOnReturn=TrunkDepth();
            var measured=flatSamples.Select(s=>s.coat).Concat(new[]{curvePlaster,ornamentPlaster}).ToArray();
            var projectileOrigin=new Vector3(-13f,0,15f);
            var projectileCoating=PlasterVolume.PureSweepFixture(coatRoot,projectileOrigin,lime,Paint("B39C7D"),3);
            sculptures.Add(projectileCoating);
            var projectileCore=MountOrnamentCore("沿程对照/混凝土芯",projectileOrigin+new Vector3(-.31f,0,.83f));
            projectileCore.Wall.Root.name=projectileCore.name;
            Shoot(Front(projectileOrigin+new Vector3(-.31f,.40f,0)),8);
            int testShot=record[^1].number;
            var projectile=new{cells=projectileCoating.Cuts.Where(c=>c.shot==testShot).Select(c=>c.piece).Distinct().OrderBy(c=>c).ToArray(),
                coreHits=contacts.Count(c=>c.shot==testShot&&c.target==projectileCore.name)};
            NextReport(new{passed=true,proof="material-suite",build=materialSuiteBuild,visited,scene=scene.GetRawData(),stationCount=galleryStops.Count,fill,
                ornament=new{capDepths,trunkBefore,trunkLight,trunkAfter,backingDepth,capAfter,capOnReturn,trunkOnReturn,coreHits,
                    cuts=ornamentPlaster.Cuts.Count,landed=ornamentPlaster.Cuts.Count(c=>c.landedTick>0),supportDrops=ornamentPlaster.SupportCuts.Count},
                walls,curve=new{before=curveBefore,after=curveAfter,cuts=curvePlaster.Cuts.Count},glass=new{passedOpening=glassPassed,hits=glassHits},
                projectile,timings=materialTimings.Read(),geometryControl=PlasterVolume.LegacyGeometry,clippingBenchmark=PlasterVolume.FinishClipBenchmark(),
                geometry=measured.Select(art=>art.GeometryDigest()).ToArray(),cutPhases=measured.SelectMany(art=>art.Cuts)
                    .Select(c=>new{c.piece,c.shot,c.rim,c.removedM3,c.remainingM3,c.splitMs,c.meshMs}).ToArray()});
            Application.Quit(0);
        }

        sealed partial class PlasterVolume
        {
            readonly List<Bounds> ornamentBoxes=new();
            static List<(PowerWall.Cell solid,Vector3 at,Vector3 normal,int seed,float radius,float depth)> clipSamples;

            internal static void BeginClipBenchmark()=>clipSamples=new();

            internal static object FinishClipBenchmark()
            {
                var inputs=clipSamples;
                clipSamples=null;
                var control=new List<(double ms,long bytes)>();
                var optimized=new List<(double ms,long bytes)>();
                (double ms,long bytes,int hits,float volume) Replay(bool fast){
                    long bytes=GC.GetAllocatedBytesForCurrentThread(),stamp=Stopwatch.GetTimestamp();
                    int hits=0;float volume=0;
                    foreach(var c in inputs)
                        if(Specimen.CutChip(c.solid,c.at,c.normal,c.seed,c.radius,c.depth,out _,out var removed,true,fast)){
                            hits++;volume+=removed.Volume;
                        }
                    return ((Stopwatch.GetTimestamp()-stamp)*1000d/Stopwatch.Frequency,GC.GetAllocatedBytesForCurrentThread()-bytes,hits,volume);
                }
                Replay(false);Replay(true);
                for(int i=0;i<12;i++){
                    bool firstFast=i%2!=0;
                    var first=Replay(firstFast);
                    var second=Replay(!firstFast);
                    var a=firstFast?second:first;
                    var b=firstFast?first:second;
                    HouseRequire(a.hits==b.hits&&Mathf.Abs(a.volume-b.volume)<.000001f,"Clipping optimization changed replayed cut volume");
                    control.Add((a.ms,a.bytes));optimized.Add((b.ms,b.bytes));
                }
                static object Median(List<(double ms,long bytes)> runs)=>new{
                    ms=(runs.OrderBy(r=>r.ms).ElementAt(5).ms+runs.OrderBy(r=>r.ms).ElementAt(6).ms)*.5,
                    bytes=runs.OrderBy(r=>r.bytes).ElementAt(6).bytes};
                return new{attempts=inputs.Count,repeats=12,control=Median(control),optimized=Median(optimized)};
            }

            internal string GeometryDigest()
            {
                using var bytes=new MemoryStream();
                using var writer=new BinaryWriter(bytes);
                void Point(Vector3 p){writer.Write(p.x);writer.Write(p.y);writer.Write(p.z);}
                foreach(var cell in cells){
                    writer.Write(cell.root.name);
                    writer.Write(cell.free);
                    writer.Write(cell.solids.Count);
                    foreach(var solid in cell.solids){
                        writer.Write(solid.Volume);writer.Write(solid.Points.Length);
                        foreach(var point in solid.Points)Point(point);
                    }
                    writer.Write(cell.faces.Count);
                    foreach(var face in cell.faces){
                        writer.Write(face.vertices.Length);writer.Write(face.triangles.Length);
                        foreach(var point in face.vertices)Point(point);
                        foreach(int index in face.triangles)writer.Write(index);
                    }
                }
                writer.Flush();
                using var sha=SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-","");
            }

            public static PlasterVolume SolidOrnament(Transform parent,Vector3 origin,ConcreteWallRuntime core,Material skin,Material cut)
            {
                var art=new PlasterVolume(parent,new[]{core}){cutsAcrossNeighbors=true,hasSectorBonds=true};
                const float innerX=.30f,innerZ=.27f;
                void Add(Vector3 min,Vector3 max,Vector3 bondAxis,float bondCoordinate,int band,int side,Cell support=null)
                {
                    Vector3 centre=(min+max)*.5f;
                    var brace=new List<Vector3>();
                    int axis=Mathf.Abs(bondAxis.x)>.5f?0:Mathf.Abs(bondAxis.y)>.5f?1:2;
                    int a=(axis+1)%3,b=(axis+2)%3;
                    foreach(float u in new[]{.23f,.77f})foreach(float v in new[]{.23f,.77f}){
                        var sample=centre;
                        sample[axis]=bondCoordinate;
                        sample[a]=Mathf.Lerp(min[a],max[a],u);
                        sample[b]=Mathf.Lerp(min[b],max[b],v);
                        if(axis==1){sample.x=Mathf.Clamp(sample.x,-innerX+.005f,innerX-.005f);sample.z=Mathf.Clamp(sample.z,-innerZ+.005f,innerZ-.005f);}
                        brace.Add(sample-centre);
                    }
                    var part=art.NewCell($"装饰柱/石膏/{band}/{side}",origin+centre,false,support,brace.ToArray());
                    var solid=new PowerWall.Cell{Faces=PowerWall.Box(max-min).ToArray()};
                    PowerWall.Measure(solid);
                    part.solids=new(){solid};part.skin=skin;part.cut=cut;
                    art.RenderFlatPlaster(part);
                    art.ornamentBoxes.Add(new Bounds(centre,max-min));
                    if(support==null)art.curveSectors.Add((part,band,side));
                }
                void Wrap(float y0,float y1,float x,float z,int band)
                {
                    Add(new(-x,y0,-z),new(-innerX,y1,z),Vector3.right,-innerX,band,0);
                    Add(new(innerX,y0,-z),new(x,y1,z),Vector3.right,innerX,band,1);
                    Add(new(-innerX,y0,-z),new(innerX,y1,-innerZ),Vector3.forward,-innerZ,band,2);
                    Add(new(-innerX,y0,innerZ),new(innerX,y1,z),Vector3.forward,innerZ,band,3);
                }
                Wrap(0,.26f,.48f,.42f,0);
                Wrap(.26f,1.14f,.38f,.345f,1);
                Wrap(1.14f,1.35f,.49f,.43f,2);
                Add(new(-.64f,1.35f,-.47f),new(.62f,1.51f,.46f),Vector3.up,1.35f,3,0);
                var cap=art.curveSectors[^1].cell;
                Add(new(-.50f,1.51f,-.38f),new(.18f,1.72f,.38f),Vector3.up,1.35f,3,1,cap);
                Add(new(.18f,1.51f,-.09f),new(.50f,1.72f,.38f),Vector3.up,1.35f,3,2,cap);
                return art;
            }

            internal object ReadOrnamentFill(ConcreteWallRuntime core)
            {
                Vector3 origin=core.transform.position;
                const float innerX=.30f,innerZ=.27f;
                bool Mold(Vector3 p)
                {
                    if(p.y<.26f)return Mathf.Abs(p.x)<.48f&&Mathf.Abs(p.z)<.42f;
                    if(p.y<1.14f)return Mathf.Abs(p.x)<.38f&&Mathf.Abs(p.z)<.345f;
                    if(p.y<1.35f)return Mathf.Abs(p.x)<.49f&&Mathf.Abs(p.z)<.43f;
                    if(p.y<1.51f)return p.x>-.64f&&p.x<.62f&&p.z>-.47f&&p.z<.46f;
                    return Mathf.Abs(p.x)<.50f&&Mathf.Abs(p.z)<.38f&&(p.x<.18f||p.z>-.09f);
                }
                int filled=0,missing=0,surplus=0,plaster=0,concrete=0,notch=0,overlap=0,interfaceSamples=0;
                for(int i=0;i<26;i++)for(int j=0;j<32;j++)for(int k=0;k<19;k++){
                    Vector3 p=new(-.64f+1.26f*(i+.397f)/26,1.72f*(j+.347f)/32,-.47f+.93f*(k+.293f)/19);
                    var backing=core.Wall.ConcreteAtRest(origin+p);
                    bool coating=false,coatingInterior=false;
                    for(int q=0;q<ornamentBoxes.Count;q++){
                        if(!ornamentBoxes[q].Contains(p))continue;
                        var cell=cells[q];
                        var local=cell.root.InverseTransformPoint(origin+p);
                        if(cell.solids.Any(s=>s.Contains(local,.00001f)))coating=true;
                        if(backing!=null&&cell.solids.Any(s=>s.Contains(local,-.000025f)))coatingInterior=true;
                    }
                    if(Mold(p)){
                        if(backing!=null||coating)filled++;else missing++;
                        if(backing!=null&&coating){
                            if(coatingInterior&&backing.Cell.Contains(p-backing.Offset,-.000025f))overlap++;
                            else interfaceSamples++;
                        }
                    }else if(backing!=null||coating)surplus++;
                    else if(p.y>1.51f&&p.x>.18f&&p.x<.50f&&p.z<-.09f&&p.z>-.38f)notch++;
                    if(backing!=null)concrete++;
                    if(coating)plaster++;
                }
                float maxGap=0;
                int measured=0;
                foreach(float h in new[]{.145f,.44f,.81f,1.23f})foreach(float u in new[]{-.13f,.02f,.15f})
                    foreach(var axis in new[]{Vector3.forward,Vector3.back,Vector3.right,Vector3.left}){
                        var point=origin+Vector3.up*h+Vector3.Cross(axis,Vector3.up)*u;
                        float radius=Mathf.Abs(axis.x)>.5f?innerX:innerZ;
                        var sight=new Ray(point-axis*.77f,axis);
                        var actual=Physics.RaycastAll(sight,1.6f,~(1<<2),QueryTriggerInteraction.Ignore)
                            .Where(hit=>core.Targets.ContainsKey(hit.collider)).OrderBy(hit=>hit.distance).FirstOrDefault();
                        if(!actual.collider)continue;
                        measured++;
                        maxGap=Mathf.Max(maxGap,Mathf.Abs(actual.distance-(.77f-radius)));
                    }
                for(int i=0;i<ornamentBoxes.Count;i++){
                    if(ornamentBoxes[i].min.y<1.3499f||ornamentBoxes[i].min.y>1.3501f)continue;
                    foreach(float x in new[]{-.20f,.04f,.21f})foreach(float z in new[]{-.16f,.07f,.18f}){
                        var sight=new Ray(origin+new Vector3(x,1.75f,z),Vector3.down);
                        var actual=Physics.RaycastAll(sight,.51f,~(1<<2),QueryTriggerInteraction.Ignore)
                            .Where(hit=>core.Targets.ContainsKey(hit.collider)).OrderBy(hit=>hit.distance).FirstOrDefault();
                        if(!actual.collider)continue;
                        measured++;
                        maxGap=Mathf.Max(maxGap,Mathf.Abs(actual.point.y-origin.y-ornamentBoxes[i].min.y));
                    }
                }
                float nominal=.96f*.84f*.26f+.76f*.69f*.88f+.98f*.86f*.21f+1.26f*.93f*.16f+
                    (.68f*.76f+.32f*.47f)*.21f;
                float plasterVolume=cells.Sum(c=>c.solids.Sum(s=>s.Volume));
                float concreteVolume=core.Wall.Pieces.Sum(piece=>piece.Cell.Volume);
                return new{filled,missing,surplus,plaster,concrete,notch,overlap,interfaceSamples,measured,maxGap,nominal,plasterVolume,concreteVolume,
                    retainedGeometry=cells.Count,pieces=core.Wall.Pieces.Count};
            }
        }
    }
}
