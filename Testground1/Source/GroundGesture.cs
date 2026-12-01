using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class Gesture
        {
            public Tap[] taps;
        }
        [Serializable] sealed class Tap
        {
            public int tick,power;
            public float x,y,view,viewZ,eyeY;
        }
        Shot[] LoadStrandProofShots()
        {
            string path=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"strand-gesture.json");
            var taps=JsonUtility.FromJson<Gesture>(File.ReadAllText(path)).taps;
            return taps.Select((tap,i)=>{
                var eyePoint=new Vector3(-.66f+tap.view,tap.eyeY==0?1.20f:tap.eyeY,tap.viewZ==0?-1.45f:tap.viewZ);
                var point=new Vector3(tap.x,tap.y,-.065f);
                return new Shot{number=i+1,tick=tap.tick,power=tap.power,origin=eyePoint,direction=(point-eyePoint).normalized};
            }).ToArray();
        }
    }
}
