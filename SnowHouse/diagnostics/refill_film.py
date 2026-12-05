import argparse,json,subprocess
from pathlib import Path
from PIL import Image,ImageDraw,ImageFont
def make(root, candidate, out, ffmpeg):
    variants=["filmBefore-original",candidate+"-original","filmBefore-shifted",candidate+"-shifted"]
    labels=["原 CAD · 优化前","原 CAD · 优化后","窗洞右移 44 cm · 优化前","窗洞右移 44 cm · 优化后"]
    runs=[json.loads((root/n/"house-snow.json").read_text(encoding="utf-8-sig")) for n in variants]
    assert all(r["passed"] and r["filmFrame"]==71 and r["inputOrder"]==runs[0]["inputOrder"] for r in runs)
    title=ImageFont.truetype("C:/Windows/Fonts/msyh.ttc",23); small=ImageFont.truetype("C:/Windows/Fonts/msyh.ttc",19)
    timing=[("01-snow",18,"第一场雪 · 完整屋板遮住室内",False)]
    timing += [(f"frame-{i:04}",2,"停雪 · 同一串 87 个固定落点",False) for i in range(28,43)]
    timing += [("02-opening",24,"开洞后 · 第二场雪尚未开始",True)]
    timing += [(f"frame-{i:04}",2,"第二场雪 · 看门内残块之间的地面",True) for i in range(43,71)]
    timing += [("03-refill",35,"第二场雪结束 · 洞下积雪，屋顶下仍干",True),("03-refill",30,"同一机位全景 · 两组都保留真实落块",False)]
    cmd=[ffmpeg,"-v","error","-y","-f","rawvideo","-pix_fmt","rgb24","-s","1280x824","-r","15","-i","-","-an","-c:v","libx264","-crf","17","-pix_fmt","yuv420p","-movflags","+faststart",str(out)]
    proc=subprocess.Popen(cmd,stdin=subprocess.PIPE)
    for stem,repeat,caption,close in timing:
        img=Image.new("RGB",(1280,824),"#142326"); draw=ImageDraw.Draw(img)
        for i,n in enumerate(variants):
            x=i%2*640;y=i//2*388
            draw.text((x+12,y+3),labels[i],font=small,fill="white")
            with Image.open(root/n/(stem+".png")) as src:
                rect=(530,393,980,643) if close else (0,102,1280,800)
                img.paste(src.crop(rect).resize((640,354),Image.Resampling.LANCZOS),(x,y+31))
        draw.text((12,782),caption,font=title,fill="white")
        draw.text((949,786),"降雪加速回放 · 性能单独测量",font=small,fill="#c5dbda")
        if stem=="03-refill" and close: img.save(out.with_suffix(".jpg"),quality=87)
        data=img.tobytes()
        for _ in range(repeat):proc.stdin.write(data)
    proc.stdin.close()
    if proc.wait():raise RuntimeError("encode failed")
    subprocess.run([ffmpeg,"-v","error","-i",out,"-f","null","-"],check=True)
if __name__=="__main__":
    ap=argparse.ArgumentParser()
    ap.add_argument("root",type=Path);ap.add_argument("candidate");ap.add_argument("output",type=Path);ap.add_argument("ffmpeg")
    args=ap.parse_args();make(args.root,args.candidate,args.output,args.ffmpeg)
