import os, struct, statistics
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

FRDIR = r"C:\Users\david\AppData\Local\Temp\opencode\ice_segment"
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
        if i==largest or sizes[i-1]<60: continue
        s=objs[i-1]
        if s[0].start==0 or s[1].start==0 or s[0].stop>=H or s[1].stop>=W: continue
        comp=(flab[s]==i)
        if dist[s][comp].min()>50: continue
        if not (lum[s][comp].mean()>150 and (B[s]-R[s])[comp].mean()>-10): continue
        keep.append(i)
    fg2=np.isin(flab,keep)
    fg2=ndimage.binary_fill_holes(fg2)
    strong_green=(Gc>R+25)&(Gc>B+20)&(Gc>90)
    fg2=fg2 & ~strong_green  # green pockets enclosed by ring+body, and green fringe
    # character (largest component) bbox before erosion, for alignment
    s=objs[largest-1]
    char_bbox=(s[1].start,s[0].start,s[1].stop,s[0].stop)
    fg2=ndimage.binary_erosion(fg2,iterations=2)
    alpha=Image.fromarray((fg2.astype(np.uint8)*255)).filter(ImageFilter.GaussianBlur(1.0))
    return np.asarray(alpha), char_bbox

files=sorted(os.listdir(FRDIR))
sel=files[::2]  # every 2nd frame, 83ms each
frames=[]
for fn in sel:
    arr=np.asarray(Image.open(os.path.join(FRDIR,fn)).convert("RGB"))
    alpha,charb=green_cutout(arr)
    fr=Image.fromarray(np.dstack([arr,alpha]),"RGBA")
    frames.append((fn,fr,charb))
max_h=max(c[3]-c[1] for _,_,c in frames)
standing_h=statistics.median(c[3]-c[1] for _,_,c in frames[:3]+frames[-5:])
k=TARGET_H/standing_h
print('standing_h (first3+last5 median)',standing_h,'max_h',max_h)
print("frames",len(frames),"char max_h",max_h,"k",round(k,4))
import statistics
med_cx=statistics.median((c[0]+c[2])/2 for _,_,c in frames)
grounded=[c[3] for _,_,c in frames[:3]]+[c[3] for _,_,c in frames[-5:]]
ground_bot=statistics.median(grounded)
Tx=CENTRE_X-med_cx*k; Ty=GROUND-ground_bot*k
print('single transform med_cx',med_cx,'ground_bot',ground_bot,'Tx',round(Tx,1),'Ty',round(Ty,1))
canvas=[]
for fn,f,c in frames:
    b=f.getchannel("A").getbbox(); pad=8
    x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
    crop=f.crop((x0,y0,x1,y1))
    nw=max(1,int(round(crop.width*k))); nh=max(1,int(round(crop.height*k)))
    rs=crop.resize((nw,nh), Image.LANCZOS)
    # align by character bbox: char centre x -> 260, char bottom -> 491
    dx=int(round(x0*k+Tx)); dy=int(round(y0*k+Ty))
    # note: crop origin x0,y0 scaled; char coords in full frame -> canvas: dx + (char_cx-x0)*k = CENTRE_X
    cnv=Image.new("RGBA",(512,512),(0,0,0,0))
    # clip-safe paste
    cnv.alpha_composite(rs,(dx,dy))
    canvas.append(cnv)
    nb=cnv.getchannel("A").getbbox()
    print(fn,"char",c,"canvas alpha bbox",nb)
durs=[83]*len(canvas)
outdir=r"C:\Users\david\AppData\Local\Temp\opencode\vulpix_new"; os.makedirs(outdir,exist_ok=True)
p=os.path.join(outdir,"action_sig_ice_twirl.webp")
canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durs, loop=1, lossless=True, method=6)
print("saved",p,os.path.getsize(p))
data=open(p,"rb").read(); print("ANMF",data.count(b"ANMF"))
out=[]; i=12
while i < len(data)-8:
    typ=data[i:i+4]; ln=struct.unpack("<I",data[i+4:i+8])[0]
    if typ==b"ANMF": out.append(int.from_bytes(data[i+8+12:i+8+15],"little"))
    i+=8+ln+(ln&1)
print("durations",out)
cols=7; rows=(len(canvas)+cols-1)//cols; cell=256
sheet=Image.new("RGB",(cols*cell,rows*(cell+20)),(140,140,140)); d=ImageDraw.Draw(sheet)
for idx,fr in enumerate(canvas):
    r,c=divmod(idx,cols); t=fr.copy(); t.thumbnail((cell,cell))
    x,y=c*cell,r*(cell+20); sheet.paste(t,(x,y),t); d.text((x+6,y+cell+4),sel[idx],fill=(255,255,255))
sheet.save(os.path.join(outdir,"ice_qa.png")); print("qa saved")
