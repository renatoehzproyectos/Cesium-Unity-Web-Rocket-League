import json, os, struct, shutil, sys
import numpy as np
from PIL import Image, ImageOps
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

def source_field_textures(rg,out):
 # FieldSkin and grass mask are original RocketGym source textures. Their alpha/mask
 # information is preserved; mirror-addressing reconstructs the symmetric pitch atlas.
 src=os.path.join(rg,'public/map/assets/original')
 dst=os.path.join(out,'Resources/Arena')
 os.makedirs(dst,exist_ok=True)
 pairs=[
  ('FieldSkin_Park__FieldSkin_Park_1x1.png','FieldSkin_Park.png'),
  ('FieldSkin_Park__Park_GrassMask_Low_M.png','Park_GrassMask.png'),
  ('CS_FieldAssets01__Texture__CS_FieldGrassPattern_D.png','FieldGrassPattern.png'),
  ('Terrain_Textures__RockyDirt_D.png','RockyDirt_D.png'),
  ('FX_Textures__Noise__Noise_Generic_02_Pack.png','Noise_Generic_02_Pack.png'),
 ]
 for filename,target in pairs:
  path=os.path.join(src,filename)
  if not os.path.isfile(path): raise FileNotFoundError('Missing RocketGym source field texture: '+path)
  if target in ('FieldSkin_Park.png','Park_GrassMask.png','FieldGrassPattern.png'):
   im=Image.open(path).convert('RGBA')
   w,h=im.size
   atlas=Image.new('RGBA',(w*2,h*2))
   atlas.paste(im,(0,0))
   atlas.paste(ImageOps.mirror(im),(w,0))
   atlas.paste(ImageOps.flip(im),(0,h))
   atlas.paste(ImageOps.flip(ImageOps.mirror(im)),(w,h))
   # Beckwith playable pitch aspect ratio: 76.12 x 115.2 metres.
   im=atlas.resize((2048,1365),Image.Resampling.LANCZOS)
   im.save(os.path.join(dst,target),optimize=True)
  else:
   shutil.copy2(path,os.path.join(dst,target))
  print('wrote source texture',os.path.join(dst,target))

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
 rg,out=sys.argv[1:3]; collision(rg,out); floor(rg,out); source_field_textures(rg,out); sky(rg,out)
