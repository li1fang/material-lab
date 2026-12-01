using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        static readonly Vector3 FlatWallSize=new(3.52f,1.959f,.23f);
        const float FlatPlasterThickness=.054f;
        bool flatPlaster,flatCoreOnly,flatTiles;
        readonly List<(ConcreteWallRuntime wall,PlasterVolume coat,Bounds core,float face)> flatSamples=new();

        static float BackingFaceAt(ConcreteWallRuntime wall,Vector3 point)
        {
            var hit=Physics.RaycastAll(point,Vector3.forward,1.1f,~(1<<2),QueryTriggerInteraction.Ignore)
                .Where(h=>wall.Targets.ContainsKey(h.collider)).OrderBy(h=>h.distance).FirstOrDefault();
            HouseRequire(hit.collider,"Face measurement missed "+wall.name);
            return hit.point.z;
        }

        void MountFlatPlaster(string[] args)
        {
            flatPlaster=true;
            flatCoreOnly=Array.IndexOf(args,"--plaster-core-only")>=0;
            flatTiles=Array.IndexOf(args,"--plaster-flat-tiles")>=0;
            var fracture=Paint("C1AA85");
            for(int i=0;i<2;i++){
                bool brick=i==1;
                string label=brick?"S 砖":"素混凝土";
                var origin=new Vector3(-8+4.35f*i,0,-6.7f);
                var wall=GalleryCore("贴面石膏/"+label,origin,0,FlatWallSize,brick);
                wall.Wall.Root.name=wall.name;
                var hulls=wall.Targets.Keys.Where(c=>c.enabled).ToArray();
                var core=hulls[0].bounds;
                foreach(var hull in hulls)core.Encapsulate(hull.bounds);
                float face=BackingFaceAt(wall,origin+new Vector3(.11f,.83f,-.70f));
                var coat=flatCoreOnly?null:PlasterVolume.BondedWall(coatRoot,wall,origin,face,FlatWallSize,FlatPlasterThickness,lime,fracture,flatTiles);
                if(coat!=null)sculptures.Add(coat);
                flatSamples.Add((wall,coat,core,face));
                string nav=brick?"S 砖":"混凝土";
                galleryStops.Add((nav+"正面",origin+new Vector3(.12f,.04f,-2.25f),0));
                galleryStops.Add((nav+"侧看",origin+new Vector3(-2.45f,.04f,-.58f),76));
            }
            Debug.Log($"PLASTER_FLAT_READY coreOnly={flatCoreOnly} tiles={flatTiles} walls={flatSamples.Count} thicknessM={FlatPlasterThickness}");
        }

        IEnumerator ExerciseFlatPlaster()
        {
            HouseRequire(flatPlaster&&flatSamples.Count==2,"Flat proof did not reach both Testground 1 samples");
            var rows=new List<object>();
            foreach(var (wall,coat,core,face) in flatSamples){
                var origin=wall.transform.position;
                bool brick=wall.Wall.IsSoftMasonry;
                string frame=brick?"brick":"concrete";
                const float x=.11f,y=.83f;
                var aim=new Ray(origin+new Vector3(x,y,-.95f),Vector3.forward);
                float[] V(Vector3 p)=>new[]{p.x,p.y,p.z};
                var samples=new List<float>();
                float skinBack=coat?.Bounds.max.z??face;
                for(int row=0;row<4;row++)for(int col=0;col<5;col++){
                    var point=origin+new Vector3(-1.42f+col*.69f,.21f+row*.39f,-.70f);
                    samples.Add(BackingFaceAt(wall,point)-skinBack);
                }
                var poses=new List<object>();
                ViewNext(origin+new Vector3(-2.62f,1.14f,-.38f),origin+new Vector3(-1.56f,.90f,-.10f));
                yield return new WaitForEndOfFrame();SaveHouseFrame(frame+"-section");
                ViewNext(origin+new Vector3(-.44f,1.24f,-1.90f),origin+new Vector3(x,y,-.16f));
                yield return new WaitForEndOfFrame();SaveHouseFrame(frame+"-intact");
                for(int i=0;i<3;i++){
                    int level=i==0?1:8;
                    int shot=record.Count+1;
                    int at=connectionStep,contactsBefore=contacts.Count;
                    int cutsBefore=coat?.Cuts.Count??0;
                    int releasedBefore=wall.Wall.Free;
                    var looseAtLaunch=wall.Wall.Pieces.Where(p=>p.Group).Select(p=>p.Id).ToHashSet();
                    AimAction(aim,level,0);
                    for(int step=0;step<36;step++)NextStep();
                    var impacts=contacts.Skip(contactsBefore).Where(c=>c.shot==shot&&c.target==wall.Wall.Root.name).Select(c=>
                        new{c.piece,delay=c.tick-at,c.target,c.shell,c.core,c.chipVolume,c.anchored,
                            alreadyLoose=looseAtLaunch.Contains(c.piece),point=V(c.point-origin)}).ToArray();
                    var cuts=coat?.Cuts.Skip(cutsBefore).Where(c=>c.shot==shot).ToArray();
                    bool exposed=coat==null||!coat.OccupiesRay(aim,Mathf.Max(0,skinBack-aim.origin.z+.001f));
                    poses.Add(new{level,shot,intact=wall.Wall.Free==0,released=wall.Wall.Free-releasedBefore,mortar=wall.Wall.TrialBrokenMortar(),
                        exposed,aim=V(aim.origin-origin),direction=V(aim.direction),impacts,cutCount=cuts?.Length??0,
                        panelHits=coat?.PanelHits.Where(h=>h.ball==shot).ToArray(),landing=cuts?.Select(c=>c.landedTick).ToArray()});
                    yield return new WaitForEndOfFrame();SaveHouseFrame(frame+"-hit-"+(i+1));
                }
                rows.Add(new{id=frame,nominal=V(FlatWallSize),actual=V(core.size),coreFace=face,skinBack,
                    thickness=coat?.Bounds.size.z??0,gaps=samples,panels=coat?.Count??0,shots=poses});
            }
            NextReport(new{passed=true,flatCoreOnly,walls=rows});
            Application.Quit(0);
        }

        IEnumerator ExerciseFlatSheetMatrix()
        {
            HouseRequire(flatSamples.Count==2,"Sheet comparison requires both real backing materials");
            var walls=new List<object>();
            foreach(var (wall,coat,_,face) in flatSamples){
                var origin=wall.transform.position;
                string id=wall.Wall.IsSoftMasonry?"brick":"concrete";
                var trials=new List<object>();
                int initialPanels=coat?.Count??0;
                foreach(var (name,x,y,rear) in new[]{
                    ("centre",.11f,.83f,false),("old-seam",.881f,FlatWallSize.y*2/3+.001f,false),
                    ("backing", -1.19f,.31f,true)}){
                    Ray Front(float atX,float atY)=>new(origin+new Vector3(atX,atY,-.95f),Vector3.forward);
                    bool Covered(float atX,float atY)=>coat!=null&&coat.OccupiesRay(Front(atX,atY),face-(origin.z-.95f)+.001f);
                    var aim=rear?new Ray(origin+new Vector3(x,y,.95f),Vector3.back):Front(x,y);
                    ViewNext(origin+new Vector3(x-.46f,y+.46f,-1.8f),origin+new Vector3(x,y,-.16f));
                    bool coveredBefore=Covered(x,y),farBefore=Covered(-x,1.72f);
                    int count=coat?.Cuts.Count??0,peels=coat?.SupportCuts.Count??0,panels=coat?.WholePanelsPeeled??0;
                    int looseBefore=wall.Wall.Free;
                    var shots=new List<object>();
                    var increments=new List<float>();
                    var stepMs=new List<float>();
                    foreach(int level in rear?new[]{8,8,8}:new[]{1,8,8}){
                        int contactStart=contacts.Count;
                        int cutStart=coat?.Cuts.Count??0;
                        int at=connectionStep,shot=record.Count+1;
                        var looseAtLaunch=wall.Wall.Pieces.Where(p=>p.Group).Select(p=>p.Id).ToHashSet();
                        AimAction(aim,level,0);
                        for(int step=0;step<36;step++){
                            long started=System.Diagnostics.Stopwatch.GetTimestamp();
                            NextStep();
                            stepMs.Add((float)((System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000d/System.Diagnostics.Stopwatch.Frequency));
                        }
                        var hits=contacts.Skip(contactStart).Where(c=>c.shot==shot&&c.target==wall.Wall.Root.name)
                            .Select(c=>new{c.piece,c.anchored,c.chipVolume,delay=c.tick-at,
                                alreadyLoose=looseAtLaunch.Contains(c.piece),
                                point=new[]{c.point.x-origin.x,c.point.y-origin.y,c.point.z-origin.z}}).ToArray();
                        var fresh=coat?.Cuts.Skip(cutStart).ToArray();
                        increments.Add(fresh?.Sum(c=>c.removedM3)??0);
                        shots.Add(new{level,hits,loose=wall.Wall.Free,mortar=wall.Wall.TrialBrokenMortar()});
                    }
                    var direct=coat?.Cuts.Skip(count).ToArray()??Array.Empty<PlasterVolume.CutReading>();
                    var support=coat?.SupportCuts.Skip(peels).ToArray()??Array.Empty<PlasterVolume.CutReading>();
                    trials.Add(new{name,x,y,rear,shots,increments,coveredBefore,coveredAfter=Covered(x,y),farBefore,farAfter=Covered(-x,1.72f),
                        looseDelta=wall.Wall.Free-looseBefore,whole=(coat?.WholePanelsPeeled??0)-panels,direct,support,stepMs});
                    yield return new WaitForEndOfFrame();
                    SaveHouseFrame(id+"-"+name);
                }
                walls.Add(new{id,initialPanels,thickness=coat?.Bounds.size.z??0,trials});
            }
            NextReport(new{passed=true,flatTiles,flatCoreOnly,walls});
            Application.Quit(0);
        }

        sealed partial class PlasterVolume
        {
            public int WholePanelsPeeled {get;private set;}
            public readonly List<CutReading> SupportCuts=new();

            public static PlasterVolume BondedWall(Transform parent,ConcreteWallRuntime core,Vector3 origin,float faceZ,Vector3 size,
                float thickness,Material outer,Material cut,bool tiled)
            {
                var art=new PlasterVolume(parent,new[]{core});
                int columns=tiled?4:1,rows=tiled?3:1;
                float width=size.x/columns,height=size.y/rows;
                for(int row=0;row<rows;row++)for(int col=0;col<columns;col++){
                    var at=new Vector3(origin.x+((col+.5f)/columns-.5f)*size.x,origin.y+(row+.5f)*height,faceZ-thickness*.5f);
                    var back=Vector3.forward*(thickness*.5f);
                    var delta=new Vector3(width*.25f,height*.19f,0);
                    var support=tiled?new[]{back,back-delta,back+delta}:SheetAnchors(width,height,back);
                    var c=art.NewCell(core.name+"/"+row+"/"+col,at,false,supportOffsets:support);
                    var solid=new PowerWall.Cell{Faces=PowerWall.Box(new Vector3(width,height,thickness)).ToArray()};
                    PowerWall.Measure(solid);
                    c.solids=new(){solid};c.skin=outer;c.cut=cut;c.flatFacing=true;
                    c.paintEnvelope=solid;c.paintNormal=Vector3.back;
                    if(!tiled)c.peeledAnchors=new Queue<Anchor>();
                    art.RenderFlatPlaster(c);
                }
                return art;
            }

            static Vector3[] SheetAnchors(float width,float height,Vector3 back)
            {
                int columns=Mathf.CeilToInt(width/.15f),rows=Mathf.CeilToInt(height/.15f);
                var samples=new Vector3[columns*rows];
                for(int y=0;y<rows;y++)for(int x=0;x<columns;x++)
                    samples[y*columns+x]=back+new Vector3(width*((x+.5f)/columns-.5f),height*((y+.5f)/rows-.5f),0);
                return samples;
            }

            void StepBondedSheet(Cell sheet,bool moved)
            {
                if(sheet.free)return;
                if(moved)foreach(var a in sheet.anchors){
                    if(a.lost)continue;
                    if(AnchorAtRest(a))continue;
                    a.lost=true;
                    sheet.peeledAnchors.Enqueue(a);
                    sheet.checkSheetAttachment=true;
                }
                if(sheet.anchors.All(a=>a.lost)){
                    RetireUnbondedSheet(sheet);
                    return;
                }
                CutReading last=null;
                for(int budget=0;budget<3&&sheet.peeledAnchors.Count>0;budget++){
                    var anchor=sheet.peeledAnchors.Dequeue();
                    var rear=RearAnchorPoint(sheet,anchor);
                    if(!sheet.solids.Any(s=>s.Contains(rear,.0001f)))continue;
                    var front=new Vector3(rear.x,rear.y,sheet.paintEnvelope.Points.Min(p=>p.z));
                    long start=System.Diagnostics.Stopwatch.GetTimestamp();
                    SplitPanel(sheet,front,sheet.paintNormal,131+anchor.seat.piece.Id,.110f,.088f,out var keep,out var removed);
                    if(removed.Count==0)continue;
                    float loss=removed.Sum(s=>s.Volume),remaining=keep.Sum(s=>s.Volume);
                    var reading=new CutReading{piece=sheet.root.name+"/附着失效/"+anchor.seat.piece.Id,
                        removedM3=loss,remainingM3=remaining,
                        point=new[]{front.x,front.y,front.z},
                        conservationErrorM3=Mathf.Abs(sheet.solids.Sum(s=>s.Volume)-remaining-loss)};
                    sheet.solids=keep;
                    ReleaseSheetChip(sheet,removed,sheet.paintNormal,1,reading);
                    reading.elapsedMs=(float)((System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000d/System.Diagnostics.Stopwatch.Frequency);
                    SupportCuts.Add(reading);
                    last=reading;
                }
                bool dropped=false;
                if(sheet.checkSheetAttachment&&sheet.peeledAnchors.Count==0){
                    int before=SupportCuts.Count;
                    dropped=ReleaseUnattachedIslands(sheet);
                    if(sheet.free)return;
                    if(dropped)last=SupportCuts[before];
                    sheet.checkSheetAttachment=false;
                }
                if(last==null&&!dropped)return;
                long redraw=System.Diagnostics.Stopwatch.GetTimestamp();
                RenderFlatPlaster(sheet);
                last.elapsedMs+=(float)((System.Diagnostics.Stopwatch.GetTimestamp()-redraw)*1000d/System.Diagnostics.Stopwatch.Frequency);
            }

            static Vector3 RearAnchorPoint(Cell sheet,Anchor anchor)
            {
                var rear=sheet.root.InverseTransformPoint(anchor.rest);
                rear.z=sheet.paintEnvelope.Points.Max(p=>p.z)-.001f;
                return rear;
            }

            static bool AnchorAtRest(Anchor a)
            {
                var support=a.seat;
                return !support.piece.Group&&support.piece.T.gameObject.activeInHierarchy&&
                    SamePlasterMotion(a.rest,support.change.MultiplyPoint3x4(a.rest))&&
                    (support.spall==null||support.spall.Any(s=>s.Contains(a.local+support.piece.Cell.Centre,.002f)));
            }

            void RetireUnbondedSheet(Cell sheet)
            {
                // The old surface disappears this step. Geometry is kept only as falling pieces.
                var remaining=sheet.solids;
                sheet.solids=new();
                sheet.peeledAnchors.Clear();
                sheet.checkSheetAttachment=false;
                sheet.Detach(Vector3.zero);
                RenderFlatPlaster(sheet);
                if(remaining.Count==0)return;
                var chunks=new List<List<PowerWall.Cell>>{remaining};
                foreach(var axis in new[]{new Vector3(1,.29f,.08f).normalized,new Vector3(-.32f,1,.11f).normalized,
                    new Vector3(1,-.31f,-.13f).normalized}){
                    var pieces=new List<List<PowerWall.Cell>>();
                    foreach(var chunk in chunks){
                        var centre=chunk.Aggregate(Vector3.zero,(p,s)=>p+s.Centre*s.Volume)/chunk.Sum(s=>s.Volume);
                        var below=new List<PowerWall.Cell>();
                        var above=new List<PowerWall.Cell>();
                        foreach(var solid in chunk){
                            float plane=Vector3.Dot(axis,centre);
                            var a=PeelCap(solid,axis,plane);
                            var b=PeelCap(solid,-axis,-plane);
                            if(a!=null)below.Add(a);
                            if(b!=null)above.Add(b);
                        }
                        if(below.Count>0)pieces.Add(below);
                        if(above.Count>0)pieces.Add(above);
                    }
                    chunks=pieces;
                }
                foreach(var chunk in chunks)ReleaseUnsupported(sheet,chunk,"整体失粘");
            }

            static PowerWall.Cell PeelCap(PowerWall.Cell solid,Vector3 normal,float plane)
            {
                var faces=PowerWall.Clip(solid.Faces.ToList(),normal,plane,InteriorFace);
                if(faces.Count<4)return null;
                var child=new PowerWall.Cell{Faces=faces.ToArray()};
                PowerWall.Measure(child);
                return child.Volume>2e-8f?child:null;
            }

            bool ReleaseUnattachedIslands(Cell sheet)
            {
                var solids=sheet.solids.ToArray();
                var bounds=solids.Select(CellBounds).ToArray();
                var anchored=new HashSet<int>();
                var queue=new Queue<int>();
                foreach(var a in sheet.anchors){
                    if(a.lost)continue;
                    var point=RearAnchorPoint(sheet,a);
                    for(int i=0;i<solids.Length;i++)
                        if(!anchored.Contains(i)&&bounds[i].Contains(point)&&solids[i].Contains(point,.0001f)&&anchored.Add(i))queue.Enqueue(i);
                }
                while(queue.Count!=0){
                    int front=queue.Dequeue();
                    var nearby=bounds[front];nearby.Expand(.0002f);
                    for(int i=0;i<solids.Length;i++)
                        if(!anchored.Contains(i)&&nearby.Intersects(bounds[i])&&ShareUncutFace(solids[front],solids[i])&&anchored.Add(i))queue.Enqueue(i);
                }
                if(anchored.Count==solids.Length)return false;
                if(anchored.Count==0){
                    RetireUnbondedSheet(sheet);
                    return true;
                }
                sheet.solids=solids.Where((s,i)=>anchored.Contains(i)).ToList();
                foreach(var fragment in solids.Where((s,i)=>!anchored.Contains(i)))ReleaseUnsupported(sheet,new(){fragment},"孤立断片");
                return true;
            }

            static bool ShareUncutFace(PowerWall.Cell a,PowerWall.Cell b)
            {
                foreach(var f in a.Faces){
                    if(f.Other!=InteriorFace)continue;
                    if(!b.Faces.Any(g=>Vector3.Dot(g.Normal,f.Normal)<-.99999f&&
                        Mathf.Abs(Vector3.Dot(f.Normal,g.Loop[0]-f.Loop[0]))<.00012f))continue;
                    var polygon=f.Loop.ToList();
                    foreach(var boundary in b.Faces){
                        var kept=new List<Vector3>();
                        for(int j=0;j<polygon.Count;j++){
                            var p=polygon[j];var q=polygon[(j+1)%polygon.Count];
                            float dp=Vector3.Dot(boundary.Normal,p-boundary.Loop[0])-.00002f;
                            float dq=Vector3.Dot(boundary.Normal,q-boundary.Loop[0])-.00002f;
                            if(dp<=0)kept.Add(p);
                            if((dp<0)!=(dq<0))kept.Add(Vector3.LerpUnclamped(p,q,dp/(dp-dq)));
                        }
                        polygon=kept;
                        if(polygon.Count<3)break;
                    }
                    var twice=Vector3.zero;
                    for(int j=1;j+1<polygon.Count;j++)twice+=Vector3.Cross(polygon[j]-polygon[0],polygon[j+1]-polygon[0]);
                    if(twice.sqrMagnitude>4e-10f)return true;
                }
                return false;
            }

            void ReleaseUnsupported(Cell sheet,List<PowerWall.Cell> solids,string reason)
            {
                float volume=solids.Sum(s=>s.Volume);
                var point=sheet.root.TransformPoint(solids[0].Centre);
                var reading=new CutReading{piece=sheet.root.name+"/"+reason,removedM3=volume,remainingM3=sheet.solids.Sum(s=>s.Volume),
                    point=new[]{point.x,point.y,point.z}};
                ReleaseSheetChip(sheet,solids,sheet.paintNormal,1,reading);
                SupportCuts.Add(reading);
            }

            Transform ReleaseSheetChip(Cell sheet,List<PowerWall.Cell> removed,Vector3 normal,int force,CutReading reading)
            {
                foreach(var face in removed.SelectMany(s=>s.Faces).Where(f=>Vector3.Dot(f.Normal,normal)>.999f)){
                    reading.frontCorners=Math.Max(reading.frontCorners,face.Loop.Length);
                    if(face.Loop.Length!=4)continue;
                    bool axisAligned=true;
                    for(int i=0;i<face.Loop.Length;i++){
                        var edge=face.Loop[(i+1)%face.Loop.Length]-face.Loop[i];
                        if(Mathf.Min(Mathf.Abs(edge.x),Mathf.Abs(edge.y))>.0002f)axisAligned=false;
                    }
                    reading.rectangular|=axisAligned;
                }
                var outward=sheet.root.TransformDirection(normal);
                if(sheet.peeledAnchors==null)
                    return ReleaseChip(sheet,removed.OrderByDescending(s=>s.Volume).First(),outward,force,reading);
                var centre=removed.Aggregate(Vector3.zero,(at,solid)=>at+solid.Centre*solid.Volume)/reading.removedM3;
                return ReleaseChip(sheet,removed,centre,outward,force,reading);
            }

            void RenderFlatPlaster(Cell panel)
            {
                ClearMountedFaces(panel);
                if(panel.solids.Count>0)Surface(panel,SolidMesh(panel.solids,Vector3.zero),new[]{panel.skin,panel.cut});
                UpdateVehicleHulls(panel);
            }

            void ClearMountedFaces(Cell panel)
            {
                foreach(var face in panel.faces){
                    face.renderer.enabled=false;
                    var mesh=face.renderer.GetComponent<MeshFilter>().sharedMesh;
                    ownedMeshes.Remove(mesh);
                    UnityEngine.Object.Destroy(mesh);
                    UnityEngine.Object.Destroy(face.renderer.gameObject);
                }
                panel.faces.Clear();
            }

            public bool OccupiesRay(Ray ray,float distance)=>cells.Any(c=>!c.free&&EnterRemaining(c,
                new Ray(c.root.InverseTransformPoint(ray.origin),c.root.InverseTransformDirection(ray.direction)),distance,out _,out _));
        }
    }
}
