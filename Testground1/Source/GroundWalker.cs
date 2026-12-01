using System;
using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    public sealed class GroundPushProbe : MonoBehaviour
    {
        internal Action<ControllerColliderHit> Contact;
        void OnControllerColliderHit(ControllerColliderHit hit)=>Contact?.Invoke(hit);
    }

    // The P-mode movement and collision contract from release 04de91c84a3b2e94.
    internal sealed class GroundWalker
    {
        internal const float Step = .04f;
        const float Gravity = 20f, JumpHeight = .88f, WalkSpeed = 2.4f;
        const float DeadZone = .14f, RunEnter = .78f, RunExit = .68f, RunMultiplier = 1.9f;
        internal readonly CharacterController Capsule;
        readonly Transform figure;
        readonly Transform barrel;
        readonly Queue<(Ray sight, int power, int action)> actions = new();
        Vector2 stick;
        Vector3 facing = Vector3.forward;
        float verticalSpeed, accumulated;
        int tick, lastGround, jumpUntil = -1;
        bool queuedJump, running, pushing, wasPushingWall;
        Vector3 pushHeading;
        float groundApproach, contactWeight;
        int pushLevel=5;
        Collider pushCollider;
        Vector3 pushPoint;
        internal Action<GroundPushContact> PushWall;
        internal Action EndPush;
        internal Func<Vector3,Vector3,float,bool> AcceptTankLanding;
        internal Action<int> TankJumpPose;
        int tankJumpTick=-1;
        internal bool Grounded { get; private set; }
        internal Vector3 Foot => Capsule.transform.position;
        internal int Tick => tick;
        internal void ShowPrototype(bool value)=>figure.gameObject.SetActive(value);
        internal bool WantsPush=>pushing&&stick.sqrMagnitude>DeadZone*DeadZone;
        internal Vector3 Muzzle => Foot + Vector3.up * .72f + facing * .25f;

        internal GroundWalker(Shader shader, Vector3 spawn)
        {
            var actor = new GameObject("P mode player (04de91c84a3b2e94)") { layer = 2 };
            Capsule = actor.AddComponent<CharacterController>();
            Capsule.radius = .32f;
            Capsule.height = 1.12f;
            Capsule.center = Vector3.up * .56f;
            Capsule.skinWidth = .02f;
            Capsule.stepOffset = .22f;
            Capsule.minMoveDistance = 0;
            actor.AddComponent<GroundPushProbe>().Contact=OnBodyContact;
            figure = new GameObject("P mode simple figure").transform;
            figure.SetParent(actor.transform, false);
            var mint = ConcreteWallRuntime.Paint(shader, "B9F2D8");
            var body = ConcreteWallRuntime.Paint(shader, "4F8279");
            var gold = ConcreteWallRuntime.Paint(shader, "FFE3A0");
            var ring = ConcreteWallRuntime.Paint(shader, "85DCCF");
            Shape("Feet", PrimitiveType.Cylinder, new(0, .045f, 0), new(.53f, .019f, .53f), ring);
            Shape("Body", PrimitiveType.Capsule, new(0, .47f, 0), new(.42f, .30f, .37f), body);
            Shape("Head", PrimitiveType.Sphere, new(0, .90f, 0), new(.38f, .38f, .38f), mint);
            Shape("Core", PrimitiveType.Sphere, new(0, .55f, .16f), new(.18f, .18f, .10f), ring);
            barrel = Shape("Aim", PrimitiveType.Cube, new(0, .72f, .27f), new(.075f, .075f, .30f), gold);
            Warp(spawn);
        }

        Transform Shape(string name, PrimitiveType type, Vector3 position, Vector3 size, Material paint)
        {
            var shape = GameObject.CreatePrimitive(type);
            shape.name = name;
            shape.layer = 2;
            shape.transform.SetParent(figure, false);
            shape.transform.localPosition = position;
            shape.transform.localScale = size;
            shape.GetComponent<Renderer>().sharedMaterial = paint;
            var collider = shape.GetComponent<Collider>();
            collider.enabled = false;
            UnityEngine.Object.Destroy(collider);
            return shape.transform;
        }

        internal void Warp(Vector3 foot)
        {
            Capsule.enabled = false;
            Capsule.transform.position = foot;
            Capsule.enabled = true;
            verticalSpeed = accumulated = 0;
            jumpUntil = -1;
            tankJumpTick=-1;
            queuedJump = running = pushing = wasPushingWall = false;
            groundApproach=0;
            stick = Vector2.zero;
            actions.Clear();
            Physics.SyncTransforms();
            Grounded = (Capsule.Move(Vector3.down * .12f) & CollisionFlags.Below) != 0;
            lastGround = Grounded ? tick : -100;
        }

        internal void Input(Vector2 move, bool jump, bool pushWall=false,int level=5)
        {
            stick = Vector2.ClampMagnitude(move, 1);
            queuedJump |= jump;
            pushing=pushWall;
            pushLevel=level;
        }

        internal void Queue(Ray sight, int power, int action) => actions.Enqueue((sight, power, action));

        internal void Aim(Vector3 point)
        {
            var direction = point - (Foot + Vector3.up * .72f);
            var flat = Vector3.ProjectOnPlane(direction, Vector3.up);
            if (flat.sqrMagnitude < .0001f) return;
            facing = flat.normalized;
            figure.rotation = Quaternion.LookRotation(facing);
            barrel.rotation = Quaternion.LookRotation(direction);
        }

        internal void Advance(float seconds, Func<Ray,Vector3> aim, Action<Ray, int, int> act)
        {
            accumulated += seconds;
            while (accumulated + .000001f >= Step)
            {
                accumulated -= Step;
                tick++;
                if(Move()) {actions.Clear(); break;}
                while (actions.Count > 0)
                {
                    var (sight, power, action) = actions.Dequeue();
                    var target = aim(sight);
                    Aim(target);
                    var direction = target - Muzzle;
                    if (direction.sqrMagnitude > .000001f) act(new Ray(Muzzle, direction.normalized), power, action);
                }
            }
        }

        internal Rect WalkingBounds=new Rect(-16,-12,32,34);

        bool Move()
        {
            float push = stick.magnitude;
            running = push > DeadZone && push >= (running ? RunExit : RunEnter);
            float speed = running
                ? Mathf.Lerp(WalkSpeed, WalkSpeed * RunMultiplier, Mathf.InverseLerp(RunEnter, 1, push))
                : WalkSpeed * Mathf.InverseLerp(DeadZone, RunEnter, push);
            var horizontal = speed * Step * stick.normalized;
            var before = Foot;
            float x = Mathf.Clamp(before.x + horizontal.x, WalkingBounds.xMin, WalkingBounds.xMax);
            float z = Mathf.Clamp(before.z + horizontal.y, WalkingBounds.yMin, WalkingBounds.yMax);
            if (queuedJump) jumpUntil = tick + 3;
            queuedJump = false;
            if (Grounded) lastGround = tick;
            if (jumpUntil >= tick && tick - lastGround <= 2)
            {
                jumpUntil = -1;
                lastGround = -100;
                tankJumpTick=tick;
                verticalSpeed = Mathf.Sqrt(2 * Gravity * (AcceptTankLanding!=null?RegisteredTankBoarding.JumpHeight:JumpHeight));
            }
            else if (Grounded && verticalSpeed < 0) verticalSpeed = -2.5f;
            float rise = (verticalSpeed - Gravity * .5f * Step) * Step;
            verticalSpeed -= Gravity * Step;
            pushHeading=Grounded&&pushing&&rise<=0?new Vector3(horizontal.x,0,horizontal.y).normalized:Vector3.zero;
            pushCollider=null;
            contactWeight=0;
            var flags = Capsule.Move(new Vector3(x - before.x, rise, z - before.z));
            if(pushCollider){
                float approach=wasPushingWall?0:Mathf.Min(speed,groundApproach);
                PushWall?.Invoke(new GroundPushContact(pushCollider,pushPoint,pushHeading,pushLevel,approach));
            }
            else if(wasPushingWall)EndPush?.Invoke();
            wasPushingWall=pushCollider;
            groundApproach=Vector3.ProjectOnPlane(Foot-before,Vector3.up).magnitude/Step;
            if(pushHeading.sqrMagnitude>0)Aim(Foot+Vector3.up*.72f+pushHeading);
            if ((flags & CollisionFlags.Above) != 0 && verticalSpeed > 0) verticalSpeed = 0;
            Grounded = (flags & CollisionFlags.Below) != 0;
            if(tankJumpTick>=0 && rise<0 && AcceptTankLanding!=null && AcceptTankLanding(before,Foot,rise))
                return true;
            if(Grounded)tankJumpTick=-1;
            TankJumpPose?.Invoke(tankJumpTick<0?-1:tick-tankJumpTick);
            return false;
        }

        void OnBodyContact(ControllerColliderHit hit)
        {
            if(pushHeading.sqrMagnitude==0||Mathf.Abs(hit.normal.y)>.45f)return;
            var normal=Vector3.ProjectOnPlane(hit.normal,Vector3.up).normalized;
            float blocking=Vector3.Dot(-normal,pushHeading);
            if(blocking<=Mathf.Max(contactWeight,.23f))return;
            pushCollider=hit.collider;pushPoint=hit.point;contactWeight=blocking;
        }
    }
}
