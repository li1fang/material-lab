using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        readonly Dictionary<Bay,PlasterVolume> layerCoats=new();
        float layerCoatThickness;

        void ReadLayerRecipe()
        {
            var args=System.Environment.GetCommandLineArgs();
            layerCoatThickness=System.Array.IndexOf(args,"--layer-plaster")>=0?FlatPlasterThickness:0;
            string file=GetHouseArg(args,"--layer-recipe");
            if(file==null && factoryPlaster)file=Path.Combine(Application.dataPath,"..","wall-pair.json");
            if(file==null)return;
            var recipe=JObject.Parse(File.ReadAllText(file));
            float gap=(float)recipe["gapM"], coat=(float)recipe["plasterThicknessM"];
            if((string)recipe["schema"]!="material-lab.wall-pair.v1" || (string)recipe["units"]!="m"
                || (string)recipe["front"]!=SoftMasonryMaterial.Id || (string)recipe["back"]!="plain-concrete"
                || !float.IsFinite(gap)||gap<0||gap>.50f||!float.IsFinite(coat)
                || !(coat==0||coat>=.025f&&coat<=.08f))
                throw new InvalidDataException("Invalid wall-pair recipe, dimensions or materials: "+file);
            LayerGap=gap;
            layerCoatThickness=coat;
        }

        void CoatRecordedWall(Bay bay)
        {
            materialNext=true;
            var face=BackingFaceAt(bay.brick,bay.origin+new Vector3(.11f,.83f,-.70f));
            var coat=PlasterVolume.BondedWall(field,bay.brick,bay.origin,face,FlatWallSize,
                layerCoatThickness,Paint("E0CEAE"),Paint("C1AA85"),false);
            sculptures.Add(coat);
            layerCoats.Add(bay,coat);
        }

        void SaveRecordedCoating(string output)
        {
            if(layerCoats.Count==0)return;
            var rows=new List<object>();
            foreach(var pair in layerCoats){
                var bay=pair.Key;
                var coat=pair.Value;
                int exposed=0,covered=0;
                for(int row=0;row<8;row++)for(int col=0;col<15;col++){
                    var ray=new Ray(bay.origin+new Vector3((col-7)*.21f,.13f+row*.225f,-2),Vector3.forward);
                    if(!Physics.Raycast(ray,out var hit,2.85f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                            || !bay.back.Targets.ContainsKey(hit.collider))continue;
                    exposed++;
                    if(coat.OccupiesRay(ray,hit.distance))covered++;
                }
                rows.Add(new{bay.name,exposed,covered,directCuts=coat.Cuts.Count,adhesionCuts=coat.SupportCuts.Count,
                    firstShot=coat.Cuts.FirstOrDefault()?.shot,lastStep=tick,thicknessM=layerCoatThickness,
                    gapM=bay.measuredGap,measuredThicknessM=coat.Bounds.size.z});
            }
            File.WriteAllText(Path.Combine(output,"coating.json"),JsonConvert.SerializeObject(rows,Formatting.Indented));
        }

        void MeasureKitPair(string directory)
        {
            var bay=layerBays[3];
            var front=LayerSolidBounds(bay.brick);
            var rear=LayerSolidBounds(bay.back);
            bool mounted=layerCoats.TryGetValue(bay,out var coat);
            var ray=new Ray(bay.origin+new Vector3(.11f,.83f,-1),Vector3.forward);
            float backing=BackingFaceAt(bay.brick,ray.origin+Vector3.forward*.3f)-ray.origin.z;
            float trace=backing;
            PlasterVolume.Cell cell=null;
            if(mounted)coat.Query(ray,ref trace,ref cell);
            float skin=backing-trace;
            float gap=rear.min.z-front.max.z;
            bool passed=bay.brick.Wall.Pieces.Count==104 && bay.back.Wall.IsConcrete &&
                Mathf.Abs(gap-LayerGap)<.0001f && (cell!=null)==(layerCoatThickness>0) &&
                Mathf.Abs(skin-layerCoatThickness)<.0003f;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"witness.json"),JsonConvert.SerializeObject(new{
                passed,material=SoftMasonryMaterial.Id,halves=bay.brick.Wall.Pieces.Count,
                actualGapM=gap,actualSkinM=skin,frontShapes=bay.brick.Targets.Count,backShapes=bay.back.Targets.Count
            },Formatting.Indented));
            Application.Quit(passed?0:1);
        }
    }
}
