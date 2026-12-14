import os, statistics, struct
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

SHEETS={
 "idle": (r"C:\Users\david\.local\share\opencode\blobs\c3d780c04e0f81a78d5988aebc83f98b5b7f94839dc216804f46aedf66d03f0b", 408, 490, [120,120,120,120,90,90,90,120,120,120,120,120,120,120,120,120]),
 "sit": (r"C:\Users\david\.local\share\opencode\blobs\016e15b83e49ddb25b02d4bf22ee93f253f9ab5695072acccd2fd95480b77395", 407, 491, [120,120,120,120,90,90,120,120,120,120,120,120,120,120,120,120]),
 "walk": (r"C:\Users\david\.local\share\opencode\blobs\71b5338d6d0c114900f75f463c6d92c1df1fd54cb24c7deb6f65dc718d7e97ea", 408, 491, [60]*16),
}
G=4; CENTRE_X=256

def green_cutout(rgb):
    im=rgb.astype(int); R,Gc,B=im[:,:,0],im[:,:,1],im[:,:,2]
    bg_like=(Gc>R+25)&(Gc>B+20)&(Gc>90)
    lab,n=ndimage.label(bg_like)
    border=set(np.unique(np.concatenate([lab[0,:],lab[-1,:],lab[:,0],lab[:,-1]])))-{0}
    fg=~np.isin(lab,list(border))
    flab,fn=ndimage.label(fg)
    sizes=ndimage.sum(fg,flab,range(1,fn+1))
    largest=int(np.argmax(sizes))+1
    fg2=(flab==largest)
    fg2=ndimage.binary_fill_holes(fg2)
    strong_green=(Gc>R+25)&(Gc>B+20)&(Gc>90)
    fg2=fg2 & ~strong_green
    s=ndimage.find_objects(flab)[largest-1]
    char=(s[1].start,s[0].start,s[1].stop,s[0].stop)
    fg2=ndimage.binary_erosion(fg2,iterations=2)
    alpha=Image.fromarray((fg2.astype(np.uint8)*255)).filter(ImageFilter.GaussianBlur(1.0))
    return np.asarray(alpha), char

def extract(path):
    img=Image.open(path).convert("RGB"); W,H=img.size; frames=[]
    for r in range(G):
        for c in range(G):
            cell=img.crop((c*W//G,r*H//G,(c+1)*W//G,(r+1)*H//G))
            arr=np.asarray(cell); alpha,char=green_cutout(arr)
            frames.append((Image.fromarray(np.dstack([arr,alpha]),"RGBA"), char))
    return frames

outdir=r"C:\Users\david\AppData\Local\Temp\opencode\deer_new"; os.makedirs(outdir,exist_ok=True)
for name,(path,target_h,ground_bot,durs) in SHEETS.items():
    frames=extract(path)
    if name=="walk":
        bots=[c[3] for _,c in frames]; maxbot=max(bots)
        contact=[c for _,c in frames if c[3]>=maxbot-6]
        ref=statistics.median(c[3]-c[1] for c in contact)
        k=target_h/ref
        med_cx=statistics.median((c[0]+c[2])/2 for c in contact)
        gbot=statistics.median(c[3] for c in contact)
        Tx=CENTRE_X-med_cx*k; Ty=ground_bot-gbot*k
        print(f"{name}: contact ref={ref} n={len(contact)} k={k:.4f} Tx={Tx:.1f} Ty={Ty:.1f}")
    else:
        ref=statistics.median(c[3]-c[1] for _,c in frames)
        k=target_h/ref
        print(f"{name}: ref median={ref} k={k:.4f}")
    canvas=[]
    for f,c in frames:
        b=f.getchannel("A").getbbox(); pad=6
        x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
        crop=f.crop((x0,y0,x1,y1))
        kk=(target_h/(c[3]-c[1])) if name=="sit" else k
        nw=max(1,int(round(crop.width*kk))); nh=max(1,int(round(crop.height*kk)))
        rs=crop.resize((nw,nh), Image.LANCZOS)
        if name=="walk":
            dx=int(round(x0*k+Tx)); dy=int(round(y0*k+Ty))
        else:
            # per-frame: char centre x -> 256, char bottom -> ground_bot
            dx=int(round(CENTRE_X + (x0-(c[0]+c[2])/2)*kk)); dy=int(round(ground_bot + (y0-c[3])*kk))
        cnv=Image.new("RGBA",(512,512),(0,0,0,0)); cnv.alpha_composite(rs,(dx,dy))
        canvas.append(cnv)
    for i in [0,len(canvas)//2,len(canvas)-1]:
        nb=canvas[i].getchannel("A").getbbox(); print(f"  f{i} canvas alpha {nb} h={nb[3]-nb[1]}")
    p=os.path.join(outdir,name+".webp")
    canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durs, loop=0, lossless=True, method=6)
    print(" saved",p,os.path.getsize(p),"frames",len(canvas),"total_ms",sum(durs))
    # QA
    cols=8; rows=2; cell=224
    sheet=Image.new("RGB",(cols*cell,rows*(cell+18)),(140,140,140)); d=ImageDraw.Draw(sheet)
    for idx,fr in enumerate(canvas):
        r,c=divmod(idx,cols); t=fr.copy(); t.thumbnail((cell,cell))
        x,y=c*cell,r*(cell+18); sheet.paste(t,(x,y),t); d.text((x+4,y+cell+3),f"f{idx}",fill=(255,255,255))
    sheet.save(os.path.join(outdir,f"qa_{name}.png"))
print("done")
