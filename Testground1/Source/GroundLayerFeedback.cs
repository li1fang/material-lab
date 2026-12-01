using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        // Read material changes after each step. No feedback object has a collider.
        internal sealed class LayerCues
        {
            readonly Joint[] edges;
            readonly float[] strength;
            readonly Piece[] pieces;
            readonly float[] chips;
            internal LayerCues(Specimen material){
                edges=material.joints.Where(j=>j.MortarNormal!=Vector3.zero).ToArray();
                strength=edges.Select(j=>j.Concrete).ToArray();
                pieces=material.IsConcrete?material.Pieces.ToArray():Array.Empty<Piece>();
                chips=pieces.Select(p=>p.ChipVolume).ToArray();
            }
            internal void Poll(Action<Vector3> seam,Action<Vector3> corner){
                PollEffects((point,id)=>seam(point),p=>corner(p.ChipStart));
            }
            internal void PollEffects(Action<Vector3,int> seam,Action<Piece> corner){
                for(int i=0;i<edges.Length;i++){
                    var j=edges[i];
                    if(j.Concrete<strength[i]-.00001f){
                        var a=j.A;
                        seam(a.T.TransformPoint(Quaternion.Inverse(a.Brick.Rotation)*(j.At-a.Rest)),j.FaceId);
                    }
                    strength[i]=j.Concrete;
                }
                for(int i=0;i<pieces.Length;i++){
                    var p=pieces[i];
                    if(p.ChipVolume>chips[i]&&p.Chip)corner(p);
                    chips[i]=p.ChipVolume;
                }
            }
        }
    }

    public sealed partial class GroundLab
    {
        enum LayerCueType { Tap,Seam,Chip }
        struct LayerMark {internal Bay bay;internal LayerCueType kind;internal Vector3 at;internal int born;}
        readonly List<LayerMark> layerMarks=new(36);
        readonly int[] cueCounts=new int[3],lastCueSound=new int[3],lastCueTick=new int[3],marksThisTick=new int[3],soundEvents=new int[3];
        readonly AudioClip[] layerClips=new AudioClip[3];
        static readonly Color[] CueColors={new(.92f,.78f,.52f),new(1f,.94f,.76f),new(.67f,.94f,1f)};
        static readonly string[] CueNames={"砖面轻叩","灰缝松动","混凝土崩角"};
        AudioSource layerAudio;
        bool layerMuted;
        void InitLayerAudio(){
            if(!eye.TryGetComponent<AudioListener>(out _))eye.gameObject.AddComponent<AudioListener>();
            layerAudio=eye.gameObject.AddComponent<AudioSource>();layerAudio.playOnAwake=false;layerAudio.spatialBlend=0;
            const int rate=24000;
            for(int k=0;k<3;k++){
                float duration=k==0?.105f:k==1?.19f:.24f;
                float[] samples=new float[(int)(duration*rate)];
                var rng=new System.Random(950+k);float previous=0;
                for(int i=0;i<samples.Length;i++){
                    float t=(float)i/rate,n=(float)(rng.NextDouble()*2-1),hp=(n-previous)*.5f;previous=n;
                    float wave;
                    if(k==0)wave=.58f*Mathf.Sin(t*1571)*Mathf.Exp(-t*63)+.24f*hp*Mathf.Exp(-t*215);
                    else if(k==1)wave=.58f*hp*(.24f+.76f*Mathf.Pow(Mathf.Sin(t*85),4))*Mathf.Exp(-t*13);
                    else wave=.45f*n*Mathf.Exp(-t*40)+.39f*Mathf.Sin(t*812)*Mathf.Exp(-t*25)+
                        (t>.045f?.25f*hp*Mathf.Exp(-(t-.045f)*45):0);
                    samples[i]=wave*Mathf.Min(1,t*2400)*Mathf.Min(1,(duration-t)*400);
                }
                var clip=AudioClip.Create(CueNames[k],samples.Length,1,rate,false);
                clip.SetData(samples,0);layerClips[k]=clip;
            }
        }
        void LayerCue(Bay bay,LayerCueType kind,Vector3 at){
            int k=(int)kind;cueCounts[k]++;
            if(layerTrial?layerBays[layerIndex]!=bay:!NearFactoryPair(bay))return;
            if(!layerMuted&&tick-lastCueSound[k]>=4){lastCueSound[k]=tick;layerAudio.PlayOneShot(layerClips[k],.63f);soundEvents[k]++;}
            if(lastCueTick[k]!=tick){marksThisTick[k]=0;lastCueTick[k]=tick;}
            if(++marksThisTick[k]>5)return;
            if(layerMarks.Count>=36)layerMarks.RemoveAt(0);
            layerMarks.Add(new LayerMark{at=at,born=tick,bay=bay,kind=kind});
        }
        void ReadLayerCues(Bay bay){
            if(bay.SeamCue==null){bay.SeamCue=p=>LayerCue(bay,LayerCueType.Seam,p);bay.ChipCue=p=>LayerCue(bay,LayerCueType.Chip,p);}
            bay.clayCues?.Poll(bay.SeamCue,bay.ChipCue);
            bay.concreteCues?.Poll(bay.SeamCue,bay.ChipCue);
        }
        static void CueLine(Vector2 origin,Vector2 end,float width){
            var delta=end-origin;var matrix=GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,origin);
            GUI.DrawTexture(new Rect(origin.x,origin.y-width*.5f,delta.magnitude,width),Texture2D.whiteTexture);
            GUI.matrix=matrix;
        }
        void DrawLayerMarks(Bay bay){
            if(Event.current.type!=EventType.Repaint)return;
            Color original=GUI.color;
            for(int i=layerMarks.Count-1;i>=0;i--){
                var mark=layerMarks[i];float age=(tick-mark.born)*Time.fixedDeltaTime;
                if(age>.62f){layerMarks.RemoveAt(i);continue;}
                if(mark.bay!=bay)continue;
                var v=eye.WorldToScreenPoint(mark.at);if(v.z<=eye.nearClipPlane)continue;
                var p=new Vector2(v.x,Screen.height-v.y);
                Color color=CueColors[(int)mark.kind];color.a=(1-age/.62f)*.9f;GUI.color=color;
                float spread=2+age*18;
                if(mark.kind==LayerCueType.Tap){
                    CueLine(p-Vector2.one*(spread+3),p-Vector2.one*spread,2);
                    CueLine(p+Vector2.one*spread,p+Vector2.one*(spread+3),2);
                }else if(mark.kind==LayerCueType.Seam){
                    CueLine(p+new Vector2(-spread-5,0),p+new Vector2(-spread,1),2);
                    CueLine(p+new Vector2(spread,-1),p+new Vector2(spread+5,0),2);
                }else{
                    for(int j=0;j<3;j++){
                        float a=j*2.094f-.8f;var dir=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
                        CueLine(p+dir*(spread+1),p+dir*(spread+7),3);
                    }
                }
            }
            GUI.color=original;
        }
    }
}
