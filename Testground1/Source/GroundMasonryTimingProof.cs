using System;
using System.IO;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class MasonryTimingReport
        {
            public bool passed;
            public int level=3,pushBatches;
            public float holdSeconds=1.36f,legacyMaxInwardReturn,revisedMaxInwardReturn;
            public float legacyRetained,revisedRetained,revisedBeforeRelease,revisedAfterSettle;
            public string scope="One attached brick's pose from a fixed contact sequence. No collision or wall release replay.";
            public string legacySource="blind-yard/20261126-035140-321/Project/Assets/SpecimenMasonry.cs";
        }

        static bool WriteMasonryTimingProof(string path)
        {
            var report=new MasonryTimingReport();
            const float dt=.02f;
            int releaseTick=Mathf.RoundToInt(report.holdSeconds/dt);
            var revised=new MasonryMotion();
            float oldSetback=0,oldFlex=0,previousOld=0,previousNew=0;
            float pending=0,contactTime=float.NegativeInfinity;
            int contacts=0;
            using(var file=new StreamWriter(Path.Combine(path,"h-push-timing.csv"))){
                file.WriteLine("seconds,held,contact_impulse,committed_impulse,strength,old_depth_m,new_depth_m,new_retained_m");
                for(int tick=0;tick<=releaseTick+40;tick++){
                    float time=tick*dt;
                    bool held=tick<releaseTick;
                    float impulse=0,committed=0;
                    int strength=0;
                    oldFlex=Mathf.MoveTowards(oldFlex,0,MasonryMotion.FlexReturnSpeed*dt);
                    revised.Advance(dt,held&&time-contactTime<=3*GroundWalker.Step);
                    if(held&&tick%2==0&&tick!=22){
                        // Include one missed collision tick, as can happen when the
                        // wall has moved out of immediate contact with the capsule.
                        impulse=new GroundPushContact(null,Vector3.zero,Vector3.forward,
                            report.level,tick==0?4.56f:0).Impulse.z;
                        contactTime=time;
                        pending+=impulse;contacts++;
                    }
                    // The normal contact adapter flushes when its owner changes or
                    // the encounter ends. Preserve those doses in both traces.
                    if(pending>0&&(tick==0||tick==22||tick==24||contacts>=PushTicksPerBatch||tick==releaseTick)){
                        committed=pending;
                        strength=PushDoseStrength(committed);
                        float work=.31f+.33f*strength;
                        oldSetback=Mathf.Min(.082f,oldSetback+Mathf.Min(.026f,.0048f*work));
                        oldFlex=Mathf.Min(.024f,.004f+.0040f*work);
                        revised.Load(Vector3.forward,work,0,true);
                        pending=0;contacts=0;report.pushBatches++;
                    }
                    float before=oldSetback+oldFlex,after=revised.Offset.z;
                    if(held){
                        report.legacyMaxInwardReturn=Mathf.Max(report.legacyMaxInwardReturn,previousOld-before);
                        report.revisedMaxInwardReturn=Mathf.Max(report.revisedMaxInwardReturn,previousNew-after);
                        report.revisedBeforeRelease=after;
                    }
                    previousOld=before;previousNew=after;
                    file.WriteLine(FormattableString.Invariant(
                        $"{time:F2},{(held?1:0)},{impulse:F6},{committed:F6},{strength},{before:F6},{after:F6},{revised.Setback.z:F6}"));
                }
            }
            report.legacyRetained=oldSetback;report.revisedRetained=revised.Setback.z;
            report.revisedAfterSettle=revised.Offset.z;
            report.passed=report.pushBatches>3&&report.legacyMaxInwardReturn>.001f&&report.revisedMaxInwardReturn<.00010f&&
                Mathf.Abs(report.legacyRetained-report.revisedRetained)<.00001f&&
                report.revisedBeforeRelease-report.revisedAfterSettle>.008f&&
                Mathf.Abs(report.revisedAfterSettle-report.revisedRetained)<.00015f;
            File.WriteAllText(Path.Combine(path,"h-push-timing.json"),JsonUtility.ToJson(report,true));
            return report.passed;
        }
    }
}
