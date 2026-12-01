using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class SceneProof
        {
            public bool passed,continuousReplay,interactions,handoff,partsMatch,anchorsMatch;
            public int builtScenes,loadedScenes,walls,wallPieces,fixtures,pureConcretePieces,pureConcreteRods,steelSegments,steelMeshHulls,cubePieces;
            public int[] cubeRodsByAxis,cubeRodPathsByAxis;
        }
        IEnumerator Verify(string path)
        {
            Directory.CreateDirectory(path);
            Time.captureFramerate=50;
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            for(int i=0;i<15;i++)yield return new WaitForFixedUpdate();
            var report=new SceneProof{builtScenes=SceneManager.sceneCountInBuildSettings,
                loadedScenes=SceneManager.sceneCount,walls=fixtures.Count(f=>f.Wall.MaterialFill==Specimen.Fill.Reinforced),
                fixtures=fixtures.Count,wallPieces=wall.Pieces.Count,pureConcretePieces=concrete.Pieces.Count,
                pureConcreteRods=concrete.LiveRodCount,steelSegments=steel.LiveRodCount,cubePieces=cube.Pieces.Count,
                steelMeshHulls=steel.Root.GetComponentsInChildren<MeshCollider>().Length,cubeRodsByAxis=cube.VolumeRodAxes,
                cubeRodPathsByAxis=cube.VolumeRodPaths,
                partsMatch=wall.Pieces.Count==concrete.Pieces.Count&&wall.Pieces.Zip(concrete.Pieces,(a,b)=>
                    a.Id==b.Id&&a.Rest==b.Rest&&a.Cell.Points.SequenceEqual(b.Cell.Points)).All(v=>v),
                anchorsMatch=wall.Pieces.Select(p=>p.Foot).SequenceEqual(concrete.Pieces.Select(p=>p.Foot))};
            var view=eye.transform;
            var position=view.position;
            var rotation=view.rotation;
            view.position=new Vector3(3.4f,9f,-12.8f);
            view.rotation=Quaternion.LookRotation(new Vector3(0,.5f,1.6f)-view.position);
            yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(path,"material-comparison.jpg"),image.EncodeToJPG(92));
            Destroy(image);
            view.SetPositionAndRotation(position,rotation);
            yield return VerifyStrands(path);
            yield return VerifyInteractions(path);
            yield return VerifyHandoff(path);
            report.continuousReplay=strandPassed;
            report.interactions=interactionsPassed;
            report.handoff=handoffPassed;
            report.passed=report.builtScenes==1&&report.loadedScenes==1&&report.walls==1&&report.wallPieces==180&&
                report.fixtures==4&&report.partsMatch&&report.anchorsMatch&&report.pureConcreteRods==0&&
                report.steelSegments>0&&report.steelMeshHulls==0&&report.cubePieces>0&&report.cubeRodsByAxis.All(x=>x>=9)&&
                report.cubeRodPathsByAxis.All(x=>x==9)&&
                report.continuousReplay&&report.interactions&&report.handoff;
            File.WriteAllText(Path.Combine(path,"material-comparison-verified.json"),JsonUtility.ToJson(report,true));
            Debug.Log("TESTGROUND_MATERIAL_COMPARISON_PROOF "+report.passed);
            Application.Quit(report.passed?0:1);
        }
    }
}
