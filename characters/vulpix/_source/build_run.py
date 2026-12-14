import importlib.util, os, struct
import numpy as np
from PIL import Image, ImageDraw

spec = importlib.util.spec_from_file_location("bn", r"C:\Users\david\Documents\work\antigravity\deskdancer\characters\vulpix\_source\build_newsheets.py")
bn = importlib.util.module_from_spec(spec); spec.loader.exec_module(bn)

SHEET = r"C:\Users\david\.local\share\opencode\blobs\bbfe697245d4bf702757346f88d87b11f8b960738ebdc2ea071790af77e195d9"
GRID=3; TARGET_H=270.0; GROUND=491; CENTRE_X=260
img = Image.open(SHEET).convert("RGB"); W,H = img.size
frames=[]
for r in range(GRID):
    for c in range(GRID):
        cell = img.crop((c*W//GRID, r*H//GRID, (c+1)*W//GRID, (r+1)*H//GRID))
        arr = np.asarray(cell); alpha = bn.cutout(arr)
        frames.append(Image.fromarray(np.dstack([arr,alpha]), "RGBA"))

bboxes=[f.getchannel("A").getbbox() for f in frames]
max_h=max(b[3]-b[1] for b in bboxes)
k=TARGET_H/max_h
med_cx=sorted((b[0]+b[2])/2 for b in bboxes)[len(bboxes)//2]
max_bottom=max(b[3] for b in bboxes)
tx=CENTRE_X-med_cx*k; ty=GROUND-max_bottom*k
print(f"max_h={max_h} k={k:.4f} med_cx={med_cx} max_bottom={max_bottom} tx={tx:.1f} ty={ty:.1f}")

canvas=[]
for f,b in zip(frames,bboxes):
    pad=6
    x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
    crop=f.crop((x0,y0,x1,y1))
    nw=max(1,int(round(crop.width*k))); nh=max(1,int(round(crop.height*k)))
    rs=crop.resize((nw,nh), Image.LANCZOS)
    dx=int(round(x0*k+tx)); dy=int(round(y0*k+ty))
    cnv=Image.new("RGBA",(512,512),(0,0,0,0)); cnv.alpha_composite(rs,(dx,dy))
    canvas.append(cnv)
    nb=cnv.getchannel("A").getbbox()
    print(f"canvas bbox={nb} w={nb[2]-nb[0]} h={nb[3]-nb[1]}")

outdir=r"C:\Users\david\AppData\Local\Temp\opencode\vulpix_new"
os.makedirs(outdir,exist_ok=True)
p=os.path.join(outdir,"run.webp")
durs=[120]*9
canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durs, loop=0, lossless=True, method=6)
print("saved",p,os.path.getsize(p))
data=open(p,"rb").read(); print("ANMF",data.count(b"ANMF"))
# readback durations from ANMF headers
out=[]; i=12
while i < len(data)-8:
    typ=data[i:i+4]; ln=struct.unpack("<I",data[i+4:i+8])[0]
    if typ==b"ANMF": out.append(int.from_bytes(data[i+8+12:i+8+15],"little"))
    i+=8+ln+(ln&1)
print("durations",out)
# QA contact
sheet=Image.new("RGB",(9*256,278),(140,140,140)); dr=ImageDraw.Draw(sheet)
for idx,fr in enumerate(canvas):
    t=fr.copy(); t.thumbnail((256,256)); sheet.paste(t,(idx*256,0),t); dr.text((idx*256+6,260),f"f{idx}",fill=(255,255,255))
sheet.save(os.path.join(outdir,"run_qa.png")); print("qa saved")
