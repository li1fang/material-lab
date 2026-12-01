using System.Collections;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        bool factoryImpact;

        void EnableFactoryImpact()
        {
            HouseRequire(wallDriveSample.IsSoftMasonry && steel.LiveRodCount>0 && ownsMasonryPhysics,
                "Material factory requires the mounted S wall, steel and shared physics");
            factoryImpact=true;
            steel.UseLooseRodResistance=true;
            steel.ImpactSteelVehicle=vehicle;
            vehicle.ImpactSteelAssembly=steel.Root;
            vehicle.UseSteelBearing=()=>!holdBaseState;
            vehicle.ImpactPatch=RouteImpactYardPatch;
            foreach(var wall in extraBrick)
                wall.Wall.MasonryPoseObstacle=vehicle.ChassisCollider;
            Debug.Log("MATERIAL_FACTORY_IMPACT S="+SoftMasonryMaterial.Id+" rods="+steel.LiveRodCount);
        }

        IEnumerator MeasureFactoryContact(string proof)
        {
            bool masonry=proof!="mounted-impact-steel";
            bool slow=proof=="mounted-impact-crawl";
            bool reverse=proof=="mounted-impact-reverse";
            HouseRequire(factoryImpact && (slow||reverse||!masonry||proof=="mounted-impact-fast"),
                "Expected an installed material and an ordinary contact receiver");
            walker.Capsule.gameObject.SetActive(false);
            vehicle.Driving=true;
            vehicle.DriveCap=slow?GroundVehicle.CrawlCap:GroundVehicle.FastCap;
            var target=masonry?wallDriveSample.Root:steel.Root;
            vehicle.ResetAt(target.position-Vector3.forward*ImpactRunUp,0);
            wallLastBeat=vehicle.SupportBeat;
            witnessFactoryDrive=true;
            vehicle.ObserveWallBodyMotion=RecordWallPose;
            Physics.SyncTransforms();
            yield return RunImpactProof(villageOutput,masonry,slow,reverse);
        }
    }
}
