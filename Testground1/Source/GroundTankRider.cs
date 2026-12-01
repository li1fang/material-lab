using System;
using System.Collections.Generic;
using UnityEngine;

namespace DormPlay
{
    internal sealed class GroundTankRider
    {
        [Serializable] sealed class Atlas { public Frame[] frames; public Jump jump; }
        [Serializable] sealed class Frame { public string key; public float px,py,ppu; }
        [Serializable] sealed class Jump { public int hz;public int[] takeoff,airborne,landing_reach,landing; }

        readonly Jump jump;
        readonly Dictionary<int,Sprite> frames=new();
        readonly SpriteRenderer paper;

        internal GroundTankRider()
        {
            var atlas=JsonUtility.FromJson<Atlas>(Resources.Load<TextAsset>("RangeTankRider").text);
            jump=atlas.jump;
            foreach(var frame in atlas.frames)
            {
                var texture=new Texture2D(2,2);
                if(!texture.LoadImage(Resources.Load<TextAsset>(frame.key).bytes,true))
                    throw new InvalidOperationException("Missing T-34 rider frame "+frame.key);
                var sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),
                    new Vector2(frame.px,frame.py),frame.ppu,0,SpriteMeshType.FullRect);
                frames.Add(int.Parse(frame.key.Substring("deepseek".Length)),sprite);
            }
            paper=new GameObject("DeepSeek T-34 occupant").AddComponent<SpriteRenderer>();
            paper.sortingOrder=26;
            Hide();
        }

        internal int RecoveryTicks=>Ticks(jump.landing);
        int Ticks(int[] cells)=>Mathf.CeilToInt(cells.Length*25f/jump.hz);

        internal void Air(Vector3 feet,int elapsed,Camera eye)
        {
            int start=Ticks(jump.takeoff);
            if(elapsed<start)Draw(jump.takeoff,elapsed,feet,eye);
            else Draw(jump.airborne,elapsed-start,feet,eye);
        }

        internal void Boarding(Vector3 feet,int elapsed,Camera eye)
        {
            int descent=RegisteredTankBoarding.DescentTicks;
            if(elapsed<descent)Draw(jump.landing_reach,elapsed,feet,eye);
            else Draw(jump.landing,elapsed-descent,feet,eye);
        }

        internal void Seated(Vector3 feet,Camera eye)=>Draw(jump.landing,RecoveryTicks,feet,eye);
        internal void Hide()=>paper.enabled=false;

        void Draw(int[] cells,int elapsed,Vector3 feet,Camera eye)
        {
            int cell=cells[Mathf.Min(cells.Length-1,elapsed*jump.hz/25)];
            paper.sprite=frames[cell];
            paper.enabled=true;
            var forward=Vector3.ProjectOnPlane(eye.transform.forward,Vector3.up);
            paper.transform.SetPositionAndRotation(feet,Quaternion.LookRotation(forward));
        }
    }
}
