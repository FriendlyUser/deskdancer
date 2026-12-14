import os, json, struct, statistics
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

DL = r"C:\Users\david\Downloads\deerling"
REPO = r"C:\Users\david\Documents\work\antigravity\deskdancer\characters\deerling"
OUT = r"C:\Users\david\AppData\Local\Temp\opencode\deer20"
os.makedirs(OUT, exist_ok=True)
GROUND=492; CENTRE_X=256; TARGET_STAND=370.0

def cutout(rgb, chroma):
    im=rgb.astype(int); R,Gc,B=im[:,:,0],im[:,:,1],im[:,:,2]
    if chroma=="green":
        bg_like=(Gc>R+25)&(Gc>B+20)&(Gc>90)
    else:
        bg_like=(B>R+40)&(B>Gc+30)&(B>90)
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
        if bg_like[s][comp].mean()>0.5: continue
        keep.append(i)
    fg2=np.isin(flab,keep)
    fg2=ndimage.binary_fill_holes(fg2)
    fg2=fg2 & ~bg_like
    s=objs[largest-1]
    char=(s[1].start,s[0].start,s[1].stop,s[0].stop)
    eroded=ndimage.binary_erosion(fg2,iterations=2)
    alpha_img=Image.fromarray((eroded.astype(np.uint8)*255)).filter(ImageFilter.GaussianBlur(1.0))
    alpha=np.asarray(alpha_img).astype(int)
    # edge decontamination: fringe pixels take colour of nearest solid pixel
    rgb2=rgb.copy()
    edge=(alpha>0)&(alpha<255)
    if edge.any() and eroded.any():
        inds=ndimage.distance_transform_edt(~eroded, return_indices=True)[1]
        rgb2[edge]=rgb[tuple(inds[:,edge])]
    return np.dstack([rgb2, alpha.astype(np.uint8)]), char

def extract(sheet, chroma):
    img=Image.open(os.path.join(DL,sheet)).convert("RGB"); W,H=img.size; G=4; frames=[]
    for r in range(G):
        for c in range(G):
            cell=img.crop((c*W//G,r*H//G,(c+1)*W//G,(r+1)*H//G))
            arr=np.asarray(cell); rgba,char=cutout(arr,chroma)
            frames.append((Image.fromarray(rgba,"RGBA"), char))
    return frames

def durations_for(n, total, weights):
    w=[weights.get(i,1.0) for i in range(n)]
    sw=sum(w); durs=[int(round(total*x/sw)) for x in w]
    durs[-1]+= total-sum(durs)
    return durs

# global scale from idle sheet standing median
idle_frames=extract("deerling_idle_standing_sheet.jpeg","green")
idle_ref=statistics.median(c[3]-c[1] for _,c in idle_frames)
K=TARGET_STAND/idle_ref
print("idle standing ref",idle_ref,"global K",round(K,4))

CLIPS=[
 ("idle","deerling_idle_standing_sheet.jpeg","green","all",2400,{4:.65,5:.65,6:.65},0),
 ("sit","deerling_sit_lying_sheet.jpeg","green","all",2400,{4:.65,5:.65},0),
 ("sleep","deerling_sleep_sheet.jpeg","green","all",2500,{},0),
 ("walk","deerling_walk_gait_sheet.jpeg","green","contact",800,{},0),
 ("dance_spin","deerling_dance_spin_turnaround_sheet.jpeg","green","ends",840,{},0),
 ("dance_trot_happy","deerling_dance_trot_happy_sheet.jpeg","green","ends",840,{},0),
 ("dance_zoomies","deerling_dance_zoomies_gallop_sheet.jpeg","green","contact",672,{},0),
 ("dance_star_jump","deerling_dance_star_jump_leap_sheet.jpeg","green","ends",1008,{},0),
 ("dance_petal_shake","deerling_dance_petal_shake_sheet.jpeg","green","ends",1008,{},0),
 ("dance_frolic","deerling_dance_frolic_sheet.jpeg","green","ends",1008,{},0),
 ("dance_foreleg_stamp","deerling_dance_foreleg_stamp_sheet.jpeg","green","ends",1000,{},0),
 ("action_sig_take_down","deerling_action_sig_take_down_sheet.jpeg","green","ends",2016,{},1),
 ("action_nod_off","deerling_action_nod_off_sheet.jpeg","green","ends",2600,{9:.7,10:.7},1),
 ("action_sneeze","deerling_action_sneeze_sheet.jpeg","green","ends",1848,{6:.8,7:.8},1),
 ("action_graze_nibble","deerling_action_graze_nibble_sheet.jpeg","blue","ends",2600,{},1),
 ("action_butterfly_watch","deerling_action_butterfly_watch_sheet.jpeg","green","ends",2800,{},1),
 ("action_play_kick","deerling_action_play_kick_sheet.jpeg","green","ends",1848,{},1),
 ("action_run","deerling_action_run_sheet.jpeg","green","ends",1360,{},1),
]

def build_sheet_clip(name,sheet,chroma,mode,total,weights,loop):
    frames = idle_frames if name=="idle" else extract(sheet,chroma)
    chars=[c for _,c in frames]
    if mode=="all": ref=chars
    elif mode=="ends": ref=[chars[0],chars[-1]]
    else:
        mb=max(c[3] for c in chars); ref=[c for c in chars if c[3]>=mb-6]
    if mode=="ends":
        ref=[max(ref, key=lambda c: c[3]-c[1])]
    med_cx=statistics.median((c[0]+c[2])/2 for c in ref)
    med_bot=statistics.median(c[3] for c in ref)
    ref_h=statistics.median(c[3]-c[1] for c in ref)
    K=TARGET_STAND/ref_h
    Tx=CENTRE_X-med_cx*K; Ty=GROUND-med_bot*K
    print(f"  {name} per-clip K={K:.4f} ref_h={ref_h}")
    canvas=[]
    for f,c in frames:
        b=f.getchannel("A").getbbox(); pad=8
        x0=max(0,b[0]-pad); y0=max(0,b[1]-pad); x1=min(f.width,b[2]+pad); y1=min(f.height,b[3]+pad)
        crop=f.crop((x0,y0,x1,y1))
        nw=max(1,int(round(crop.width*K))); nh=max(1,int(round(crop.height*K)))
        rs=crop.resize((nw,nh), Image.LANCZOS)
        dx=int(round(x0*K+Tx)); dy=int(round(y0*K+Ty))
        cnv=Image.new("RGBA",(512,512),(0,0,0,0)); cnv.alpha_composite(rs,(dx,dy))
        canvas.append(cnv)
    durs=durations_for(len(canvas), total, weights)
    p=os.path.join(OUT,name+".webp")
    canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durs, loop=loop, lossless=True, method=6)
    # warnings: clipped frames
    clipped=[i for i,fr in enumerate(canvas) if (lambda b: b[0]==0 or b[1]==0 or b[2]>=512 or b[3]>=512)(fr.getchannel("A").getbbox())]
    refh=[round((c[3]-c[1])*K) for c in ref]
    print(f"{name}: frames={len(canvas)} total={sum(durs)}ms ref_canvas_h={refh} clipped={clipped} size={os.path.getsize(p)}")
    return canvas

def anmf_durations(path):
    data=open(path,"rb").read(); out=[]; i=12
    while i < len(data)-8:
        typ=data[i:i+4]; ln=struct.unpack("<I",data[i+4:i+8])[0]
        if typ==b"ANMF": out.append(int.from_bytes(data[i+8+12:i+8+15],"little"))
        i+=8+ln+(ln&1)
    return out

def build_old_clip(name):
    # renormalise existing frames: old idle content 410 -> new 370, old anchor -> [256,492]
    cfg=json.load(open(os.path.join(REPO,"character.json"),encoding="utf-8"))
    old_anchor=cfg["clips"][name]["anchor"]
    k2=TARGET_STAND/410.0
    src=os.path.join(REPO,name+".webp")
    im=Image.open(src); frames=[]
    for i in range(im.n_frames):
        im.seek(i); frames.append(im.convert("RGBA").copy())
    durs=anmf_durations(src)
    newsize=max(1,int(round(512*k2)))
    ox=int(round(256-old_anchor[0]*k2)); oy=int(round(GROUND-old_anchor[1]*k2))
    canvas=[]
    for fr in frames:
        rs=fr.resize((newsize,newsize), Image.LANCZOS)
        cnv=Image.new("RGBA",(512,512),(0,0,0,0)); cnv.alpha_composite(rs,(ox,oy))
        canvas.append(cnv)
    p=os.path.join(OUT,name+".webp")
    canvas[0].save(p, format="WEBP", save_all=True, append_images=canvas[1:], duration=durs, loop=0, lossless=True, method=6)
    print(f"{name} (old renorm): frames={len(canvas)} total={sum(durs)}ms k2={k2:.4f} offset=({ox},{oy}) size={os.path.getsize(p)}")
    return canvas

qa={}
for name,sheet,chroma,mode,total,weights,loop in CLIPS:
    qa[name]=build_sheet_clip(name,sheet,chroma,mode,total,weights,loop)
for name in ["dance_happy","dance_bounce"]:
    qa[name]=build_old_clip(name)
for name in ["idle","sleep","dance_spin","action_graze_nibble","action_run","dance_star_jump"]:
    canvas=qa[name]; cols=8; rows=(len(canvas)+cols-1)//cols; cell=224
    sheet=Image.new("RGB",(cols*cell,rows*(cell+18)),(140,140,140)); d=ImageDraw.Draw(sheet)
    for idx,fr in enumerate(canvas):
        r,c=divmod(idx,cols); t=fr.copy(); t.thumbnail((cell,cell))
        x,y=c*cell,r*(cell+18); sheet.paste(t,(x,y),t); d.text((x+4,y+cell+3),f"f{idx}",fill=(255,255,255))
    sheet.save(os.path.join(OUT,f"qa_{name}.png"))
print("done", len(os.listdir(OUT)))
