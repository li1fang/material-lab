using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        PlasterVolume lighthouseRimSample;
        ConcreteWallRuntime lighthouseRimBacking;
        string lighthouseRimHostId;
        int lighthouseRimStop=-1;

        void MountStandardLighthouseRim()
        {
            // A full plain concrete coupon exposes the same face as the installed south window head.
            Vector3 basePoint=new(-16.5f,0,-13f);
            var backing=GalleryCore("材料场/窗楣标准试件",basePoint,0,new Vector3(1.1f,1.2f,.23f),false);
            var face=basePoint+new Vector3(0,1.03f,-.115f);
            MountLighthouseRim(backing,face,"testground-one/rim-coupon");
            lighthouseRimStop=galleryStops.Count;
            galleryStops.Add(("窗楣石膏",face+new Vector3(-1.05f,-face.y+.04f,-1.4f),34));
        }

        void MountLighthouseRim(ConcreteWallRuntime lintel,Vector3 faceCentre,string hostId)
        {
            HouseRequire(lighthouseRimSample==null&&lintel&&lintel.Wall.IsConcrete&&materialNext&&coatRoot,
                "Cannot attach the shared thick plaster to "+hostId);
            Physics.SyncTransforms();
            LoadLighthousePlasterLock();
            lighthouseRimHostId=hostId;
            lighthouseRimBacking=lintel;
            lighthouseRimSample=PlasterVolume.WindowCornice(coatRoot,lintel,faceCentre,lime,Paint("B39C7D"));
            sculptures.Add(lighthouseRimSample);
            Debug.Log($"LIGHTHOUSE_RIM_MOUNT host={hostId} material={CorniceMaterial} revision={lighthousePlasterRevision} lock={lighthousePlasterLockSha}");
        }

        IEnumerator ExerciseLighthouseRim()
        {
            HouseRequire(lighthouseRimSample!=null&&sculptures.Contains(lighthouseRimSample)&&fixtures.Contains(lighthouseRimBacking),
                "Ordinary material mount missing");
            for(int i=0;i<8;i++)NextStep();
            var sample=lighthouseRimSample;
            var part=sample.CornicePart;
            HouseRequire(!part.free&&part.anchors.All(a=>a.seat.piece.Owner==lighthouseRimBacking.Wall),
                "Cornice lost its actual host before the first shot");
            // Hold the same world ray through the face. The ball remains able to reach the
            // real backing. The grip samples sit to either side of the test impact.
            var ray=new Ray(part.root.TransformPoint(new Vector3(-.035f,0,-1.45f)),part.root.forward);
            Vector3 InPart(Vector3 xyz)=>part.root.InverseTransformPoint(xyz);
            static float[] V(Vector3 p)=>new[]{p.x,p.y,p.z};
            var look=part.root.TransformPoint(new Vector3(-.035f,.00f,-.095f));
            var eyeAt=part.root.TransformPoint(new Vector3(-.37f,.21f,-1.14f));
            float ReadDepth(){
                float depth=3;
                PlasterVolume.Cell found=null;
                sample.Query(ray,ref depth,ref found);
                HouseRequire(found==part,"Window cornice measurement ray no longer meets the witness");
                return depth;
            }
            var initialShape=sample.GeometryDigest();
            var before=ReadDepth();
            var depths=new List<float>{before};
            var tape=new List<object>();
            ViewNext(eyeAt,look);
            yield return new WaitForEndOfFrame();
            SaveHouseFrame("rim-0-intact");
            for(int i=0;i<3;i++){
                var phase=connectionStep;
                AimAction(ray,3,0);
                var shot=record.Last();
                for(int j=0;j<25;j++)NextStep();
                HouseRequire(sample.Cuts.Any(c=>c.shot==shot.number&&!c.rim),"Ball missed the actual plaster member: "+shot.number);
                tape.Add(new{shot=shot.number,level=shot.power,phase=phase,
                    origin=V(InPart(shot.origin)),direction=V(part.root.InverseTransformDirection(shot.direction))});
                depths.Add(ReadDepth());
                ViewNext(eyeAt,look);
                yield return new WaitForEndOfFrame();
                SaveHouseFrame("rim-"+(i+1)+"-after-hit");
            }
            HouseRequire(sample.Cuts.Where(c=>c.shot==1).All(c=>!c.rim)&&
                sample.Cuts.Any(c=>c.rim)==plasterRim,"Observed crater did not follow the selected material revision");
            HouseRequire(depths.Zip(depths.Skip(1),(a,b)=>b-a).All(d=>d>.010f),"Repeat shots did not deepen the same pocket");
            for(int i=0;i<90;i++)NextStep();
            var realRims=sample.Cuts.Where(c=>c.rim).ToArray();
            HouseRequire(realRims.All(c=>c.landedTick>0 && c.removedM3>0),"Rim removed without a moving chip and landing");
            NextReport(new{passed=true,proof="lighthouse-rim",host=lighthouseRimHostId,
                material=CorniceMaterial,revision=lighthousePlasterRevision,lockSha256=lighthousePlasterLockSha,
                initialShape,shapeAfter=sample.GeometryDigest(),backing=lighthouseRimBacking.name,
                anchors=part.anchors.Select(a=>a.seat.piece.Id).ToArray(),
                trajectory=tape,depths=depths.Select(x=>x-before).ToArray(),rimEnabled=plasterRim,
                cuts=sample.Cuts.Select(c=>new{c.shot,c.rim,c.force,c.removedM3,c.remainingM3,c.landedTick}),
                photographed=new[]{"rim-0-intact","rim-1-after-hit","rim-2-after-hit","rim-3-after-hit"}});
            Application.Quit(0);
        }

    }
}
