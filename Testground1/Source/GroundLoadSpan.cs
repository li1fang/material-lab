using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Clock=System.Diagnostics.Stopwatch;

namespace DormPlay
{
    public sealed partial class GroundLab
    {
        static readonly string[] spanLabels={"两端承托","单侧窄接头","同一窄接头＋真实残砖","完整墙基准"};
        bool spanMode;
        int spanCase;
        bool spanStarted;
        Specimen.Piece spanTip,spanProp;
        readonly List<double> spanCosts=new(), spanFrames=new();
        SpanReport spanReport;
        float tipStart,tailLow,tailHigh;
        const int SpanTicks=215;
        [Serializable] sealed class SpanReport {
            public bool passed;
            public int condition,initialPieces,trackedPiece,donor=-1,donorBody=-1,firstBreakTick=-1,lastHitTick=-1,hits,
                mortarFailed,bricksFailed,splitBefore,splitAfter,firstBreakEdge=-1,firstPropTick=-1,finalBearing=-1,
                stabilitySamples,bearingSamples,loadChecks,steps;
            public int immediateMortarBreaks,immediateBrickBreaks;
            public List<int> hitPieces=new(),hitTicks=new();
            public string firstBreak="none",error;
            public Vector3[] ballOrigins;
            public int[] launchTicks,levels;
            public float fallM,tailMotionM,peakFallM;
            public double stepP50Ms,stepP95Ms,stepP99Ms,renderIntervalP95Ms;
        }
        void BeginSpan(string[] args){
            int index=Array.IndexOf(args,"--span-case");
            spanCase=index<0?0:int.Parse(args[index+1]);
            if(spanCase<0||spanCase>3)throw new InvalidDataException("Invalid span fixture");
            if(args.Contains("--span-missing-impact")){
                var probe=wall.Pieces.First();
                wallRuntime.Targets.Remove(probe.Hull);
                wall.ValidateSoftMaterial();
                throw new InvalidDataException("S material guard missed missing impact dispatch");
            }
            ResetSpan(false);
            Debug.Log("S_SPAN_READY "+spanCase);
            if(seamOutput!=null)StartCoroutine(VerifySpan());
        }
        void ResetSpan(bool remount=true){
            if(remount)ResetSeam(true);
            seamReplay=false;spanStarted=false;nextSeamShot=0;
            field.position-=Vector3.up*.011f;
            Physics.SyncTransforms();
            spanTip=spanProp=null;
            if(spanCase!=3)(spanTip,spanProp)=wall.PrepareOpening(spanCase);
            else spanTip=wall.Pieces.First(p=>p.Brick.Row==1);

            Physics.SyncTransforms();
            tipStart=SpanTipHeight();
            tailLow=float.PositiveInfinity;tailHigh=float.NegativeInfinity;
            spanMortarBefore=wall.IntactMortarCount;spanSplitBefore=wall.SplitBricks;
            seamTape.Clear();
            QueueSeamBall(new Vector3(.80f,.365f,0),1,1,.68f);
            QueueSeamBall(new Vector3(.77f,.365f,0),1,6,.68f);
            spanReport=new SpanReport{condition=spanCase,initialPieces=wall.Pieces.Count,trackedPiece=spanTip.Id,
                donor=spanProp?.Id??-1,donorBody=spanProp?.Group?spanProp.Group.GetComponent<BrickBearingContacts>().SourcePiece:-1,
                splitBefore=wall.SplitBricks,ballOrigins=seamTape.Select(s=>s.origin).ToArray(),
                launchTicks=seamTape.Select(s=>s.tick).ToArray(),levels=seamTape.Select(s=>s.power).ToArray()};
            spanCosts.Clear();spanFrames.Clear();
        }
        void RecordSpanHit(Specimen.Piece piece){
            spanReport.hitPieces.Add(piece.Id);
            spanReport.hitTicks.Add(seamTick);
            int mortar=wall.IntactMortarCount,split=wall.SplitBricks;
            spanReport.immediateMortarBreaks+=Math.Max(0,spanMortarBefore-mortar);
            spanReport.immediateBrickBreaks+=Math.Max(0,split-spanSplitBefore);
            spanMortarBefore=mortar;spanSplitBefore=split;
        }
        int spanMortarBefore,spanSplitBefore;
        float SpanTipHeight(){
            var body=spanTip.Group;
            if(!body)return spanTip.T.position.y;
            return (body.position+body.rotation*body.transform.InverseTransformPoint(spanTip.T.position)).y;
        }
        void SpanStep(){
            if(!spanStarted&&!seamReplay)return;
            int hits=seamResult.leftHits+seamResult.rightHits;
            long start=Clock.GetTimestamp();
            SeamStep();
            spanCosts.Add((Clock.GetTimestamp()-start)*1000.0/Clock.Frequency);
            if(spanCosts.Count>SpanTicks*2)spanCosts.RemoveRange(0,SpanTicks);
            spanReport.hits=seamResult.leftHits+seamResult.rightHits;
            if(spanReport.hits>hits)spanReport.lastHitTick=seamTick;
            if(wall.FirstGravityFailure!=null){spanMortarBefore=wall.IntactMortarCount;spanSplitBefore=wall.SplitBricks;}
            if(spanReport.firstBreakTick<0&&wall.FirstGravityFailure!=null){
                spanReport.firstBreakTick=seamTick;spanReport.firstBreak=wall.FirstGravityFailure;
                spanReport.firstBreakEdge=wall.LastFailedEdge;
            }
            float y=SpanTipHeight();
            spanReport.fallM=tipStart-y;
            spanReport.peakFallM=Mathf.Max(spanReport.peakFallM,spanReport.fallM);
            if(spanProp!=null&&wall.LastBearingId==spanProp.Id&&spanReport.firstPropTick<0)spanReport.firstPropTick=seamTick;
            if(seamTick>SpanTicks-75&&seamTick<=SpanTicks){
                tailLow=Mathf.Min(tailLow,y);tailHigh=Mathf.Max(tailHigh,y);spanReport.stabilitySamples++;
                if(spanProp!=null&&wall.LastBearingId==spanProp.Id)spanReport.bearingSamples++;
            }
        }
        IEnumerator VerifySpan(){
            while(!UnityEngine.Rendering.SplashScreen.isFinished)yield return null;
            for(int i=0;i<15;i++)yield return null;
            seamReplay=true;
            while(seamTick<SpanTicks){
                long frameStart=Clock.GetTimestamp();SpanStep();yield return null;
                if(seamTick>5)spanFrames.Add((Clock.GetTimestamp()-frameStart)*1000d/Clock.Frequency);
            }
            spanReport.steps=seamTick;
            spanReport.loadChecks=wall.GravityChecks;
            spanReport.finalBearing=wall.LastBearingId;spanReport.mortarFailed=wall.GravityMortar;
            spanReport.bricksFailed=wall.GravityBrick;spanReport.splitAfter=wall.SplitBricks;
            spanReport.tailMotionM=tailHigh-tailLow;
            double Quantile(List<double> v,float f)=>v.OrderBy(x=>x).ElementAt((int)Math.Ceiling(v.Count*f)-1);
            spanReport.stepP50Ms=Quantile(spanCosts,.5f);spanReport.stepP95Ms=Quantile(spanCosts,.95f);
            spanReport.stepP99Ms=Quantile(spanCosts,.99f);spanReport.renderIntervalP95Ms=Quantile(spanFrames,.95f);
            bool expected=spanCase switch {
                1=>spanReport.firstBreakTick>spanReport.lastHitTick&&spanReport.fallM>.10f,
                2=>spanProp.Group&&spanReport.bearingSamples>=70&&spanReport.peakFallM<.025f,
                _=>spanReport.firstBreakTick<0&&spanReport.peakFallM<.025f
            };
            spanReport.passed=expected&&seamCursor==2&&spanReport.hits==2&&spanReport.lastHitTick>0&&
                spanReport.lastHitTick<seamTick-100&&spanReport.tailMotionM<.012f&&spanReport.loadChecks>0;
            File.WriteAllText(seamOutput,JsonUtility.ToJson(spanReport,true));Application.Quit(spanReport.passed?0:1);
        }
        void SpanInput(){
            for(int i=0;i<4;i++)if(Input.GetKeyDown(KeyCode.Alpha1+i)){spanCase=i;ResetSpan();}
            if(Input.GetKeyDown(KeyCode.R))ResetSpan();
            if(Input.GetKeyDown(KeyCode.Space)){ResetSpan();seamReplay=true;}
            if(Input.mouseScrollDelta.y!=0)seamPower=Mathf.Clamp(seamPower+(int)Mathf.Sign(Input.mouseScrollDelta.y),1,10);
            if(Input.GetMouseButton(0)&&Time.time>=nextSeamShot){
                spanStarted=true;nextSeamShot=Time.time+.15f;var ray=eye.ScreenPointToRay(Input.mousePosition);
                Spawn(new Shot{origin=ray.origin,direction=ray.direction,power=seamPower});
            }
        }
        void DrawSpan(){
            GUI.Box(new Rect(12,12,670,84),$"错层 S 墙   ·   {spanLabels[spanCase]}   ·   力度 {seamPower}   {(spanStarted||seamReplay?"":"待敲击")}");
            GUI.Label(new Rect(24,39,645,22),$"自重拉开灰缝 {wall.GravityMortar}    自重折断砖身 {wall.GravityBrick}    砖身共裂 {wall.SplitBricks}    残砖承托 {(wall.LastBearingId<0?"—":wall.LastBearingId.ToString())}");
            GUI.Label(new Rect(24,63,640,24),"1 两端   2 单侧   3 垫砖   4 完整墙   ·   左键敲击   滚轮调力   空格重放   R 复位");
        }
    }
}
