import importlib.util, os, struct
import numpy as np
from PIL import Image, ImageDraw
spec = importlib.util.spec_from_file_location("bn", r"C:\Users\david\Documents\work\antigravity\deskdancer\characters\vulpix\_source\build_newsheets.py")
bn = importlib.util.module_from_spec(spec); spec.loader.exec_module(bn)

ORDER = [
  ("fallasleep", r"C:\Users\david\.local\share\opencode\blobs\0dae0a53f065de7da4a7243f7f16f8c9c4e797f7d0ac279e7f9a8af3257a30cf", [900,850,1050,850,750,850,850,900,900]),
  ("asleep",     r"C:\Users\david\.local\share\opencode\blobs\e5d3f41df4de96a2419918e93214df27bf13c4020c86b893c7d27c172238f89e", [900]*9),
  ("wake",       r"C:\Users\david\.local\share\opencode\blobs\a7d516776189ccf538248a75770a22903cbb5ab2c75b686064e336bd39f2cd66", [900,750,750,850,750,850,750,850,1000]),
]
G=3; TARGET_H=270.0; GROUND=491; CENTRE_X=260

def extract(path):
    img=Image.open(path).convert("RGB"); W,H=img.size; out=[]
    for r in range(G):
        for c in range(G):
            cell=img.crop((c*W//G,r*H//G,(c+1)*W//G,(r+1)*H//G))
            arr=np.asarray(cell); alpha=bn.cutout(arr)
            out.append(Image.fromarray(np.dstack([arr,alpha]),"RGBA"))
    return out

sheets={name:extract(path) for name,path,_ in ORDER}
maxh={name:max(f.getchannel("A").getbbox()[3]-f.getchannel("A").getbbox()[1] for f in fr) for name,fr in sheets.items()}
k={name:TARGET_H/h for name,h in maxh.items()}
k["asleep"]=(k["fallasleep"]+k["wake"])/2
print("max heights",maxh); print("k",{n:round(v,4) for n,v in k.items()})

canvas=[]; durations=[]
for name,_,durs in ORDER:
    for f,dur in zip(sheets[name],durs):
        b=f.getchannel("A").getbbox(); kk=k[name]; pad=6
        x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
        crop=f.crop((x0,y0,x1,y1))
        nw=max(1,int(round(crop.width*kk))); nh=max(1,int(round(crop.height*kk)))
        rs=crop.resize((nw,nh), Image.LANCZOS)
        bw=(b[2]-b[0])*kk; bh=(b[3]-b[1])*kk
        dx=int(round(CENTRE_X-bw/2-(b[0]-x0)*kk)); dy=int(round(GROUND-bh-(b[1]-y0)*kk))
        cnv=Image.new("RGBA",(512,512),(0,0,0,0)); cnv.alpha_composite(rs,(dx,dy))
        canvas.append(cnv); durations.append(dur)
        nb=cnv.getchannel("A").getbbox()
        print(f"{name} canvas bbox={nb} w={nb[2]-nb[0]} h={nb[3]-nb[1]}")
print("frames",len(canvas),"total ms",sum(durations))

outdir=r"C:\Users\david\AppData\Local\Temp\opencode\vulpix_new"; os.makedirs(outdir,exist_ok=True)
p=os.path.join(outdir,"sleep.webp")
canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durations, loop=0, lossless=True, method=6)
print("saved",p,os.path.getsize(p))
data=open(p,"rb").read(); print("ANMF",data.count(b"ANMF"))
out=[]; i=12
while i < len(data)-8:
    typ=data[i:i+4]; ln=struct.unpack("<I",data[i+4:i+8])[0]
    if typ==b"ANMF": out.append(int.from_bytes(data[i+8+12:i+8+15],"little"))
    i+=8+ln+(ln&1)
print("durations",out)
cols=9; rows=3; cell=256
sheet=Image.new("RGB",(cols*cell,rows*(cell+20)),(140,140,140)); dr=ImageDraw.Draw(sheet)
for idx,fr in enumerate(canvas):
    r,c=divmod(idx,cols); t=fr.copy(); t.thumbnail((cell,cell))
    sheet.paste(t,(c*cell,r*(cell+20)),t); dr.text((c*cell+6,r*(cell+20)+cell+4),f"f{idx} {durations[idx]}ms",fill=(255,255,255))
sheet.save(os.path.join(outdir,"sleep2_qa.png")); print("qa saved")
