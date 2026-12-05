"""Make a two-column edit of the Unity captures (Pillow and FFmpeg required)."""
import argparse
import json
from pathlib import Path
import subprocess
from PIL import Image, ImageDraw, ImageFont

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("shifted", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--font", default="C:/Windows/Fonts/msyh.ttc")
    args = parser.parse_args()
    roots = (args.original,args.shifted)
    reports = [json.loads((p/"house-snow.json").read_text(encoding="utf-8-sig")) for p in roots]
    if not all(d["passed"] and d["film"] and d["filmFrame"]==71 for d in reports) or reports[0]["inputOrder"]!=reports[1]["inputOrder"]:
        raise ValueError("Expected matching, complete on-camera runs")
    title = ImageFont.truetype(args.font,28)
    label = ImageFont.truetype(args.font,22)
    # Hold the actual key frames between the time-compressed snowfall and impact sequences.
    timeline = [(f"frame-{i:04}",1,"第一场雪落在完整屋板上") for i in range(28)]
    timeline += [("01-snow",24,"完整屋板挡雪，门内地面仍干")]
    timeline += [(f"frame-{i:04}",2,"停雪，三组相同落点敲开右侧屋板") for i in range(28,43)]
    timeline += [("02-opening",24,"屋板已开洞，洞下尚未积雪")]
    timeline += [(f"frame-{i:04}",2,"第二场雪从开口落进屋内") for i in range(43,71)]
    timeline += [("03-refill",42,"洞下积雪，旁边有屋顶的地方仍干")]
    timeline += [("02-opening",30,"门内局部放大 · 停雪，残块周围仍干"),("03-refill",45,"同一位置 · 再次降雪后，开口下的地面变白")]
    command=[args.ffmpeg,"-hide_banner","-loglevel","error","-y","-f","rawvideo","-pix_fmt","rgb24",
             "-s","1600x536","-r","15","-i","-","-an","-c:v","libx264","-crf","17","-pix_fmt","yuv420p","-movflags","+faststart",str(args.output)]
    with subprocess.Popen(command,stdin=subprocess.PIPE) as process:
        for stem,repeat,caption in timeline:
            frame=Image.new("RGB",(1600,536),"#152321")
            draw=ImageDraw.Draw(frame)
            for idx,root in enumerate(roots):
                with Image.open(root/(stem+".png")) as src:
                    crop=(552,411,975,634) if "局部放大" in caption or "同一位置" in caption else (0,125,1280,800)
                    view=src.crop(crop).resize((800,422),Image.Resampling.LANCZOS)
                x=idx*800
                frame.paste(view,(x,49))
                draw.text((x+18,7),("原墙","前墙窗洞右移 0.44 米")[idx],font=label,fill="white")
            draw.text((18,480),caption,font=title,fill="white")
            draw.text((1280,484),"固定机位 · 降雪加速",font=label,fill="#d3ddd8")
            raw=frame.tobytes()
            for _ in range(repeat):
                process.stdin.write(raw)
        process.stdin.close()
        if process.wait():
            raise RuntimeError("Video encoding failed")

if __name__=="__main__":
    main()
