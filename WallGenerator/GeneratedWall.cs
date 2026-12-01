using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        // Mount before the factory discovers impact, plaster and audio receivers.
        void MountRequestedWall(string[] args)
        {
            string file=GetHouseArg(args,"--generated-wall");
            if(file==null)return;
            var design=JObject.Parse(File.ReadAllText(file));
            if ((string)design["schema"] == "material-lab.wall-layout/v1") { MountLayout(design,args); return; }
            string id=(string)design["id"],core=(string)design["core"];
            bool brick=core=="s-brick",reinforced=core=="reinforced-concrete";
            HouseRequire((string)design["schema"]=="material-lab.wall/v1" &&
                (brick||reinforced||core=="concrete"),"Unknown wall recipe or material");
            var size=design["sizeM"]==null?FlatWallSize:Triple(design["sizeM"].ToObject<float[]>());
            // Keep the generated bay beyond the existing coupons, on the factory's real ground.
            var at=new Vector3(-13,0,29);
            var wall=GalleryCore(id,at,0,size,brick,reinforced);
            wall.Wall.Root.name=id;
            var opening=design["opening"];
            float middle=0,clear=0;
            int sill=0;
            ConcreteWallRuntime lintel=null;
            if(opening!=null){
                middle=(float?)opening["centerM"]??0;
                clear=(float)opening["widthM"];
                sill=(int)opening["sillCourses"];
                wall.Wall.FormSoftMasonryOpening(middle,clear,sill);
                if(opening["lintelHeightM"]!=null){
                    var height=(float)opening["lintelHeightM"];
                    lintel=GalleryCore(id+"/lintel",at+Vector3.up*(size.y+.001f),0,
                        new Vector3(size.x,height,size.z),false,concreteCellPitch:.29f);
                    lintel.Wall.ReleaseWholeConcretePanel();
                }
            }
            Physics.SyncTransforms();
            var front=LayerSolidBounds(wall);
            ConcreteWallRuntime rear=null;
            float? gap=null;
            if(design["backing"] is JObject backing){
                MountFixture(at,Specimen.Fill.Concrete);
                rear=fixtures.Last();rear.name=id+"/back";rear.Wall.Root.name=rear.name;
                ObserveCompressionFeedback(rear);
                rear.transform.position+=Vector3.forward*(front.max.z+(float)backing["gapM"]-LayerSolidBounds(rear).min.z);
                Physics.SyncTransforms();
                gap=LayerSolidBounds(rear).min.z-front.max.z;
            }
            float skin=(float?)design["plasterM"]??0;
            PlasterVolume coat=null;
            if(skin>0){
                float face=BackingFaceAt(wall,at+new Vector3(.11f,size.y*.45f,-.8f));
                coat=PlasterVolume.BondedWall(coatRoot,wall,at,face,size,skin,lime,Paint("C1AA85"),false);
                sculptures.Add(coat);
            }
            galleryStops.Add((id,at+new Vector3(0,.04f,-3.8f),0));
            string output=GetHouseArg(args,"--wall-measure");
            if(output!=null)accessProof=true;
            StartCoroutine(FinishGeneratedWallMount());
            IEnumerator FinishGeneratedWallMount(){
                yield return null; // Ordinary factory setup registers all the new fixtures first.
                try{Finish();}catch(Exception ex){RejectVillage(ex);}
            }
            void Finish(){
                GalleryGo(galleryStops.Count-1);
                Physics.SyncTransforms();
                Debug.Log("WALL_GENERATOR_READY "+id);
                if(output==null)return;
                villageOutput=output;
                Directory.CreateDirectory(villageOutput);
                accessProof=true;
                bool receiver=wall.Wall.Pieces.All(p=>p.Hull&&p.Hull.enabled&&wall.Targets.TryGetValue(p.Hull,out var owner)&&owner==p);
                int rods=reinforced?wall.Wall.Pieces.Sum(p=>wall.Wall.LiveBars(p)):0;
                // LiveBars counts at both ends of a shared connection.
                bool clearOpening=true;
                float? measuredClearWidth=null;
                if(opening!=null){
                    // A staggered brick joint can give one course extra clearance.
                    // Measure the shared clear rectangle across all open courses.
                    float leftEdge=float.NegativeInfinity,rightEdge=float.PositiveInfinity;
                    var courses=wall.Wall.Pieces.Select(p=>p.Brick).GroupBy(b=>b.Row).Where(row=>row.Key>=sill);
                    foreach(var row in courses){
                        var centre=at+new Vector3(middle,row.First().Rest.center.y,0);
                        bool Jamb(Vector3 direction,out RaycastHit jamb){
                            return Physics.Raycast(centre,direction,out jamb,size.x)&&wall.Targets.ContainsKey(jamb.collider);
                        }
                        if(!Jamb(Vector3.left,out var left)||!Jamb(Vector3.right,out var right)){
                            clearOpening=false;
                            break;
                        }
                        leftEdge=Mathf.Max(leftEdge,left.point.x);
                        rightEdge=Mathf.Min(rightEdge,right.point.x);
                    }
                    if(clearOpening&&rightEdge>leftEdge)measuredClearWidth=rightEdge-leftEdge;
                    clearOpening=measuredClearWidth.HasValue&&Mathf.Abs(measuredClearWidth.Value-clear)<.012f;
                    for(int i=-1;i<=1;i++){
                        var ray=new Ray(at+new Vector3(middle+i*clear*.4f,size.y-.10f,-1),Vector3.forward);
                        if(Physics.RaycastAll(ray,2).Any(h=>wall.Targets.ContainsKey(h.collider)))clearOpening=false;
                    }
                }
                // Exercise the same ball input as a mouse click. Target solid masonry beside any opening.
                float sampleX=opening==null?.11f:(middle>=0?-size.x*.45f:size.x*.45f);
                var aim=new Ray(at+new Vector3(sampleX,size.y*.48f,-.9f),Vector3.forward);
                var frontHit=Physics.Raycast(aim,out var hit,2)&&wall.Targets.ContainsKey(hit.collider);
                float? plasterThickness=coat?.Bounds.size.z;
                float? bondGap=coat==null?null:(float?)(front.min.z-coat.Bounds.max.z);
                for(int shot=0;shot<3;shot++){
                    AimAction(aim,shot==0?1:8,0);
                    for(int i=0;i<26;i++)NextStep();
                }
                int hits=contacts.Count(c=>c.target==id);
                bool lintelMounted=lintel!=null && lintel.Targets.Count>0 && lintel.Wall.Pieces.Any(p=>p.Group);
                bool passed=receiver&&frontHit&&hits>0&&clearOpening&&(front.size-size).magnitude<.004f
                    && (!brick||(wall.ReceivesMaterialSteps&&wall.Wall.CueSurface!=null&&wall.Wall.MasonryPoseObstacle==vehicle.ChassisCollider))
                    && (!reinforced||rods>0)
                    && (lintel==null||lintelMounted)
                    && (rear==null||(Mathf.Abs(gap.Value-(float)design["backing"]["gapM"])<.0002f&&rear.Targets.Count>0))
                    && (coat==null||(coat.Cuts.Count>0&&Mathf.Abs(plasterThickness.Value-skin)<.001f&&Mathf.Abs(bondGap.Value)<.001f));
                NextReport(new{passed,id,core,physicsSizeM=LighthouseXYZ(front.size),colliders=wall.Targets.Count,
                    concreteMaterial=wall.Wall.IsConcrete,brickMaterial=brick?SoftMasonryMaterial.Id:null,
                    brickSelfWeight=brick&&wall.ReceivesMaterialSteps,rodEndpoints=rods,openingClear=clearOpening,
                    clearWidthM=measuredClearWidth,hasPhysicalLintel=lintelMounted,
                    gapM=gap,backShapes=rear?.Targets.Count,plasterM=plasterThickness,plasterBondGapM=bondGap,
                    plasterCuts=coat?.Cuts.Count,ballHits=hits});
                Application.Quit(passed?0:1);
            }
        }
    }
}
