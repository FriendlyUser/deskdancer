import numpy as np, os, json, shutil
from PIL import Image, ImageFilter
from scipy import ndimage

BLOB = {
 "dive": r"C:\Users\david\.local\share\opencode\blobs\150f1c8b0ae6c030d1fbd7406ff1f2deb12c85cf33c8d0026abb49db235201a0",
 "star": r"C:\Users\david\.local\share\opencode\blobs\4ecb88e45236fee124f982740ec96d8ccdfd5587caa26e65f69c8778fc5884b4",
 "sit": r"C:\Users\david\.local\share\opencode\blobs\c0f5fe2cf6bb9604c7d4628ec41d53277d7a1d06587a1ea6e1928c93cf3400f4",
 "sleep": r"C:\Users\david\.local\share\opencode\blobs\ba986d8c492d4c233814795666fdf01d0da6446945b8bbf7a3183470cdff31cb",
}
GRIDS = {"dive":3,"star":3,"sit":2,"sleep":2}
TARGET_H = 270.0     # idle bbox height in the 512 canvas (all shipped clips normalise to this)
GROUND_BOTTOM = 491  # bbox bottom of the existing grounded clips in their 512 frames
CENTRE_X = 260       # idle bbox centre x

def cutout(cell_rgb):
    im = cell_rgb.astype(int)
    lum = im.mean(axis=2)
    gx = np.zeros(lum.shape, dtype=int); gy = np.zeros(lum.shape, dtype=int)
    gx[:, :-1] = np.abs(np.diff(im, axis=1)).max(axis=2)
    gy[:-1, :] = np.abs(np.diff(im, axis=0)).max(axis=2)
    gx2 = np.zeros(lum.shape, dtype=int); gy2 = np.zeros(lum.shape, dtype=int)
    gx2[:, 1:] = gx[:, :-1]; gy2[1:, :] = gy[:-1, :]
    grad = np.maximum(np.maximum(gx,gx2), np.maximum(gy,gy2))
    barrier = (grad > 20) | (lum < 120)
    barrier = ndimage.binary_dilation(barrier, iterations=3)
    lab, n = ndimage.label(~barrier)
    border = set(np.unique(np.concatenate([lab[0,:],lab[-1,:],lab[:,0],lab[:,-1]])))-{0}
    fg = ~np.isin(lab, list(border))
    flab, fn = ndimage.label(fg)
    if fn==0: return np.zeros(fg.shape,dtype=np.uint8)
    sizes = ndimage.sum(fg, flab, range(1,fn+1))
    largest = int(np.argmax(sizes))+1
    dist = ndimage.distance_transform_edt(flab!=largest)
    keep=[largest]; objs = ndimage.find_objects(flab); H,W = fg.shape
    lumf = lum; Rf = im[:,:,0].astype(int); Bf = im[:,:,2].astype(int)
    for i in range(1,fn+1):
        if i==largest or sizes[i-1]<400: continue
        s=objs[i-1]
        if s[0].start==0 or s[1].start==0 or s[0].stop>=H or s[1].stop>=W: continue
        comp = (flab[s]==i)
        if dist[s][comp].min() > 60: continue
        # extra pieces (snow, sparkles) are pale blue/white; tan bg islands are not
        mean_lum = lumf[s][comp].mean(); mean_diff = (Bf[s]-Rf[s])[comp].mean()
        if not (mean_lum > 160 and mean_diff > -8): continue
        keep.append(i)
    fg2 = np.isin(flab, keep)
    fg2 = ndimage.binary_fill_holes(fg2)
    fg2 = ndimage.binary_erosion(fg2, iterations=2)
    alpha = Image.fromarray((fg2.astype(np.uint8)*255)).filter(ImageFilter.GaussianBlur(1.0))
    return np.asarray(alpha)

def extract(name):
    img=Image.open(BLOB[name]).convert("RGB"); W,H=img.size; grid=GRIDS[name]
    frames=[]
    for r in range(grid):
        for c in range(grid):
            cell=img.crop((c*W//grid,r*H//grid,(c+1)*W//grid,(r+1)*H//grid))
            arr=np.asarray(cell); alpha=cutout(arr)
            frames.append(Image.fromarray(np.dstack([arr,alpha]),"RGBA"))
    return frames

def build_clip(name, frames, mode, durations, loop):
    bboxes=[]
    for f in frames:
        b=f.getchannel("A").getbbox(); bboxes.append(b)
    max_h=max(b[3]-b[1] for b in bboxes)
    k=TARGET_H/max_h
    canvas=[]
    print(f"{name}: max_h={max_h} k={k:.4f} mode={mode}")
    for f,b in zip(frames,bboxes):
        pad=6
        x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
        crop=f.crop((x0,y0,x1,y1))
        nw=max(1,int(round(crop.width*k))); nh=max(1,int(round(crop.height*k)))
        rs=crop.resize((nw,nh), Image.LANCZOS)
        # position of this frame's bbox (without pad) in sheet coords -> canvas coords
        bx=(b[0]-x0)*k; by=(b[1]-y0)*k; bw=(b[2]-b[0])*k; bh=(b[3]-b[1])*k
        if mode=="bottom":   # grounded: feet on the common floor line, centred on idle centre x
            dx=int(round(CENTRE_X-bw/2-bx)); dy=int(round(GROUND_BOTTOM-bh-by))
        elif mode=="centre": # airborne dance: bbox centred (app bounce carries the leap)
            dx=int(round(256-bw/2-bx)); dy=int(round(258-bh/2-by))
        else: raise ValueError(mode)
        cnv=Image.new("RGBA",(512,512),(0,0,0,0))
        cnv.alpha_composite(rs,(dx,dy))
        canvas.append(cnv)
        nb=cnv.getchannel("A").getbbox()
        print(f"  frame bbox_canvas={nb} w={nb[2]-nb[0]} h={nb[3]-nb[1]}")
    return canvas, durations, loop

CLIPS = {
 # sheet key: (output file, mode, durations ms, loop-in-file)
 "sit":   ("sit.webp", "bottom", [650,650,300,650], 0),
 "sleep": ("sleep.webp", "bottom", [1000,1000,1000,1000], 0),
 "dive":  ("action_mousing_dive.webp", "bottom", [350,180,180,160,140,140,180,220,350], 1),
 "star":  ("dance_star_jump.webp", "centre", [130,130,130,140,180,180,140,130,130], 0),
}

if __name__=="__main__":
    outdir=r"C:\Users\david\AppData\Local\Temp\opencode\vulpix_new"
    os.makedirs(outdir, exist_ok=True)
    for sheet,(outfile,mode,durs,loop) in CLIPS.items():
        frames=extract(sheet)
        canvas, durations, lp = build_clip(sheet, frames, mode, durs, loop)
        p=os.path.join(outdir,outfile)
        first, rest = canvas[0], canvas[1:]
        first.save(p, format="WEBP", save_all=True, append_images=rest, duration=durations, loop=lp, lossless=True, method=6)
        print("saved",p,os.path.getsize(p))
        # verify readback
        im=Image.open(p); n=getattr(im,"n_frames",1); ds=[]
        for i in range(n):
            im.seek(i); ds.append(im.info.get("duration"))
        print(" readback frames",n,"durations",ds,"loop",im.info.get("loop"),"size",im.size)
        # ANMF chunk count
        data=open(p,"rb").read()
        print(" ANMF chunks", data.count(b"ANMF"))
