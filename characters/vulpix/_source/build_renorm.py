import importlib.util, os, statistics
import numpy as np
from PIL import Image, ImageDraw
spec = importlib.util.spec_from_file_location("bn", r"C:\Users\david\Documents\work\antigravity\deskdancer\characters\vulpix\_source\build_newsheets.py")
bn = importlib.util.module_from_spec(spec); spec.loader.exec_module(bn)

DOCS = r"C:\Users\david\.local\share\opencode\files\docs\deskdancer-vulpix-newsheets-20261213"
TARGET_H=270.0; GROUND=491; CENTRE_X=260

def extract(path, grid):
    img=Image.open(path).convert("RGB"); W,H=img.size; frames=[]
    for r in range(grid):
        for c in range(grid):
            cell=img.crop((c*W//grid,r*H//grid,(c+1)*W//grid,(r+1)*H//grid))
            arr=np.asarray(cell); alpha=bn.cutout(arr)
            frames.append(Image.fromarray(np.dstack([arr,alpha]),"RGBA"))
    return frames

def build(name, sheetfile, grid, mode, standing_idx, durations, loop):
    frames=extract(os.path.join(DOCS,sheetfile), grid)
    bboxes=[f.getchannel("A").getbbox() for f in frames]
    heights=[b[3]-b[1] for b in bboxes]
    ref=statistics.median(heights[i] for i in standing_idx)
    k=TARGET_H/ref
    print(f"{name}: standing ref={ref} (idx heights {[heights[i] for i in standing_idx]}), k={k:.4f}, mode={mode}")
    if mode=="single":
        med_cx=statistics.median((b[0]+b[2])/2 for b in bboxes)
        max_bot=max(b[3] for b in bboxes)
        Tx=CENTRE_X-med_cx*k; Ty=GROUND-max_bot*k
    canvas=[]
    for f,b in zip(frames,bboxes):
        pad=6
        x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
        crop=f.crop((x0,y0,x1,y1))
        nw=max(1,int(round(crop.width*k))); nh=max(1,int(round(crop.height*k)))
        rs=crop.resize((nw,nh), Image.LANCZOS)
        bx=(b[0]-x0)*k; by=(b[1]-y0)*k; bw=(b[2]-b[0])*k; bh=(b[3]-b[1])*k
        if mode=="bottom":
            dx=int(round(CENTRE_X-bw/2-bx)); dy=int(round(GROUND-bh-by))
        elif mode=="centre":
            dx=int(round(256-bw/2-bx)); dy=int(round(258-bh/2-by))
        elif mode=="single":
            dx=int(round(x0*k+Tx)); dy=int(round(y0*k+Ty))
        cnv=Image.new("RGBA",(512,512),(0,0,0,0)); cnv.alpha_composite(rs,(dx,dy))
        canvas.append(cnv)
    for i in standing_idx:
        nb=canvas[i].getchannel("A").getbbox()
        print(f"  standing frame {i}: canvas h={nb[3]-nb[1]} bbox={nb}")
    outdir=r"C:\Users\david\AppData\Local\Temp\opencode\vulpix_new"; os.makedirs(outdir,exist_ok=True)
    outfile={"mousing":"action_mousing_dive.webp","star":"dance_star_jump.webp","run":"run.webp"}[name]
    p=os.path.join(outdir,outfile)
    canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durations, loop=loop, lossless=True, method=6)
    print(" saved",p,os.path.getsize(p))
    # QA contact
    cols=9 if len(canvas)>4 else len(canvas); rows=(len(canvas)+cols-1)//cols; cell=224
    sheet=Image.new("RGB",(cols*cell,rows*(cell+18)),(140,140,140)); d=ImageDraw.Draw(sheet)
    for idx,fr in enumerate(canvas):
        r,c=divmod(idx,cols); t=fr.copy(); t.thumbnail((cell,cell))
        x,y=c*cell,r*(cell+18); sheet.paste(t,(x,y),t); d.text((x+5,y+cell+3),f"f{idx}",fill=(255,255,255))
    sheet.save(os.path.join(outdir,f"renorm_{name}_qa.png"))
    return p

build("mousing","mousing-dive-3x3.jpg",3,"bottom",[0,8],[350,180,180,160,140,140,180,220,350],1)
build("star","star-jump-3x3.jpg",3,"centre",[0,8],[130,130,130,140,180,180,140,130,130],0)
build("run","run-3x3.jpg",3,"single",[1,3],[120]*9,0)
print("done")
