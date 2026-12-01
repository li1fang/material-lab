using System;
using UnityEngine;

namespace DormPlay
{
    internal sealed class GroundVehicleEffects
    {
        readonly RegisteredTankShot shot;
        internal int Shots=>shot.Shots;
        internal Collider LastHit=>shot.LastHit;
        internal bool Ready=>shot.Ready;

        internal GroundVehicleEffects(Shader shader,Action<RaycastHit,Vector3> impact)
        {
            shot=new RegisteredTankShot(shader,~((1<<2)|RegisteredTankBoarding.ContactMask),point=>point,
                ()=>Quaternion.identity,()=>Camera.main?Camera.main.transform.rotation:Quaternion.identity,impact);
        }

        internal bool Fire(Vector3 pivot,Vector3 muzzle,Vector3 turret,Vector3 forward)=>shot.Fire(pivot,muzzle,turret,forward);
        internal void Reset()=>shot.Reset();
        internal void Advance(float seconds)
        {
            shot.Advance(seconds);
            shot.Present();
        }
    }
}
