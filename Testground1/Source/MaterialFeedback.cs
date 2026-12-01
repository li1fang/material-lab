using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DormPlay
{
    internal sealed partial class Specimen
    {
        internal Action<Vector3,Vector3,int,int> CueSurface;
    }
    public sealed partial class GroundLab
    {
        sealed class MaterialCue {
            public int tick,id;
            public string material,kind,piece,surface;
            public float[] point,normal;
            public float magnitude,volume;
        }
        sealed class MaterialSound {
            public AudioClip clip;
            public float[] samples;
        }
        readonly List<MaterialCue> materialCues=new();
        readonly List<(int tick,int kind,float gain)> witnessSounds=new();
        readonly List<(Specimen.LayerCues reading,Action<Vector3,int> seam,Action<Specimen.Piece> spall)> cueWatch=new();
        readonly Dictionary<(int kind,Vector3Int position),int> lastCueByPlace=new();
        readonly AudioSource[] cueSpeakers=new AudioSource[8];
        readonly MaterialSound[] materialSounds=new MaterialSound[5];
        const int CueSampleRate=24000;
        ParticleSystem impactDust;
        int materialCueId,speakerIndex,visualTick,particlesIssued,particleCount;
        bool feedbackSound=true,feedbackDust=true;
        static bool demoRequested;
        static (bool sound,bool dust)? demoEffects;
        int demoStart=-1, demoShot;
        static readonly string[] MaterialCueNames={"轻叩","灰缝松动","崩角","落地","受压断裂","脱离"};
        void BeginMaterialFeedback(){
            if(!materialNext)return;
            var flags=GetHouseArg(Environment.GetCommandLineArgs(),"--material-effects")??"all";
            feedbackSound=flags!="mute" && flags!="off";feedbackDust=flags!="clean" && flags!="off";
            if(demoEffects is (bool sound,bool dust)){feedbackSound=sound;feedbackDust=dust;demoEffects=null;}
            if(!eye.GetComponent<AudioListener>())eye.gameObject.AddComponent<AudioListener>();
            var fx=new GameObject("材料反馈");fx.transform.SetParent(field,false);
            for(int i=0;i<cueSpeakers.Length;i++){
                var source=new GameObject("材料声源").AddComponent<AudioSource>();
                source.transform.SetParent(fx.transform,false);
                source.playOnAwake=false;source.spatialBlend=.80f;source.minDistance=2;source.maxDistance=26;
                cueSpeakers[i]=source;
            }
            for(int k=0;k<materialSounds.Length;k++){
                float duration=new[]{.085f,.16f,.23f,.17f,.34f}[k];
                var samples=new float[(int)(duration*CueSampleRate)];
                var random=new System.Random(184+k);
                float previous=0;
                for(int i=0;i<samples.Length;i++){
                    float t=i/(float)CueSampleRate,noise=(float)random.NextDouble()*2-1;
                    float frequency=new[]{590f,360f,205f,120f,78f}[k];
                    float roughness=k==0?.13f:k==1?.54f:.36f;
                    float wave=.52f*Mathf.Sin(2*Mathf.PI*t*frequency)*Mathf.Exp(-t*(k==0?58:26))+
                        roughness*(noise-previous*.66f)*Mathf.Exp(-t*(k==0?145:39));
                    samples[i]=wave*Mathf.Min(1,t*3000)*Mathf.Min(1,(duration-t)*400);
                    previous=noise;
                }
                var clip=AudioClip.Create(MaterialCueNames[k],samples.Length,1,CueSampleRate,false);
                clip.SetData(samples,0);materialSounds[k]=new MaterialSound{clip=clip,samples=samples};
            }
            impactDust=new GameObject("断口粉尘").AddComponent<ParticleSystem>();impactDust.transform.SetParent(fx.transform,false);
            var main=impactDust.main;
            main.playOnAwake=false;main.maxParticles=96;main.loop=true;
            main.simulationSpace=ParticleSystemSimulationSpace.World;main.gravityModifier=.17f;
            var emission=impactDust.emission;emission.enabled=false;
            var shape=impactDust.shape;shape.enabled=false;
            var fade=impactDust.colorOverLifetime;fade.enabled=true;
            var gradient=new Gradient();
            gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(.55f,.38f),new GradientAlphaKey(0,1)});
            fade.color=gradient;
            var renderer=impactDust.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode=ParticleSystemRenderMode.Billboard;
            var dustMaterial=new Material(Shader.Find("Particles/Standard Unlit")??Shader.Find("Sprites/Default"));
            dustMaterial.SetFloat("_Mode",2);dustMaterial.SetFloat("_SrcBlend",5);dustMaterial.SetFloat("_DstBlend",10);dustMaterial.SetFloat("_ZWrite",0);
            dustMaterial.renderQueue=3000;
            var sprite=new Texture2D(16,16,TextureFormat.RGBA32,false);
            var colors=new Color[256];
            for(int y=0;y<16;y++)for(int x=0;x<16;x++){
                float d=new Vector2((x-7.5f)/7.5f,(y-7.5f)/7.5f).magnitude;
                colors[y*16+x]=new Color(1,1,1,Mathf.Pow(Mathf.Max(0,1-d),1.4f));
            }
            sprite.SetPixels(colors);sprite.Apply();dustMaterial.mainTexture=sprite;renderer.sharedMaterial=dustMaterial;
            impactDust.Play();
            foreach(var wall in fixtures.Where(f=>f.Wall.IsSoftMasonry||f.Wall.IsConcrete).Distinct()){
                cueWatch.Add((new Specimen.LayerCues(wall.Wall),
                    (at,id)=>PostMaterialCue("S砖","灰缝松动",wall.name+"/"+id,at,Vector3.zero,1),
                    p=>PostMaterialCue("混凝土","崩角",wall.name+"/"+p.Id,p.ChipStart,Vector3.zero,p.Hits,p.ChipVolume)));
                if(wall.Wall.IsSoftMasonry)
                    wall.Wall.CueSurface=(point,direction,force,id)=>PostMaterialCue("S砖","轻叩",wall.name+"/"+id,point,direction,force);
            }
            if(demoRequested){
                demoRequested=false;GalleryGo(2);demoStart=connectionStep+20;
            }
        }
        void PostMaterialCue(string material,string kind,string piece,Vector3 point,Vector3 normal,float magnitude,float volume=0,string surface=null){
            if(!materialNext)return;
            int id=++materialCueId;
            if(accessProof)materialCues.Add(new MaterialCue{tick=connectionStep,id=id,material=material,kind=kind,piece=piece,
                point=new[]{point.x,point.y,point.z},normal=new[]{normal.x,normal.y,normal.z},magnitude=magnitude,volume=volume,surface=surface});
            int k=Array.IndexOf(MaterialCueNames,kind);
            if(k<0||k>=materialSounds.Length||!impactDust)return;
            var place=(k,Vector3Int.FloorToInt(point/.55f));
            if(lastCueByPlace.TryGetValue(place,out int last)&&connectionStep-last<3)return;
            if(lastCueByPlace.Count>384)lastCueByPlace.Clear();
            lastCueByPlace[place]=connectionStep;
            bool pairSound=PlayFactoryCue(piece,kind,point);
            if(feedbackSound&&!pairSound){
                float gain=k==0?.40f:k==2&&material=="石膏"
                    ?.50f+.23f*Mathf.InverseLerp(.001f,.011f,volume)
                    :k==3?.43f+.18f*Mathf.InverseLerp(1,4,magnitude):.53f;
                var source=cueSpeakers[speakerIndex++%cueSpeakers.Length];source.transform.position=point;
                source.PlayOneShot(materialSounds[k].clip,gain);
                if(accessProof)witnessSounds.Add((connectionStep,k,gain));
            }
            if(feedbackDust && k>=2 && k!=3){
                if(visualTick!=connectionStep){visualTick=connectionStep;particlesIssued=0;}
                int count=Math.Min(12-particlesIssued,Mathf.Clamp(Mathf.RoundToInt(4+volume*3200),4,9));
                var random=new System.Random(id);
                for(int i=0;i<count;i++){
                    float Range(float max)=>(float)(random.NextDouble()*2-1)*max;
                    impactDust.Emit(new ParticleSystem.EmitParams{position=point+normal*.021f,velocity=normal*.38f+
                        new Vector3(Range(.39f),.19f+Range(.24f),Range(.39f)),startLifetime=.42f+Range(.09f),
                        startSize=.10f+Range(.037f),startColor=new Color(.89f,.83f,.72f,.61f)},1);
                    particlesIssued++;
                    particleCount++;
                }
            }
        }
        void StepMaterialFeedback(){
            foreach(var entry in cueWatch)entry.reading.PollEffects(entry.seam,entry.spall);
            if(demoStart>=0 && demoShot<3 && connectionStep>=demoStart+demoShot*35){
                var centre=village[0].root.position+new Vector3(7,0,-7);
                AimAction(new Ray(centre+new Vector3(.095f,.82f,-2.1f),Vector3.forward),3,0);demoShot++;
            }
        }
        void MaterialFeedbackControls(){
            if(GUI.Button(new Rect(360,76,100,30),feedbackSound?"声音开":"声音关")){
                feedbackSound=!feedbackSound;
                if(!feedbackSound)foreach(var source in cueSpeakers)source.Stop();
            }
            if(GUI.Button(new Rect(466,76,100,30),feedbackDust?"粒子开":"粒子关")){
                feedbackDust=!feedbackDust;if(!feedbackDust)impactDust.Clear();
            }
            if(GUI.Button(new Rect(576,76,127,30),"重放旋转体试敲")){
                demoRequested=true;demoEffects=(feedbackSound,feedbackDust);UnityEngine.SceneManagement.SceneManager.LoadScene(gameObject.scene.name);
            }
        }
        bool MaterialControlAt(float x,float y)=>materialNext &&
            ((factoryCube!=null && AtFactoryPair && x>=12 && x<=240 && y>=155 && y<=187)||(x>=360&&x<=703&&y>=76&&y<=106)||(x>=12&&x<=12+116*galleryStops.Count&&y>=119&&y<=149)||
             (currentGalleryStop==bearingStart&&x>=12&&x<=360&&y>=155&&y<=184)||
             ((currentGalleryStop==liveBearingStop||currentGalleryStop==reinforcedBearingStop)&&x>=614&&x<=(flatPlaster?886:754)&&y>=155&&y<=184));
        // Save the events' audio clips at the same fixed-step time used in the captured frames.
        void SaveCueTrack(int firstTick,int frames){
            if(frames<1)return;
            var mix=new float[(int)(frames*Time.fixedDeltaTime*CueSampleRate)];
            foreach(var s in witnessSounds){
                int offset=Mathf.RoundToInt((s.tick-firstTick)*Time.fixedDeltaTime*CueSampleRate);
                var clip=materialSounds[s.kind].samples;
                for(int i=0;i<clip.Length&&offset+i<mix.Length;i++)if(offset+i>=0)mix[offset+i]+=clip[i]*s.gain;
            }
            using var stream=File.Create(Path.Combine(villageOutput,"material-audio.wav"));
            using var output=new BinaryWriter(stream);
            void Tag(string key)=>output.Write(System.Text.Encoding.ASCII.GetBytes(key));
            Tag("RIFF");output.Write(36+mix.Length*2);Tag("WAVE");Tag("fmt ");output.Write(16);
            output.Write((short)1);output.Write((short)1);output.Write(CueSampleRate);output.Write(CueSampleRate*2);
            output.Write((short)2);output.Write((short)16);Tag("data");output.Write(mix.Length*2);
            foreach(float v in mix)output.Write((short)(Mathf.Clamp(v,-1,1)*32767));
        }
    }
}
