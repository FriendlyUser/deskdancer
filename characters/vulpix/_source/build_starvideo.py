import os, subprocess, struct, statistics
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

V = r"C:\Users\david\Downloads\gemini_generated_video_1a1365cd.mp4"
FRDIR = r"C:\Users\david\AppData\Local\Temp\opencode\star_segment"
os.makedirs(FRDIR, exist_ok=True)
# orig frames 120..168 (1-based) = n 119..167 zero-based, native res
subprocess.run(["ffmpeg","-y","-v","error","-i",V,"-vf","select='between(n\,119\,167)'","-vsync","vfr",os.path.join(FRDIR,"f%04d.png")],check=True)
files=sorted(os.listdir(FRDIR)); print("segment frames",len(files))
TARGET_H=270.0; GROUND=491; CENTRE_X=260

def green_cutout(rgb):
    im=rgb.astype(int); R,Gc,B=im[:,:,0],im[:,:,1],im[:,:,2]
    lum=im.mean(axis=2)
    bg_like=(Gc>R+25)&(Gc>B+20)&(Gc>90)
    lab,n=ndimage.label(bg_like)
    border=set(np.unique(np.concatenate([lab[0,:],lab[-1,:],lab[:,0],lab[:,-1]])))-{0}
    fg=~np.isin(lab,list(border))
    flab,fn=ndimage.label(fg)
    sizes=ndimage.sum(fg,flab,range(1,fn+1))
    largest=int(np.argmax(sizes))+1
    dist=ndimage.distance_transform_edt(flab!=largest)
    keep=[largest]; objs=ndimage.find_objects(flab); H,W=fg.shape
    for i in range(1,fn+1):
        if i==largest or sizes[i-1]<40: continue
        s=objs[i-1]
        if s[0].start==0 or s[1].start==0 or s[0].stop>=H or s[1].stop>=W: continue
        comp=(flab[s]==i)
        if dist[s][comp].min()>60: continue
        ml=lum[s][comp].mean(); md=(B[s]-R[s])[comp].mean(); mr=(R[s]-B[s])[comp].mean()
        pale = ml>150 and md>-10
        gold = ml>140 and mr>30
        if not (pale or gold): continue
        keep.append(i)
    fg2=np.isin(flab,keep)
    fg2=ndimage.binary_fill_holes(fg2)
    strong_green=(Gc>R+25)&(Gc>B+20)&(Gc>90)
    fg2=fg2 & ~strong_green
    s=objs[largest-1]
    char_bbox=(s[1].start,s[0].start,s[1].stop,s[0].stop)
    fg2=ndimage.binary_erosion(fg2,iterations=2)
    alpha=Image.fromarray((fg2.astype(np.uint8)*255)).filter(ImageFilter.GaussianBlur(1.0))
    return np.asarray(alpha), char_bbox

sel=files[::2]
frames=[]
for fn in sel:
    arr=np.asarray(Image.open(os.path.join(FRDIR,fn)).convert("RGB"))
    alpha,charb=green_cutout(arr)
    fr=Image.fromarray(np.dstack([arr,alpha]),"RGBA")
    frames.append((fn,fr,charb))
standing=[frames[0][2], frames[-1][2]]
standing_h=statistics.median(c[3]-c[1] for c in standing)
k=TARGET_H/standing_h
med_cx=statistics.median((c[0]+c[2])/2 for c in standing)
ground_bot=statistics.median(c[3] for c in standing)
Tx=CENTRE_X-med_cx*k; Ty=GROUND-ground_bot*k
print(f"selected {len(frames)} standing_h={standing_h} k={k:.4f} med_cx={med_cx} ground_bot={ground_bot} Tx={Tx:.1f} Ty={Ty:.1f}")
canvas=[]
for fn,f,c in frames:
    b=f.getchannel("A").getbbox(); pad=8
    x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
    crop=f.crop((x0,y0,x1,y1))
    nw=max(1,int(round(crop.width*k))); nh=max(1,int(round(crop.height*k)))
    rs=crop.resize((nw,nh), Image.LANCZOS)
    dx=int(round(x0*k+Tx)); dy=int(round(y0*k+Ty))
    cnv=Image.new("RGBA",(512,512),(0,0,0,0)); cnv.alpha_composite(rs,(dx,dy))
    canvas.append(cnv)
    print(fn,"char",c,"canvas alpha",cnv.getchannel("A").getbbox())
durs=[83]*len(canvas)
outdir=r"C:\Users\david\AppData\Local\Temp\opencode\vulpix_new"; os.makedirs(outdir,exist_ok=True)
p=os.path.join(outdir,"dance_star_jump.webp")
canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durs, loop=0, lossless=True, method=6)
print("saved",p,os.path.getsize(p),"frames",len(canvas))
data=open(p,"rb").read(); print("ANMF",data.count(b"ANMF"))
cols=5; rows=(len(canvas)+cols-1)//cols; cell=256
sheet=Image.new("RGB",(cols*cell,rows*(cell+20)),(140,140,140)); d=ImageDraw.Draw(sheet)
for idx,fr in enumerate(canvas):
    r,c=divmod(idx,cols); t=fr.copy(); t.thumbnail((cell,cell))
    x,y=c*cell,r*(cell+20); sheet.paste(t,(x,y),t); d.text((x+6,y+cell+4),sel[idx],fill=(255,255,255))
sheet.save(os.path.join(outdir,"starvideo_qa.png")); print("qa saved")
