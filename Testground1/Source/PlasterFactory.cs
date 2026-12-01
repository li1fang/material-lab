using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Newtonsoft.Json;
using MaterialDestruction.Campus;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool fullPlaster,factoryPlaster,materialNext;
        readonly List<ConcreteWallRuntime> coupons=new();
        readonly List<ConcreteWallRuntime> extraBrick=new();
        readonly List<PlasterVolume> sculptures=new();
        readonly List<(string label,Vector3 feet,float yaw)> galleryStops=new();
        sealed class CupRecipe {public float height,coreWidth;public float[] radii;public int sectors,bands;}
        sealed class SculptureRecipe {public float scale,brickYaw;public float[] brickCentre,concreteCentre,concreteSize;}
        sealed class GalleryRecipe {public string schema,units;public CupRecipe cup;public SculptureRecipe sculpture;}
        static Vector3 Triple(float[] values)=>new Vector3(values[0],values[1],values[2]);
        ConcreteWallRuntime GalleryCore(string id,Vector3 position,float angle,Vector3 size,bool brick,bool steel=false,float? concreteCellPitch=null){
            var go=new GameObject(id);go.transform.SetParent(field,true);
            var wall=go.AddComponent<ConcreteWallRuntime>();
            if(brick){
                wall.Mount(position,Quaternion.Euler(0,angle,0),0,shader,Specimen.Fill.Masonry,new CampusKit(),Specimen.MasonryForm.SoftWall);
                SoftMasonryMaterial.CheckSingleModule(wall);
                extraBrick.Add(wall);
            }else{
                wall.Mount(position,Quaternion.Euler(0,angle,0),0,shader,steel?Specimen.Fill.Reinforced:Specimen.Fill.Concrete,
                    concreteDimensions:size,concreteCellPitch:concreteCellPitch);
                ObserveCompressionFeedback(wall);
            }
            fixtures.Add(wall);return wall;
        }
        void Coupons(Vector3 left){
            var size=new Vector3(3.52f,1.959f,.23f);
            for(int i=0;i<2;i++){
                var w=GalleryCore(i==0?"石膏试件-S砖":"石膏试件-素混凝土",left+Vector3.right*(4.35f*i),0,size,i==0);
                coupons.Add(w);
                if(finishMode=="bare")continue;
                var coat=new BeamSheet(w,"cracks",coatRoot,lime,true);
                beamSheets.Add(w.Wall,coat);
                coat.BuildField(size.x,size.y,size.z,-1,null,finish);
            }
            galleryStops.Add(("双试件",left+new Vector3(2.1f,.04f,-4.8f),0));
        }
        void StartPlasterFactory(string[] args){
            villageOutput=GetHouseArg(args,"--house-output");
            try{
                factoryPlaster=true;fullPlaster=true;finishMode="plaster";showFinish=true;brickField=true;beamMode="cracks";
                coatRoot=new GameObject("Testground 1 · 石膏标准试件").transform;
                lime=Paint("E0CEAE");trim=Paint("A7B6A4");
                vehicleWallTrial=false;vehicle.Driving=false;
                riderSeated=false;rider.Hide();walker.Capsule.gameObject.SetActive(true);
                if(Array.IndexOf(args,"--plaster-flat")>=0){
                    materialNext=true;
                    MountFlatPlaster(args);
                    RegisterBearingGallery(new Vector3(2f,0,-6.7f));
                    RegisterLiveBearing(new Vector3(12.5f,0,-6.7f),GetHouseArg(args,"--material-proof"));
                    if(Array.IndexOf(args,"--glass-pane")>=0)MountGlassTrial();
                    if(Array.IndexOf(args,"--plaster-curve")>=0)MountCurvedTrial();
                    bool suite=Array.IndexOf(args,"--material-suite")>=0;
                    if(suite)MountSolidOrnament();
#if LIGHTHOUSE
                    MountStandardLighthouseRim();
#endif
                    if(suite){MountFactoryCloseout();EnableVehiclePlasterContacts();EnableFactoryImpact();}
                    BeginMaterialFeedback();
                }else Coupons(new Vector3(-8,0,-6.7f));
                if(!flatPlaster&&Array.IndexOf(args,"--plaster-tank")>=0){
                    materialNext=true;
                    MountFactoryTank(args);
                    BeginMaterialFeedback();
                }
                power=1;
                if(bearingReplayAt<0){
                    int start=GetHouseArg(args,"--material-start") switch{
#if LIGHTHOUSE
                        "lighthouse-rim"=>lighthouseRimStop,
#endif
                        "gap"=>factoryGapStop,"flush"=>factoryGapStop-1,"cube"=>factoryCubeStop,"flat"=>0,"glass"=>glassStop,"curve"=>curveStop,"ornament"=>ornamentStop,
                        _=>ornamentStop>=0?ornamentStop:curveStop>=0?curveStop:glassStop>=0?glassStop:
                            flatPlaster&&Array.IndexOf(args,"--start-reinforced-bearing")>=0?reinforcedBearingStop:0};
                    HouseRequire(start>=0,"Missing Testground starting specimen");
                    GalleryGo(start);
                }
                Debug.Log($"PLASTER_FACTORY_READY views={galleryStops.Count} start={currentGalleryStop} power={power}");
                if(villageOutput!=null){accessProof=true;StartCoroutine(WitnessVillage());}
            }catch(Exception e){RejectVillage(e);}
        }
        bool plasterRim;
        GalleryRecipe ReadPlasterGallery(){
            var recipe=JsonConvert.DeserializeObject<GalleryRecipe>(File.ReadAllText(Path.Combine(Application.dataPath,"..","gallery.json")));
            HouseRequire(recipe.schema=="material-lab.plaster-gallery.v1" && recipe.units=="m" && recipe.cup.radii.Length==4 &&
                recipe.cup.sectors>=6 && recipe.cup.bands>=2,"Invalid plaster gallery recipe");
            return recipe;
        }
        void MountGallery(InstalledHouse h,string proof){
            materialNext=Array.IndexOf(Environment.GetCommandLineArgs(),"--material-next")>=0;
            plasterRim=materialNext&&Array.IndexOf(Environment.GetCommandLineArgs(),"--plaster-rim")>=0;
            var recipe=ReadPlasterGallery();
            var cup=recipe.cup;var model=recipe.sculpture;
            galleryStops.Add(("开窗小屋",h.root.position+new Vector3(-.25f,.04f,-4.7f),0));
            Coupons(h.root.position+new Vector3(7,0,.1f));
            var urn=h.root.position+new Vector3(7,0,-7);
            var core=GalleryCore("旋转体/素混凝土芯",urn,0,new Vector3(cup.coreWidth,cup.height,cup.coreWidth),false);
            var tank=h.root.position+new Vector3(16,0,-6);
            var brick=GalleryCore("雕塑/纵向S砖芯",tank+Triple(model.brickCentre),model.brickYaw,default,true);
            var concrete=GalleryCore("雕塑/混凝土芯",tank+Triple(model.concreteCentre),0,Triple(model.concreteSize),false);
            if(finishMode!="bare"){
                sculptures.Add(PlasterVolume.Revolve(coatRoot,urn,core,lime,Paint("B39C7D"),cup,materialNext,proof=="volume-coarse"));
                sculptures.Add(PlasterVolume.Tank(coatRoot,tank,new[]{brick,concrete},Paint("D6C4A7"),model.scale,materialNext));
            }
            galleryStops.Add(("旋转体",urn+new Vector3(0,.04f,-3.2f),0));
            galleryStops.Add(("石膏 T-34",tank+new Vector3(-7,.04f,-3.3f),64));
            if(materialNext){
                RegisterBearingGallery(h.root.position+new Vector3(-8,0,7));
                MountBearingGallery();
                RegisterLiveBearing(h.root.position+new Vector3(-9,0,-6),proof);
                foreach(var member in h.members.Values.Where(member=>member.Wall.IsConcrete))
                    ObserveCompressionFeedback(member);
            }
            BeginMaterialFeedback();
        }
        void GalleryGo(int id){
            if(id==bearingStart)MountBearingGallery();
            if(id==liveBearingStop||id==reinforcedBearingStop)MountLiveBearing(id==liveBearingStop?0:1);
            currentGalleryStop=id;
            var address=galleryStops[id];
            vehicle.Driving=false;walker.Capsule.gameObject.SetActive(true);walker.ShowPrototype(false);
            walker.Warp(address.feet);firstPerson=true;yaw=address.yaw;
            pitch=id==reinforcedBearingStop?13:0;
            Look();Physics.SyncTransforms();
        }
        void GalleryNav(){
            if(factoryCube!=null){DrawFactoryStops();return;}
            int column=0;
            for(int i=0;i<galleryStops.Count;i++){
                if(flatPlaster&&(i==bearingStart||i==reinforcedBearingStop))continue;
                string label=flatPlaster&&i==liveBearingStop?"混凝土承压":galleryStops[i].label;
                if(GUI.Button(new Rect(12+column++*116,119,110,30),label))GalleryGo(i);
            }
        }
        int currentGalleryStop;
        void DrawVillagePlaster(){
            GUI.skin.font=font;
            string title=currentGalleryStop==ornamentStop?"实心装饰柱":currentGalleryStop==curveStop?"厚石膏 · 旋转体":currentGalleryStop==glassStop?"单层玻璃 · 裸钢筋支承":flatPlaster?(flatTiles?"贴面石膏 · 12 格对照":"贴面石膏 · 连续体积")+"     左 混凝土    右 S 砖":factoryTank==null?"石膏试件     左 S 砖    右 素混凝土":"石膏试件与 T-34     外壳透传 · 芯材正常受击";
            if(factoryCube!=null && currentGalleryStop>=factoryGapStop-1)title=galleryStops[currentGalleryStop].label;
            GUI.Box(new Rect(12,12,640,59),$"Testground 1 · {title}     力度 {power}/10");
            if(ornamentStop>=0)GUI.Label(new Rect(665,24,Screen.width-673,28),"共用构建　"+materialSuiteBuild);
            GUI.Label(new Rect(27,41,610,23),"WASD 移动    右键转向    滚轮调力    左键轻敲    R 复位");
            GalleryNav();
            if(flatPlaster){BearingControls();LiveBearingControls();}
        }
    }
}
