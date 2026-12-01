#if LIGHTHOUSE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        string lighthousePlasterRevision, lighthousePlasterLockSha;
        const string CorniceMaterial="material-lab/plaster/thick";

        // Both ordinary entries use the same material selection before the first simulation step.
        // Keep the archived revision accessible through a different immutable lock.
        void LoadLighthousePlasterLock()
        {
            var requested=GetHouseArg(Environment.GetCommandLineArgs(),"--lighthouse-material-lock");
            var path=Path.GetFullPath(Path.Combine(Application.dataPath,"..",requested??Path.Combine("plaster-revisions","active.json")));
            var bytes=File.ReadAllBytes(path);
            var json=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            if((string)json["schema"]=="material-lab.thick-plaster-selection.v1"){
                var filename=(string)json["file"];
                HouseRequire(filename=="material-rim-r1.json" || filename=="material-local-r1.json",
                    "Unregistered plaster selection in "+path);
                path=Path.Combine(Path.GetDirectoryName(path),filename);
                bytes=File.ReadAllBytes(path);
                json=JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            }
            HouseRequire((string)json["schema"]=="material-lab.thick-plaster-lock.v1" &&
                (string)json["material"]==CorniceMaterial,"Invalid thick plaster material lock: "+path);
            lighthousePlasterRevision=(string)json["revision"];
            plasterRim=lighthousePlasterRevision switch {
                "local-r1"=>false,
                "rim-r1"=>true,
                _=>throw new InvalidDataException("Unregistered thick plaster revision: "+lighthousePlasterRevision)
            };
            using var hash=SHA256.Create();
            lighthousePlasterLockSha=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");
        }

        sealed partial class PlasterVolume
        {
            internal Cell CornicePart=>cells.Single();

            internal static PlasterVolume WindowCornice(Transform parent,ConcreteWallRuntime backing,Vector3 faceCentre,
                Material skin,Material cut)
            {
                var art=new PlasterVolume(parent,new[]{backing}){cutsAcrossNeighbors=true};
                // A single convex plaster moulding with a bevel on the exposed lower edge.
                // Rear four samples lie directly on the concrete; the bulk uses the ordinary solid cutter.
                const float halfWidth=.34f,halfDepth=.118f;
                var centre=faceCentre+Vector3.back*halfDepth;
                var grips=new List<Vector3>();
                foreach(float x in new[]{-.253f,.253f})foreach(float y in new[]{-.062f,.062f})
                    grips.Add(new Vector3(x,y,halfDepth));
                var part=art.NewCell("共用窗楣石膏",centre,false,null,grips.ToArray());
                for(int i=0;i<grips.Count;i++)
                    HouseRequire(Vector3.Distance(part.anchors[i].rest,centre+grips[i])<.008f,
                        $"Cornice {backing.name}: no backing within 8 mm at anchor {i}");
                var profile=new[]{new Vector2(-.105f,halfDepth),new Vector2(-.105f,-.076f),
                    new Vector2(-.068f,-halfDepth),new Vector2(.083f,-halfDepth),
                    new Vector2(.105f,-.088f),new Vector2(.105f,halfDepth)};
                var points=from x in new[]{-halfWidth,halfWidth} from yz in profile select new Vector3(x,yz.x,yz.y);
                part.solids=new(){Convex(points.ToArray())};
                part.skin=skin;part.cut=cut;
                art.RenderFlatPlaster(part);
                return art;
            }
        }
    }
}
#endif
