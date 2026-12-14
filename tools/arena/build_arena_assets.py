import json, os, struct, shutil, sys
import numpy as np
from PIL import Image
UU=.02

def packi(*v): return struct.pack('<%di'%len(v),*v)
def f32(a): return np.asarray(a,dtype='<f4').tobytes()
def i32(a): return np.asarray(a,dtype='<i4').tobytes()
def write(path, blobs):
 os.makedirs(os.path.dirname(path),exist_ok=True)
 with open(path,'wb') as f:
  for b in blobs:f.write(b)
 print('wrote',path,os.path.getsize(path))
def unity(p):
 p=np.asarray(p,dtype=np.float64); return np.stack([p[...,1],p[...,2],p[...,0]],axis=-1)*UU

def collision(rg,out):
 d=os.path.join(rg,'public/map/assets/arena/collision'); blobs=[b'ACOL',packi(16)]
 for i in range(16):
  with open(os.path.join(d,f'mesh_{i}.cmf'),'rb') as f: raw=f.read()
  tri,vert=struct.unpack('<II',raw[:8]); idx=np.frombuffer(raw,dtype='<u4',count=tri*3,offset=8).reshape(-1,3).astype(np.int32)
  v=np.frombuffer(raw,dtype='<f4',count=vert*3,offset=8+tri*12).reshape(-1,3).astype(np.float32)
  # CMF coordinates are Bullet metres; cyclic permutation into Unity coordinates.
  # CMF vertices are already in world-space Bullet metres. Keep them in world space;
  # RocketSim's component translation is only used when constructing local rigid-body meshes.
  v=v[:,[1,2,0]].copy()
  blobs += [packi(len(v),len(idx)),f32(v),i32(idx)]
 write(os.path.join(out,'Resources/Arena/arena_collision.bytes'),blobs)

def floor(rg,out):
 base=os.path.join(rg,'public/map/assets/original/ground'); g=json.load(open(os.path.join(base,'Grass_Base.gltf'))); binary=open(os.path.join(base,'Grass_Base.bin'),'rb').read(); bv,acc=g['bufferViews'],g['accessors']
 def get(i):
  a=acc[i]; view=bv[a['bufferView']]; n={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]; dt={5123:'<u2',5126:'<f4'}[a['componentType']]
  return np.frombuffer(binary,dtype=dt,count=a['count']*n,offset=view.get('byteOffset',0)+a.get('byteOffset',0)).reshape(a['count'],n)
 P=[]; I=[]; baseidx=0
 for prim in g['meshes'][0]['primitives']:
  pos=get(prim['attributes']['POSITION']).astype(np.float64)
  ue=np.stack([pos[:,0]*100,pos[:,2]*100,pos[:,1]*100],axis=-1)
  ix=get(prim['indices']).reshape(-1,3).astype(np.int64)
  P.append(ue); I.append(ix+baseidx); baseidx+=len(ue)
 ue=np.vstack(P); idx=np.vstack(I); u=unity(ue)
 a,b,c=u[idx[:,0]],u[idx[:,1]],u[idx[:,2]]; flip=np.cross(b-a,c-a)[:,1]<0; idx[flip]=idx[flip][:,[0,2,1]]
 X0,X1,Y0,Y1=-3840.,3840.,-5760.,5760.
 uv=np.stack([(ue[:,1]-Y0)/(Y1-Y0),(ue[:,0]-X0)/(X1-X0)],axis=-1)
 write(os.path.join(out,'Resources/Arena/arena_floor.bytes'),[b'AFLR',packi(len(u),len(idx)),f32(u),f32(uv),i32(idx)])
 return X0,X1,Y0,Y1

def noise(shape,cells,rng):
 h,w=shape; small=rng.random((cells[0]+1,cells[1]+1)).astype(np.float32)
 return np.asarray(Image.fromarray((small*255).astype(np.uint8)).resize((w,h),Image.BICUBIC),dtype=np.float32)/255

def albedo(rg,out,rect):
 X0,X1,Y0,Y1=rect; W,H=1024,1536; rng=np.random.default_rng(7)
 ys=Y0+(np.arange(W)+.5)/W*(Y1-Y0); xs=X0+(np.arange(H)+.5)/H*(X1-X0); U,V=np.meshgrid(ys,xs)
 lo=noise((H,W),(6,9),rng); mid=noise((H,W),(24,36),rng); fine=noise((H,W),(96,144),rng)
 ca=np.array([74,106,44],np.float32); cb=np.array([98,124,52],np.float32); t=np.clip(.15+.7*lo+.25*(mid-.5),0,1)[...,None]
 col=ca*(1-t)+cb*t; stripe=.5+.5*np.sin(2*np.pi*V/1280); col*= (.96+.08*stripe)[...,None]; col*= (.93+.14*fine)[...,None]
 maskpath=os.path.join(rg,'public/map/assets/original/FieldSkin_Park__Park_GrassMask_Low_M.png')
 mask=np.asarray(Image.open(maskpath).convert('L'),dtype=np.float32)/255
 mu=np.clip((V/12300+.5)*511,0,511); mv=np.clip((U/12300+.5)*511,0,511)
 m=np.asarray(Image.fromarray((mask*255).astype(np.uint8)).resize((2048,2048),Image.BICUBIC),dtype=np.float32)/255
 sample=m[(mv/511*2047).astype(int),(mu/511*2047).astype(int)]; wear=np.clip((1-sample)*1.6,0,1); wear=np.clip(wear*(.55+.9*mid),0,1)**1.3
 dirt=np.array([102,84,58],np.float32)*(.85+.3*fine)[...,None]; col=col*(1-.8*wear[...,None])+dirt*(.8*wear[...,None])
 img=Image.fromarray(np.clip(col,0,255).astype(np.uint8),'RGB').transpose(Image.Transpose.FLIP_TOP_BOTTOM)
 p=os.path.join(out,'Resources/Arena/field_albedo.png'); os.makedirs(os.path.dirname(p),exist_ok=True); img.save(p,optimize=True); print('wrote',p,os.path.getsize(p))

def sky(rg,out):
 d=json.load(open(os.path.join(rg,'public/map/assets/original/source-sky-geometry.json'))); blobs=[b'ASKY',packi(len(d['meshes']))]
 for m in d['meshes']:
  kind=1 if m['material'].startswith('Sky_PartlyCloudy') else 0
  p=np.asarray(m['position'],dtype=np.float64).reshape(-1,3); u=np.stack([p[:,2],p[:,1],p[:,0]],axis=-1)*.2
  uv=np.asarray(m['uv'],dtype=np.float64).reshape(-1,2); alpha=np.asarray(m['sourceAlpha'],dtype=np.float64).reshape(-1)
  if len(u)%3: raise ValueError('Sky triangle soup vertex count is not divisible by 3')
  tri=u.reshape(-1,3,3); n=np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0]); cen=tri.mean(1); inward=(np.einsum('ij,ij->i',n,-cen)>0)
  if inward.mean()<.5:
   order=np.arange(len(u)).reshape(-1,3)[:,[0,2,1]].reshape(-1); u,uv,alpha=u[order],uv[order],alpha[order]
  blobs += [packi(kind,len(u)),f32(u),f32(uv),f32(alpha)]
 write(os.path.join(out,'Resources/Sky/sky_domes.bytes'),blobs)
 src=os.path.join(rg,'public/map/assets/original/FX_Textures__Noise__Noise_Smoke_03_Pack.png'); dst=os.path.join(out,'Resources/Sky/Noise_Smoke_03_Pack.png'); os.makedirs(os.path.dirname(dst),exist_ok=True); shutil.copy2(src,dst)

if __name__=='__main__':
 rg,out=sys.argv[1:3]; collision(rg,out); rect=floor(rg,out); albedo(rg,out,rect); sky(rg,out)
