using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        [Serializable] sealed class InteractionResult
        {
            public int level, pieces, damaged, traversal, pulse;
            public string specimen, action;
            public bool completeLoad, placedOnSpecimen, passed;
            public float chipVolume;
            public float strandLoss;
        }

        [Serializable] sealed class InteractionReport
        {
            public int schema=1;
            public bool passed;
            public int[] strengths;
            public List<InteractionResult> checks=new();
        }

        bool interactionsPassed;

        IEnumerator VerifyInteractions(string path)
        {
            var report=new InteractionReport{strengths=strengths};

            IEnumerator Check(Func<Specimen> select,Vector3 localPoint,int level,int action)
            {
                record.Clear();
                replaying=false;
                ResetWall();
                var specimen=select();
                bool bare=specimen.MaterialFill==Specimen.Fill.Steel;
                var result=new InteractionResult{level=level,specimen=specimen.Root.name,
                    action=action==1?"grenade":action==2?"c4":level==10?"ap":"ball",
                    pieces=specimen.Pieces.Count};
                result.completeLoad=result.pieces>0&&(bare?specimen.LiveRodCount>0&&
                    specimen.Root.GetComponentsInChildren<MeshCollider>().Length==0:specimen.Pieces.All(p=>
                    p.Hull&&p.Hull.enabled&&p.Hull.sharedMesh&&p.T.GetComponent<MeshRenderer>()&&
                    TryPiece(p.Hull,out var target)&&target==p));
                float initialIntegrity=specimen.RodIntegrity;
                var point=specimen.Root.TransformPoint(localPoint);
                var ray=new Ray(point+new Vector3(0,0,-1.75f),Vector3.forward);
                lastPulseCount=lastThroughCount=0;
                AimAction(ray,level,action);
                if(action==2){
                    result.placedOnSpecimen=charge&&patchHost&&patchHost.IsChildOf(specimen.Root)&&
                        specimen.Pieces.All(p=>p.Hits==0);
                    AimAction(ray,level,action);
                }
                int wait=action==1?55:18;
                for(int step=0;step<wait;step++)yield return new WaitForFixedUpdate();
                result.damaged=specimen.Pieces.Count(p=>p.Hits>0);
                result.chipVolume=specimen.Pieces.Sum(p=>p.ChipVolume);
                result.strandLoss=initialIntegrity-specimen.RodIntegrity;
                result.traversal=lastThroughCount;
                result.pulse=lastPulseCount;
                result.passed=result.completeLoad&&(bare?result.strandLoss>0:result.damaged>0)&&
                    record.Count==(action==2?2:1)&&record.All(s=>s.power==level&&s.scale==1);
                if(result.passed){
                    if(action==1)result.passed=record[0].tool==1&&result.pulse>0;
                    else if(action==2)result.passed=result.placedOnSpecimen&&!charge&&result.pulse>0&&
                        record[0].tool==2&&record[1].tool==3;
                    else{
                        result.passed=record[0].tool==0&&contacts.Any(c=>c.target==result.specimen);
                        if(level==2&&!bare)result.passed&=result.chipVolume>0;
                        if(level==10&&!bare){
                            result.passed&=result.traversal>=2&&result.damaged>=2;
                        }
                    }
                }
                report.checks.Add(result);
            }

            var samples=new (Func<Specimen> select,Vector3 point)[]{
                (()=>wall,new Vector3(-.66f,.95f,0)),
                (()=>steel,new Vector3(-.46f,4.63f/8*1.65f,0)),
                (()=>concrete,new Vector3(-.66f,.95f,0)),
                (()=>cube,new Vector3(-.30f,.98f,0))
            };
            foreach(var sample in samples){
                for(int level=1;level<=10;level++)yield return Check(sample.select,sample.point,level,0);
                yield return Check(sample.select,sample.point,5,1);
                yield return Check(sample.select,sample.point,5,2);
            }
            interactionsPassed=report.passed=report.checks.Count==48&&report.checks.All(c=>c.passed)&&
                strengths.Length==10&&strengths.Zip(strengths.Skip(1),(a,b)=>b>a).All(increasing=>increasing);
            File.WriteAllText(Path.Combine(path,"interaction-contract.json"),JsonUtility.ToJson(report,true));
        }
    }
}
