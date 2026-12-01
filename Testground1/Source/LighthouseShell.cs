using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaterialDestruction.Campus;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed class LighthousePart
        {
            public string id,material,paint;
            public float[] bottom,size;
            public float yaw,openingWidth;
            public int sillCourses;
            public bool mobile;
        }
        sealed class LighthousePlan
        {
            public string schema,units;
            public float[] origin;
            public LighthousePart[] parts;
        }
        sealed class LanternFrame
        {
            internal GlassPane pane;
            internal Transform foot,frame;
            internal Vector3 footOffset;
            internal Quaternion relativeRotation;
            internal void FollowDeck()
            {
                var position=foot.TransformPoint(footOffset);
                var rotation=foot.rotation*relativeRotation;
                if((position-frame.position).sqrMagnitude>1e-12f || Quaternion.Angle(rotation,frame.rotation)>.0001f)
                    frame.SetPositionAndRotation(position,rotation);
                pane.LoseUnsupported();
            }
        }

        Vector3 LighthouseDoor,LighthouseWindow,LighthouseSillTarget;
        Vector3 LighthouseWindowNormal=>Vector3.back;
        ConcreteWallRuntime lighthouseWindowWall;
        readonly Dictionary<string,ConcreteWallRuntime> lighthouseMembers=new();
        readonly List<ConcreteWallRuntime> lighthouseBricks=new();
        readonly List<LanternFrame> lighthouseGlass=new();
        readonly List<object> lighthouseInstalled=new();
        static float[] LighthouseXYZ(Vector3 pt)=>new[]{pt.x,pt.y,pt.z};

        void MountLighthouseShell()
        {
            string file=Path.Combine(Application.dataPath,"..","lighthouse.json");
            var plan=JsonConvert.DeserializeObject<LighthousePlan>(File.ReadAllText(file));
            HouseRequire(plan.schema=="material-lab.lighthouse-parts.v1" && plan.units=="m" && plan.origin?.Length==3 &&
                plan.parts?.Length>0 && plan.parts.Select(p=>p.id).Distinct().Count()==plan.parts.Length,"Invalid lighthouse CAD recipe");
            var origin=Triple(plan.origin);
            var masonryKit=new CampusKit();
            foreach(var part in plan.parts)
            {
                HouseRequire(part.size?.Length==3 && part.bottom?.Length==3 && part.id.StartsWith("lighthouse/",StringComparison.Ordinal)
                    && part.size.All(v=>v>0&&float.IsFinite(v)) && part.bottom.All(float.IsFinite),"Invalid CAD placement "+part.id);
                var pos=origin+Triple(part.bottom);
                var rot=Quaternion.Euler(0,part.yaw,0);
                var size=Triple(part.size);
                var host=new GameObject(part.id);
                host.transform.SetParent(field,false);
                var runtime=host.AddComponent<ConcreteWallRuntime>();
                string material;
                switch(part.material)
                {
                    case "s-wall":
                        material=SoftMasonryMaterial.Id;
                        runtime.Mount(pos,rot,0,shader,Specimen.Fill.Masonry,masonryKit,Specimen.MasonryForm.SoftWall);
                        SoftMasonryMaterial.CheckSingleModule(runtime);
                        if(part.openingWidth>0)
                            runtime.Wall.FormSoftMasonryOpening(0,part.openingWidth,part.sillCourses);
                        lighthouseBricks.Add(runtime);
                        if(part.id=="lighthouse/south-wall")
                        {
                            lighthouseWindowWall=runtime;
                            var sill=runtime.Wall.Pieces.Select(p=>p.Brick).Distinct().Where(b=>b.Row==part.sillCourses-1)
                                .OrderBy(b=>Mathf.Abs(b.Rest.center.x-.16f)).First();
                            LighthouseSillTarget=runtime.transform.TransformPoint(sill.Rest.center+Vector3.right*.037f);
                            LighthouseWindow=pos+Vector3.up*(part.sillCourses*.245f+size.y)*.5f;
                        }
                        if(part.id=="lighthouse/west-wall")LighthouseDoor=pos;
                        break;
                    case "concrete":
                        material="material-lab/concrete/strand-interlocked-v1";
                        float pitch=part.id=="lighthouse/south-window-head"?.29f:Mathf.Min(.60f,Mathf.Max(size.x,size.y,size.z)*.51f);
                        runtime.Mount(pos,rot,0,shader,Specimen.Fill.Concrete,concreteDimensions:size,concreteCellPitch:pitch);
                        ObserveCompressionFeedback(runtime);
                        TintLighthouse(runtime.Concrete,part.paint);
                        if(part.mobile)runtime.Wall.ReleaseWholeConcretePanel();
                        if(part.id=="lighthouse/south-window-head")
                            MountLighthouseRim(runtime,pos+Vector3.up*(size.y*.5f)+Vector3.back*(size.z*.5f),part.id);
                        if(part.id=="lighthouse/lamp")MountBeaconLight(runtime);
                        break;
                    case "steel-glass":
                        material="Testground 1 / GlassPane + SteelLayout";
                        MountLanternPanel(part,pos,rot,runtime);
                        break;
                    default:throw new InvalidDataException(part.id+": unknown material "+part.material);
                }
                runtime.Wall.Root.name=part.id;
                fixtures.Add(runtime);
                lighthouseMembers.Add(part.id,runtime);
                Physics.SyncTransforms();
                if(part.material=="steel-glass")
                {
                    var panel=lighthouseGlass[lighthouseGlass.Count-1].pane;
                    var solid=panel.GetComponentsInChildren<MeshCollider>().Single(c=>c.enabled && panel.IsPane(c));
                    var actual=solid.bounds;
                    HouseRequire((actual.center-(pos+Vector3.up*.95f)).sqrMagnitude<.000025f,part.id+" misplaced glass");
                    lighthouseInstalled.Add(new{id=part.id,material,visible=panel.GetComponentsInChildren<MeshRenderer>().Length,
                        shapes=1,rodSections=runtime.Wall.LiveRodCount,min=LighthouseXYZ(actual.min),max=LighthouseXYZ(actual.max)});
                }
                else VerifyLighthousePart(runtime,part,material,pos,rot,size);
            }
            HouseRequire(lighthouseWindowWall && lighthouseBricks.Count==4 && lighthouseGlass.Count==8 &&
                lighthouseMembers.Count==plan.parts.Length,"Incomplete lighthouse material installation");
            if(villageOutput!=null)CaptureLighthouseStability();
            Debug.Log("LIGHTHOUSE_SHELL parts="+plan.parts.Length+" glass="+lighthouseGlass.Count+" S="+lighthouseBricks.Count);
        }

        void VerifyLighthousePart(ConcreteWallRuntime runtime,LighthousePart part,string material,Vector3 pos,Quaternion rot,Vector3 size)
        {
            var hulls=runtime.Targets.Keys.OfType<MeshCollider>().Where(h=>h.enabled && h.gameObject.activeInHierarchy).ToArray();
            HouseRequire(hulls.Length>0 && runtime.Wall.Pieces.All(p=>p.Hull&&p.Hull.enabled && runtime.Targets.TryGetValue(p.Hull,out var owner)&&owner==p),
                part.id+" missing a material hit receiver");
            // Use the transformed mesh vertices, independent of PhysX broad-phase padding.
            var bounds=new Bounds();
            bool first=true;
            foreach(var shape in hulls)foreach(var v in shape.sharedMesh.vertices)
            {
                var world=shape.transform.TransformPoint(v);
                if(first){bounds=new Bounds(world,Vector3.zero);first=false;}
                else bounds.Encapsulate(world);
            }
            var rotated=rot*size;
            var expected=new Vector3(Math.Abs(rotated.x),size.y,Math.Abs(rotated.z));
            HouseRequire((bounds.size-expected).magnitude<.034f && (bounds.center-pos-Vector3.up*(size.y*.5f)).magnitude<.023f,
                $"{part.id} CAD {expected}/{pos} physical {bounds.size}/{bounds.center}");
            lighthouseInstalled.Add(new{id=part.id,material,fragments=runtime.Wall.Pieces.Count,shapes=hulls.Length,
                mobile=part.mobile,opening=part.openingWidth,sillCourses=part.sillCourses,
                min=LighthouseXYZ(bounds.min),max=LighthouseXYZ(bounds.max)});
        }

        static void TintLighthouse(Material material,string hex)
        {
            if(!ColorUtility.TryParseHtmlString("#"+hex,out var color))throw new InvalidDataException("Invalid paint "+hex);
            material.color=color;
        }

        void MountLanternPanel(LighthousePart part,Vector3 pos,Quaternion rot,ConcreteWallRuntime steelFrame)
        {
            var steelLayout=new Specimen.SteelLayout(new[]{-.58f,.58f},new[]{0f,.55f,1.35f,1.55f});
            steelFrame.Mount(pos,rot,0,shader,Specimen.Fill.Steel,steelLayout:steelLayout);
            TintLighthouse(steelFrame.BareSteel,part.paint);
            steelFrame.Wall.AdmitBareRodShotColliders();
            steelFrame.Wall.RebarFloorY=0;
            var visual=new GameObject(GlassPane.Id);
            visual.transform.SetParent(steelFrame.transform,false);
            visual.transform.localPosition=Vector3.up*.95f;
            var pane=visual.AddComponent<GlassPane>();
            pane.Mount(steelFrame.Wall,shader);
            var deck=lighthouseMembers["lighthouse/gallery-deck"];
            var foot=NearestPart(deck,deck.transform.InverseTransformPoint(pos)).T;
            lighthouseGlass.Add(new LanternFrame{frame=steelFrame.transform,pane=pane,foot=foot,
                footOffset=foot.InverseTransformPoint(pos),relativeRotation=Quaternion.Inverse(foot.rotation)*rot});
        }
        void MountBeaconLight(ConcreteWallRuntime runtime)
        {
            var piece=runtime.Wall.Pieces.OrderByDescending(p=>p.T.position.y).First();
            var light=piece.T.gameObject.AddComponent<Light>();
            light.type=LightType.Point;light.range=4.5f;light.intensity=3.4f;
            light.color=new Color(1,.78f,.45f);light.shadows=LightShadows.None;
            runtime.Concrete.EnableKeyword("_EMISSION");
            runtime.Concrete.SetColor("_EmissionColor",light.color*.9f);
        }
        bool HitLighthouseGlass(RaycastHit hit,Vector3 direction,int force)
        {
            foreach(var frame in lighthouseGlass)
                if(frame.pane.Hit(hit,direction,force))return true;
            return false;
        }
        bool TryLighthouseFrameContact(Collider collider,Vector3 point,out Specimen.StrandHit hit)
        {
            foreach(var frame in lighthouseGlass)
                if(collider && collider.transform.IsChildOf(frame.pane.Steel.Root) &&
                    frame.pane.Steel.TryContactStrand(collider,point,out hit))return true;
            hit=default;return false;
        }
        void StepLighthouseShell()
        {
            if(lighthouseTraceActive)SampleLighthouseStability();
            foreach(var wall in lighthouseBricks)
                wall.Wall.SettleMasonry(Time.fixedDeltaTime,FixtureTime,vehicle.Driving?vehicle.Pushing:walker.WantsPush);
            foreach(var frame in lighthouseGlass)frame.FollowDeck();
        }
        object LighthouseInstallReport()=>new{schema="material-lab.lighthouse-install.v1",parts=lighthouseInstalled,
            door=LighthouseXYZ(LighthouseDoor),window=LighthouseXYZ(LighthouseWindow),sillTarget=LighthouseXYZ(LighthouseSillTarget)};
    }
}
