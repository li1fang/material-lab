using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    // One clock per layered-wall scene. Use simulation time for the short
    // clearance interval while a newly separated chip leaves its parent.
    internal sealed class LayerChipClock
    {
        internal static LayerChipClock FactoryClock {get;set;}
        const double ClearanceSeconds=.09;
        readonly List<(Collider shape,double due)> pending=new();
        double elapsed;

        internal void Schedule(Collider shape){
            shape.enabled=false;
            pending.Add((shape,elapsed+ClearanceSeconds));
        }

        internal void BeginStep(){
            for(int i=0;i<pending.Count;){
                var entry=pending[i];
                if(entry.shape&&entry.due>elapsed+1e-8){i++;continue;}
                if(entry.shape)entry.shape.enabled=true;
                pending.RemoveAt(i);
            }
        }

        internal void Advance(float seconds)=>elapsed+=seconds;
        internal void Reset(){pending.Clear();elapsed=0;}
    }
}
