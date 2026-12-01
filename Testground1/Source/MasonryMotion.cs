using UnityEngine;

namespace DormPlay
{
    // The contact system updates a load target. The visible pose and collision
    // shape follow that target together on the physics clock.
    internal sealed class MasonryMotion
    {
        internal const float FlexReturnSpeed=.105f;
        internal Vector3 Setback { get; private set; }
        internal Vector3 Flex { get; private set; }
        internal float Yaw { get; private set; }
        internal Vector3 Offset { get; private set; }
        internal Vector3 DamageTarget { get; private set; }
        internal float DisplayYaw { get; private set; }
        internal Vector3 Target=>Setback+Flex;
        Vector3 speed;
        float turnSpeed;
        bool pushMotion;

        internal bool Settled=>Flex==Vector3.zero&&(Offset-Setback).sqrMagnitude<.00000001f&&
            Mathf.Abs(DisplayYaw-Yaw)<.005f;

        static float SetbackStep(float work)=>Mathf.Min(.026f,.0048f*work);
        static float FlexStep(float work)=>Mathf.Min(.024f,.004f+.0040f*work);
        internal static float PushTravel(float work)=>SetbackStep(work)+FlexStep(work);

        internal void Load(Vector3 direction,float work,float yawDelta,bool fromPush,float urgency=0)
        {
            Setback=Vector3.ClampMagnitude(Setback+direction*SetbackStep(work),.082f);
            float travel=FlexStep(work);
            DamageTarget=Setback+direction*travel;
            if(fromPush&&pushMotion&&direction.sqrMagnitude>.0001f)
                travel=Mathf.Max(travel,Vector3.Dot(Flex,direction)/direction.sqrMagnitude);
            Flex=direction*travel;
            Yaw=Mathf.Clamp(Yaw+yawDelta,-7,7);
            pushMotion=fromPush;
            if(fromPush){
                Offset=Vector3.Lerp(Offset,Target,urgency);
                DisplayYaw=Mathf.Lerp(DisplayYaw,Yaw,urgency);
                return;
            }
            Offset=Target;
            DisplayYaw=Yaw;
            speed=Vector3.zero;
            turnSpeed=0;
        }

        internal void Advance(float dt,bool contactHeld)
        {
            if(!pushMotion||!contactHeld)Flex=Vector3.MoveTowards(Flex,Vector3.zero,FlexReturnSpeed*dt);
            if(!pushMotion){
                Offset=Target;
                DisplayYaw=Yaw;
                return;
            }
            Offset=Vector3.SmoothDamp(Offset,Target,ref speed,.072f,Mathf.Infinity,dt);
            DisplayYaw=Mathf.SmoothDamp(DisplayYaw,Yaw,ref turnSpeed,.072f,Mathf.Infinity,dt);
            if(!contactHeld&&Settled){
                Offset=Setback;
                DisplayYaw=Yaw;
                speed=Vector3.zero;
                turnSpeed=0;
            }
        }
    }
}
