using System.Collections;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        void BeginImpactManualSmoke(string[] args)
        {
            var folder=GetHouseArg(args,"--impact-look");
            if(folder!=null) StartCoroutine(WatchOrdinaryImpactStart(folder));
        }

        IEnumerator WatchOrdinaryImpactStart(string directory)
        {
            while(!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            int first=vehicle.SupportBeat;
            for(int frame=0;frame<120&&vehicle.SupportBeat<first+4;frame++) yield return null;
            yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            try{File.WriteAllBytes(Path.Combine(directory,"manual.png"),image.EncodeToPNG());}
            finally{Destroy(image);}
            bool currentSteel=!impactOriginal&&!impactPrevious&&!impactPointPressure
                &&steel.UseLooseRodResistance&&vehicle.UseSteelBearing?.Invoke()==true;
            bool passed=impactYard&&!accessProof&&eye.isActiveAndEnabled&&vehicle.Driving&&vehicle.SupportBeat>=first+4
                &&wallDriveSample.IsSoftMasonry&&wallDriveSample.Pieces.Count==104&&steel.LiveRodCount>0&&currentSteel;
            var report=new{passed,build=GetHouseArg(System.Environment.GetCommandLineArgs(),"--material-build"),
                currentSteel,steelLane=impactSteelLane,previousWallContact,
                driving=vehicle.Driving,firstBeat=first,lastBeat=vehicle.SupportBeat,halves=wallDriveSample.Pieces.Count,
                rods=steel.LiveRodCount,vehicle=vehicle.Version,actualSpeedMps=vehicle.RoadSpeed};
            File.WriteAllText(Path.Combine(directory,"manual.json"),JsonConvert.SerializeObject(report));
            Application.Quit(passed?0:1);
        }
    }
}
