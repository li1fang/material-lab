using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed class Aperture { public float center,width; public int sillCourses; }
        sealed class FacadePlan {
            public string schema, units;
            public float frontZ, backZ, bayWidth, sideX, wallDepth, wallHeight, roofBottom, sillProjection;
            public Aperture window,door;
        }
        FacadePlan facade;
        readonly List<SkinTile> finish = new();
        readonly Dictionary<string,int[]> omitted = new();
        readonly Dictionary<string,ConcreteWallRuntime> headers = new();
        Mesh coatBox;
        Material lime,trim;
        bool showFinish;
        bool brickField;
        string finishMode;
        Transform coatRoot;

        void ReadFacadeSchedule()
        {
            facade=JsonConvert.DeserializeObject<FacadePlan>(File.ReadAllText(Path.Combine(Application.dataPath,"..","facade.json")));
            HouseRequire(facade.schema=="material-lab.house-facade.v1" && facade.units=="m" &&
                Mathf.Abs(facade.bayWidth-3.52f)<.0001f && facade.backZ>facade.frontZ && facade.door.sillCourses==0 &&
                facade.window.sillCourses>0 && facade.roofBottom>facade.wallHeight,"Invalid façade dimensions");
            float half=facade.bayWidth/2,mid=(facade.frontZ+facade.backZ)/2;
            HouseWall Wall(string id,float x,float z,float yaw=0)=>new HouseWall{id=id,x=x,z=z,yaw=yaw,width=facade.bayWidth,height=facade.wallHeight,depth=facade.wallDepth};
            connectionLayout.masonry=new[]{Wall("front-s",-half,facade.frontZ),Wall("door-s",half,facade.frontZ),
                Wall("west-s",-facade.sideX,mid,90),Wall("east-s",facade.sideX,mid,90),
                Wall("rear-west",-half,facade.backZ),Wall("rear-east",half,facade.backZ)};
        }

        void SetUpFacade(InstalledHouse h,string[] args)
        {
            finishMode=GetHouseArg(args,"--facade-finish")??"plaster";
            beamMode=GetHouseArg(args,"--beam-mode")??"legacy";
            brickField=Array.IndexOf(args,"--brick-plaster")>=0;
            fullPlaster=Array.IndexOf(args,"--plaster-gallery")>=0;
            HouseRequire(beamMode=="legacy" || beamMode=="adhesion" || beamMode=="cracks","Unknown plaster comparison");
            HouseRequire(finishMode=="plaster" || finishMode=="bare","Unknown façade finish");
            coatRoot=new GameObject("外饰面").transform;
            coatRoot.SetParent(h.root,false);
            coatBox=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            HouseRequire(coatBox!=null,"Missing renderer cube mesh");
            lime=Paint("E0CEAE");trim=Paint("A7B6A4");
            foreach(var w in h.walls){
                Aperture aperture=w==h.Front?facade.window:w.name=="door-s"?facade.door:null;
                if(aperture!=null)omitted.Add(w.name,w.Wall.FormSoftMasonryOpening(aperture.center,aperture.width,aperture.sillCourses));
                int face=w.name=="west-s"||w.name=="front-s"||w.name=="door-s"?-1:1;
                if(brickField && finishMode=="plaster"){
                    var coat=new BeamSheet(w,"cracks",coatRoot,lime,fullPlaster);
                    beamSheets.Add(w.Wall,coat);
                    coat.BuildField(facade.bayWidth,facade.wallHeight,facade.wallDepth,face,aperture,finish);
                }
                AddBrickFinish(w,aperture,face);
                var cap=ConcretePiece(h,w.name+"/head",w.transform.position+Vector3.up*(facade.wallHeight+.001f),
                    w.transform.rotation,new Vector3(facade.bayWidth,facade.roofBottom-facade.wallHeight-.008f,facade.wallDepth),true);
                headers.Add(w.name,cap);
                if((aperture!=null||fullPlaster) && finishMode!="bare")beamSheets.Add(cap.Wall,new BeamSheet(cap,beamMode,coatRoot,trim,fullPlaster));
                if(beamMode=="cracks" && beamSheets.TryGetValue(cap.Wall,out var sheet))
                    sheet.BuildField(facade.bayWidth,facade.roofBottom-facade.wallHeight-.008f,facade.wallDepth,fullPlaster?face:-1,null,fullPlaster?finish:null);
                else CoatConcrete(cap,face,facade.bayWidth,facade.roofBottom-facade.wallHeight-.008f);
                if(aperture!=null){
                    int sections=Mathf.CeilToInt(aperture.width/.45f);
                    for(int i=0;i<sections;i++){
                        float segmentWidth=aperture.width/sections,x=aperture.center-aperture.width/2+(i+.5f)*segmentWidth;
                        var anchor=NearestPart(cap,new Vector3(x,0,0));
                        Skin(cap,new Vector3(x,-.006f,0),new Vector3(segmentWidth,.012f,facade.wallDepth),Vector3.down,trim,new[]{anchor},"soffit");
                        Skin(cap,new Vector3(x,.047f,face*(facade.wallDepth/2+.021f)),new Vector3(segmentWidth,.094f,.042f),Vector3.forward*face,trim,new[]{anchor},"head-trim");
                    }
                }
            }
            float end=facade.sideX+facade.wallDepth/2, width=end-facade.bayWidth;
            foreach(float z in new[]{facade.frontZ,facade.backZ})foreach(int sign in new[]{-1,1}){
                var at=h.root.TransformPoint(new Vector3(sign*(end-width/2),0,z));
                var corner=ConcretePiece(h,$"corner/{z}/{sign}",at,h.root.rotation,new Vector3(width,facade.roofBottom-.008f,facade.wallDepth),false);
                int facing=z==facade.frontZ?-1:1;
                if(fullPlaster&&finishMode!="bare"){
                    var sheet=new BeamSheet(corner,"cracks",coatRoot,trim,true);beamSheets.Add(corner.Wall,sheet);
                    sheet.BuildField(width,facade.roofBottom-.008f,facade.wallDepth,facing,null,finish);
                }else CoatConcrete(corner,facing,width,facade.roofBottom-.008f);
            }
            if(fullPlaster)MountGallery(h,GetHouseArg(args,"--material-proof"));
            showFinish=finishMode=="plaster";
            coatRoot.gameObject.SetActive(showFinish);
            firstPerson=true;walker.ShowPrototype(false);
            walker.Warp(h.root.TransformPoint(new Vector3(-.25f,.04f,-4.7f)));
            pitch=0;Look();Physics.SyncTransforms();
            Debug.Log($"FACADE_READY mode={finishMode} windows=1 doors=1 skin={finish.Count}");
        }

        ConcreteWallRuntime ConcretePiece(InstalledHouse h,string id,Vector3 at,Quaternion rotation,Vector3 size,bool bearing)
        {
            var go=new GameObject(id);go.transform.SetParent(h.root,false);
            var r=go.AddComponent<ConcreteWallRuntime>();
            r.Mount(at,rotation,0,shader,Specimen.Fill.Concrete,concreteDimensions:size);
            if(bearing)r.Wall.ReleaseWholeConcretePanel();
            HouseRequire(r.Wall.Pieces.All(p=>r.Targets.TryGetValue(p.Hull,out var bound)&&bound==p),id+" lost concrete receiver");
            fixtures.Add(r);return r;
        }

        void CoatConcrete(ConcreteWallRuntime cap,int face,float width,float height)
        {
            int cols=Mathf.CeilToInt(width/.60f),rows=Mathf.CeilToInt(height/.48f);
            for(int row=0;row<rows;row++)for(int col=0;col<cols;col++){
                var center=new Vector3(width*((col+.5f)/cols-.5f),height*(row+.5f)/rows,face*(facade.wallDepth/2+.006f));
                var anchor=NearestPart(cap,center);
                Skin(cap,center,new Vector3(width/cols,height/rows,.012f),face*Vector3.forward,trim,new[]{anchor},"band");
            }
        }

        static Specimen.Piece NearestPart(ConcreteWallRuntime wall,Vector3 center)
        {
            var point=wall.transform.TransformPoint(center);
            return wall.Targets.OrderBy(b=>(b.Key.ClosestPoint(point)-point).sqrMagnitude).First().Value;
        }

        void AddBrickFinish(ConcreteWallRuntime w,Aperture aperture,int face)
        {
            var units=w.Wall.Pieces.Select(p=>p.Brick).Distinct().ToArray();
            var byRow=units.GroupBy(u=>u.Row).OrderBy(g=>g.Key).Select(g=>g.OrderBy(u=>u.Rest.center.x).ToArray()).ToArray();
            for(int row=0;row<byRow.Length;row++){
                var course=byRow[row];
                for(int c=0;c<course.Length;c++){
                    var u=course[c];var b=u.Rest;
                    var hosts=new[]{u.Left,u.Right};
                    float left=b.min.x,right=b.max.x;
                    if(c>0 && left-course[c-1].Rest.max.x<.035f)left=(left+course[c-1].Rest.max.x)*.5f;
                    if(c+1<course.Length && course[c+1].Rest.min.x-right<.035f)right=(right+course[c+1].Rest.min.x)*.5f;
                    float bottom=row*.245f,top=row+1==byRow.Length?facade.wallHeight:(row+1)*.245f;
                    var p=new Vector3((left+right)/2,(top+bottom)/2,face*(facade.wallDepth/2+.006f));
                    if(!brickField)Skin(w,p,new Vector3(right-left,top-bottom,.012f),Vector3.forward*face,lime,hosts,"face");
                    if(aperture==null)continue;
                    if(row>=aperture.sillCourses){
                        bool leftJamb=c+1<course.Length && course[c+1].Rest.min.x-b.max.x>.10f;
                        bool rightJamb=c>0 && b.min.x-course[c-1].Rest.max.x>.10f;
                        if(leftJamb||rightJamb){
                            float dir=leftJamb?1:-1;
                            float edge=leftJamb?right:left;
                            Skin(w,new Vector3(edge+dir*.006f,p.y,0),
                                new Vector3(.012f,top-bottom,facade.wallDepth),Vector3.right*dir,trim,hosts,"reveal");
                            Skin(w,new Vector3(edge-dir*.042f,p.y,face*(facade.wallDepth/2+.021f)),
                                new Vector3(.084f,top-bottom,.042f),Vector3.forward*face,trim,hosts,"jamb-trim");
                        }
                    }
                    if(row+1!=aperture.sillCourses)continue;
                    var above=byRow[row+1];
                    float lo=above.Where(v=>v.Rest.center.x<0).Max(v=>v.Rest.max.x);
                    float hi=above.Where(v=>v.Rest.center.x>0).Min(v=>v.Rest.min.x);
                    float x0=Mathf.Max(left,lo),x1=Mathf.Min(right,hi);
                    if(x1-x0>.005f)
                        Skin(w,new Vector3((x0+x1)/2,top+.016f,face*facade.sillProjection/2),
                            new Vector3(x1-x0,.032f,facade.wallDepth+facade.sillProjection),brickField?Vector3.up:Vector3.forward*face,trim,hosts,"sill");
                }
            }
        }

        void Skin(ConcreteWallRuntime w,Vector3 center,Vector3 size,Vector3 normal,Material mat,Specimen.Piece[] anchors,string role)
        {
            if(finishMode=="bare")return;
            if(fullPlaster){beamSheets[w.Wall].CoverBox(center,size,normal,mat,role,finish);return;}
            var go=new GameObject(w.name+"/"+role+"/"+finish.Count);
            var pos=w.transform.TransformPoint(center);
            var t=go.transform;t.SetParent(coatRoot,false);t.SetPositionAndRotation(pos,w.transform.rotation);t.localScale=size;
            go.AddComponent<MeshFilter>().sharedMesh=coatBox;go.AddComponent<MeshRenderer>().sharedMaterial=mat;
            finish.Add(new SkinTile{mesh=t,supports=anchors,initial=pos,reference=anchors.Select(a=>a.T.position).ToArray(),outward=w.transform.TransformDirection(normal)});
            if(beamSheets.TryGetValue(w.Wall,out var sheet))sheet.RegisterBox(finish[finish.Count-1],center,size,normal);
        }
        void StepFacade()
        {
            glassPane?.LoseUnsupported();
            // Keep tracking the actual supports when the finish is hidden for comparison.
            foreach(var tile in finish)tile.Step(connectionStep);
            foreach(var sheet in beamSheets.Values)sheet.Step(connectionStep);
            foreach(var brick in extraBrick)brick.Wall.SettleMasonry(Time.fixedDeltaTime,FixtureTime,vehicle.Driving?vehicle.Pushing:walker.WantsPush);
            foreach(var sculpture in sculptures){
                sculpture.Step();
                long start=materialTimings!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
                if(materialNext)sculpture.AnimateChips(Time.fixedDeltaTime,connectionStep,
                    (cut,p)=>PostMaterialCue("石膏","落地",cut.piece,p,Vector3.up,cut.landingSpeed,cut.removedM3,"场地地面"));
                materialTimings?.RecordDebris(start);
            }
            if(materialNext){StepBearingGallery(Time.fixedDeltaTime);StepBearingReplay();StepMaterialFeedback();}
        }
        void DrawFacade()
        {
            GUI.Box(new Rect(12,12,595,57),$"开窗小屋  ·  {(showFinish?"石膏外立面":"裸结构")}     小球 {power}/10");
            GUI.Label(new Rect(26,40,565,25),"WASD 走动    右键转向    左键敲击    滚轮调力    R 重来");
            if(fullPlaster)GalleryNav();
            if(materialNext){BearingControls();LiveBearingControls();MaterialFeedbackControls();}
            if(finish.Count>0 && GUI.Button(new Rect(12,76,154,34),showFinish?"查看同屋裸结构":"显示现存石膏")){
                showFinish=!showFinish;coatRoot.gameObject.SetActive(showFinish);
            }
        }
    }
}

