using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        sealed class LighthouseGauge
        {
            public string id;
            public Transform observed;
            public Vector3 initial;
            public Quaternion rotation;
            public float peakAbsolute,peakRelative,peakDown,peakAngle;
        }
        readonly List<LighthouseGauge> lighthouseGauges=new();
        LighthouseGauge lighthouseDatum;
        int lighthouseTraceSamples;
        bool lighthouseTraceActive;
        void CaptureLighthouseStability()
        {
            void Add(string id,Transform part)
            {
                var gauge=new LighthouseGauge{id=id,observed=part,initial=part.position,rotation=part.rotation};
                lighthouseGauges.Add(gauge);
                if(lighthouseDatum==null && id.StartsWith("lighthouse/lower-cornice/",StringComparison.Ordinal))lighthouseDatum=gauge;
            }
            foreach(var (id,runtime) in lighthouseMembers)
            {
                if(runtime.Wall.MaterialFill==Specimen.Fill.Steel)continue;
                foreach(var part in runtime.Wall.Pieces)Add(id+"/"+part.Id,part.T);
            }
            foreach(var frame in lighthouseGlass)Add(frame.frame.name+"/pane",frame.pane.transform);
            HouseRequire(lighthouseDatum!=null&&lighthouseGauges.Count>lighthouseMembers.Count,"Missing real tower pieces for settling test");
            lighthouseTraceActive=true;
        }
        void SampleLighthouseStability()
        {
            if(lighthouseTraceSamples>=44)return;
            var datumRotation=lighthouseDatum.observed.rotation*Quaternion.Inverse(lighthouseDatum.rotation);
            foreach(var g in lighthouseGauges)
            {
                HouseRequire(g.observed && g.observed.gameObject.activeInHierarchy,"Tower piece disappeared at rest: "+g.id);
                var delta=g.observed.position-g.initial;
                var asRigidAssembly=lighthouseDatum.observed.position+datumRotation*(g.initial-lighthouseDatum.initial);
                g.peakAbsolute=Mathf.Max(g.peakAbsolute,delta.magnitude);
                g.peakRelative=Mathf.Max(g.peakRelative,Vector3.Distance(g.observed.position,asRigidAssembly));
                g.peakDown=Mathf.Max(g.peakDown,-delta.y);
                g.peakAngle=Mathf.Max(g.peakAngle,Quaternion.Angle(g.rotation,g.observed.rotation));
            }
            lighthouseTraceSamples++;
        }
        object CheckLighthouseStability()
        {
            HouseRequire(lighthouseTraceSamples==44,"Tower at-rest sampling did not cover its first 44 steps");
            // Fixed-step entry sampled the previous pose. Include the actual end of step 44.
            lighthouseTraceSamples--;SampleLighthouseStability();lighthouseTraceActive=false;
            var worst=lighthouseGauges.OrderByDescending(g=>g.peakAbsolute).First();
            var relative=lighthouseGauges.OrderByDescending(g=>g.peakRelative).First();
            var angle=lighthouseGauges.OrderByDescending(g=>g.peakAngle).First();
            var members=lighthouseGauges.GroupBy(g=>g.id.Substring(0,g.id.LastIndexOf('/'))).Select(parts=>new{
                id=parts.Key,peakAbsoluteM=parts.Max(g=>g.peakAbsolute),peakRelativeM=parts.Max(g=>g.peakRelative),
                peakDownM=parts.Max(g=>g.peakDown),peakTiltDeg=parts.Max(g=>g.peakAngle)
            }).ToArray();
            var report=new{steps=lighthouseTraceSamples,actualFragmentsAndPanes=lighthouseGauges.Count,datum=lighthouseDatum.id,
                datumEndMotion=LighthouseXYZ(lighthouseDatum.observed.position-lighthouseDatum.initial),members,
                peakAbsoluteM=worst.peakAbsolute,worstAbsolute=worst.id,peakRelativeM=relative.peakRelative,worstRelative=relative.id};
            System.IO.File.WriteAllText(System.IO.Path.Combine(villageOutput,"settling.json"),
                Newtonsoft.Json.JsonConvert.SerializeObject(report,Newtonsoft.Json.Formatting.Indented));
            HouseRequire(worst.peakAbsolute<.05f && relative.peakRelative<.05f && angle.peakAngle<2,
                $"Intact tower movement: {worst.id} {worst.peakAbsolute:F4}m, {relative.id} relative {relative.peakRelative:F4}m, {angle.id} {angle.peakAngle:F2}deg");
            return report;
        }
        object ExerciseLighthouseLantern()
        {
            var picked=lighthouseGlass.Single(f=>f.frame.name=="lighthouse/light-south-1");
            var neighbour=lighthouseGlass.Single(f=>f.frame.name=="lighthouse/light-south-2");
            Ray Sight(LanternFrame f,float x=.021f)
            {
                var hit=f.pane.transform.TransformPoint(new Vector3(x,.041f,0));
                return new Ray(hit-f.pane.transform.forward*.94f,f.pane.transform.forward);
            }
            bool Blocks(LanternFrame f,Ray ray)=>Physics.SphereCast(ray.origin,.042f,ray.direction,out var hit,1.28f,
                ~(1<<2),QueryTriggerInteraction.Ignore)&&f.pane.IsPane(hit.collider);
            JObject Read(LanternFrame f)=>JObject.FromObject(f.pane.Reading(Blocks(f,Sight(f))));
            var targetBefore=Read(picked);
            var neighbourBefore=Read(neighbour);
            HouseRequire((bool)targetBefore["blocks"] && (bool)neighbourBefore["blocks"],"Lantern panes did not initially block the probe");
            float steelBefore=picked.pane.Steel.RodIntegrity;
            int first=record.Count+1;
            AimAction(Sight(picked),1,0);
            for(int i=0;i<24;i++)NextStep();
            var cracked=Read(picked);
            AimAction(Sight(picked),8,0);
            for(int i=0;i<32;i++)NextStep();
            var after=Read(picked);
            var untouched=Read(neighbour);
            bool edgeHolds=Blocks(picked,Sight(picked,.34f));
            var shots=contacts.Where(c=>c.shot>=first && c.target==GlassPane.Id).Select(c=>c.shot).ToArray();
            HouseRequire((int)cracked["cracks"]>0 && (bool)cracked["blocks"] &&
                !(bool)after["blocks"] && (int)after["supportBars"]>0 && (int)after["shards"]>0 &&
                edgeHolds && Mathf.Abs(steelBefore-picked.pane.Steel.RodIntegrity)<.0001f &&
                JToken.DeepEquals(neighbourBefore,untouched) && shots.Distinct().Count()==2,
                $"Lantern glass failed to leave a local opening: {cracked} / {after}; neighbouring pane {untouched}; actual shots {string.Join(",",shots)}");
            return new{hit=picked.frame.name,other=neighbour.frame.name,levels=new[]{1,8},shots,
                targetBefore,cracked,after,edgeHolds,steelBefore,steelAfter=picked.pane.Steel.RodIntegrity,neighbourBefore,untouched};
        }
    }
}
