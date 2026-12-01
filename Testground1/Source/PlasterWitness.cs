using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        IEnumerator ExercisePlasterGallery(){
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            Directory.CreateDirectory(villageOutput);
            void Advance(int n){
                accessStepping=true;try{for(int i=0;i<n;i++)FixedUpdate();}finally{accessStepping=false;}
                Physics.SyncTransforms();
            }
            void Frame(Vector3 from,Vector3 to)=>eye.transform.SetPositionAndRotation(from,Quaternion.LookRotation(to-from));
            var results=new List<object>();
            var initial=coupons.Select(w=>beamSheets[w.Wall].Total).ToArray();
            HouseRequire(initial.Length==2 && initial[0]==initial[1],"Coupon fracture patterns differ");
            Advance(12);
            foreach(var w in coupons){
                var coat=beamSheets[w.Wall];int before=coat.Attached;
                var ray=new Ray(w.transform.TransformPoint(new Vector3(-.52f,1.21f,-.77f)),w.transform.forward);
                HouseRequire(Physics.Raycast(ray,out var hit,1.15f)&&w.Targets.TryGetValue(hit.collider,out _),"Coupon missing material receiver");
                AimAction(ray,1,0);Advance(40);
                bool still=Physics.Raycast(ray,out var last,1.15f)&&w.Targets.ContainsKey(last.collider);
                bool cover=RenderedCover(coat.VisibleMeshes(),ray,.9f);
                results.Add(new{wall=w.name,before,after=coat.Attached,coat.StrikeCount,coat.Torn,still,cover});
                File.WriteAllText(Path.Combine(villageOutput,"samples.json"),JsonConvert.SerializeObject(results,Formatting.Indented));
                int released=before-coat.Attached;
                HouseRequire(before==coat.Total && coat.StrikeCount==1 && released>=1 && released<=4 &&
                    (w.Wall.IsSoftMasonry?released==1:w.Wall.Pieces.Any(p=>p.Chip)||released==1) && still&&!cover,"Coupon tap failed "+w.name);
            }
            var centre=(coupons[0].transform.position+coupons[1].transform.position)*.5f;
            Frame(centre+new Vector3(0,1.7f,-8),centre+Vector3.up);yield return new WaitForEndOfFrame();SaveHouseFrame("coupons");
            var artRows=new List<object>();
            if(!factoryPlaster){
                HouseRequire(beamSheets.Count==18 && finish.All(t=>t.externalAttachment),"Finish contains leftover legacy backing");
                HouseRequire(coatRoot.GetComponentsInChildren<Collider>(true).Length==0,"Decorative collider");
                for(int i=0;i<sculptures.Count;i++){
                    var art=sculptures[i];var pos=i==0?village[0].root.position+new Vector3(7,0,-7):village[0].root.position+new Vector3(16,0,-6);
                    var aim=pos+(i==0?new Vector3(.095f,.82f,0):new Vector3(0,1.05f,.32f));
                    var dir=i==0?Vector3.forward:Vector3.right;
                    var origin=aim-dir*(i==0?2.1f:4.8f);
                    Frame(aim-dir*(i==0?3.3f:7.4f)+new Vector3(i==0?1.12f:0,1.1f,i==0?0:-3.1f),aim);
                    yield return new WaitForEndOfFrame();SaveHouseFrame("volume-"+i+"-intact");
                    var ray=new Ray(origin,dir);
                    AimAction(ray,3,0);Advance(55);
                    int one=art.Released,roots=art.InnerReleased;
                    AimAction(ray,3,0);Advance(55);
                    int afterSecond=art.Released,innerAfterSecond=art.InnerReleased;
                    HouseRequire(Physics.Raycast(ray,out var coreHit,14f)&&TryPiece(coreHit.collider,out _),"No backing under gallery strike");
                    string coreName=coreHit.collider.name;
                    int extraHits=0;
                    bool Clear(){
                        float limit=coreHit.distance-.042f;PlasterVolume.Cell obstruction=null;art.Query(ray,ref limit,ref obstruction);
                        return obstruction==null;
                    }
                    while(!Clear() && extraHits<24){AimAction(ray,3,0);Advance(28);extraHits++;}
                    bool open=Clear();int priorContacts=contacts.Count;
                    AimAction(ray,3,0);Advance(55);
                    bool struckCore=contacts.Skip(priorContacts).Any(c=>c.piece>=0);
                    string otherCore=null;int otherSideHits=0;
                    if(i==1){
                        var other=new Ray(aim+dir*4.8f,-dir);
                        HouseRequire(Physics.Raycast(other,out var otherHit,12f)&&TryPiece(otherHit.collider,out var otherPiece)
                            && otherPiece.Owner.IsConcrete,"Missing concrete core on far side");
                        otherCore=otherHit.collider.name;
                        int before=contacts.Count;
                        while(contacts.Count==before && otherSideHits<24){AimAction(other,3,0);Advance(36);otherSideHits++;}
                        HouseRequire(otherSideHits>=2 && contacts.Skip(before).Any(c=>c.piece>=0),"Far paint did not clear the concrete");
                    }
                    artRows.Add(new{index=i,art.Count,afterFirst=one,rootsAfterFirst=roots,afterSecond,InnerReleased=innerAfterSecond,
                        extraHits,open,struckCore,core=coreName,otherCore,otherSideHits,art.ArtworkMeshes,art.ArtworkTriangles,art.TextureSlots,art.Source});
                    File.WriteAllText(Path.Combine(villageOutput,"volumes.json"),JsonConvert.SerializeObject(artRows,Formatting.Indented));
                    HouseRequire(one==1 && open && struckCore && art.Released<art.Count && (i!=0||roots==0 && innerAfterSecond==1),"Volume ordering "+i);
                    yield return new WaitForEndOfFrame();SaveHouseFrame("volume-"+i+"-open");
                }
            }
            File.WriteAllText(Path.Combine(villageOutput,"witness.json"),JsonConvert.SerializeObject(new{passed=true,factoryPlaster,results,artRows,
                fullSheets=beamSheets.Count,patches=finish.Count,coverage=finish.GroupBy(t=>t.mesh.name.Substring(0,t.mesh.name.LastIndexOf('/'))).ToDictionary(g=>g.Key,g=>g.Count())},Formatting.Indented));
            Application.Quit(0);
        }
    }
}
