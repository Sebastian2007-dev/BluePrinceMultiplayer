import bpy,json,numpy as np,sys,math
from mathutils import Matrix,Vector
key=sys.argv[-1]
bpy.ops.wm.read_factory_settings(use_empty=True)
d=json.load(open('fig.json'))[key]; N=d['nodes']
zs=[np.load(m['file']) for m in d['meshes']]
# Ruhelage der Knochen aus den Bindeposen (Mesh-Raum)
rest={}
for m,z in zip(d['meshes'],zs):
    for b,B in zip(m['bones'],z['bind']):
        W=np.linalg.inv(B)
        if b in rest and np.abs(rest[b]-W).max()>1e-3*np.abs(W).max(): print('Bindepose weicht ab',m['name'],N[b]['name'],np.abs(rest[b]-W).max())
        rest.setdefault(b,W)
if key=='v2': M=np.diag([-100.,100.,100.,1.])
else:
    h=[i for i in rest if N[i]['name'].endswith(':Hips')][0]; t=[i for i in rest if N[i]['name'].endswith(':Head')][0]
    print('Hips',rest[h][:3,3],'Head',rest[t][:3,3])
    for nme in('LeftArm','RightArm','LeftFoot','LeftToeBase','RightFoot'):
        i=[i for i in rest if N[i]['name'].endswith(':'+nme)][0]; print(nme,rest[i][:3,3])
    print(rest[h])
    up=rest[t][:3,3]-rest[h][:3,3]; up/=np.linalg.norm(up)
    la=[i for i in rest if N[i]['name'].endswith(':LeftArm')][0]; ra=[i for i in rest if N[i]['name'].endswith(':RightArm')][0]
    x=rest[la][:3,3]-rest[ra][:3,3]; x-=up*x.dot(up); x/=np.linalg.norm(x)   # links = +x in Blender (Figur schaut nach -y)
    y=np.cross(up,x)      # rechtshaendig im Zielraum
    lf=[i for i in rest if N[i]['name'].endswith(':LeftFoot')][0]; lt=[i for i in rest if N[i]['name'].endswith(':LeftToeBase')][0]
    if (rest[lt][:3,3]-rest[lf][:3,3]).dot(y)>0: y=-y
    R=np.eye(4); R[0,:3]=x;R[1,:3]=y;R[2,:3]=up; print('det',np.linalg.det(R))
    vs=np.concatenate([z['v'] for z in zs]); q=vs@R[:3,:3].T; lo,hi=q.min(0),q.max(0); s=1.72/(hi[2]-lo[2])
    Tm=np.eye(4);Tm[:3,3]=[-(rest[h][:3,3]@R[0,:3]),-(rest[h][:3,3]@R[1,:3]),-lo[2]]; Sm=np.diag([s,s,s,1]); M=Sm@Tm@R
json.dump(M.tolist(),open(key+'_M.json','w'))
flip=np.linalg.det(M[:3,:3])<0
arm=bpy.data.armatures.new('Simon_'+key); ao=bpy.data.objects.new('Simon_'+key,arm); bpy.context.scene.collection.objects.link(ao)
bpy.context.view_layer.objects.active=ao; bpy.ops.object.mode_set(mode='EDIT')
def par(i):
    p=N[i]['parent']
    while p>=0 and p not in rest: p=N[p]['parent']
    return p
eb={}
for i in sorted(rest):
    W=M@rest[i]; X=W[:3,:3]/np.linalg.norm(W[:3,:3],axis=0)
    if np.linalg.det(X)<0: X=X@np.diag([-1,1,1])
    b=arm.edit_bones.new(N[i]['name']); b.length=0.02; mm=Matrix(X.tolist()).to_4x4(); mm.translation=Vector(W[:3,3]); b.matrix=mm; eb[i]=b
kids={}
for i in eb:
    p=par(i)
    if p>=0: eb[i].parent=eb[p]; kids.setdefault(p,[]).append(i)
for i,b in eb.items():
    ax=b.y_axis; L=[(eb[k].head-b.head).dot(ax) for k in kids.get(i,[]) if (eb[k].head-b.head).length>1e-4 and (eb[k].head-b.head).normalized().dot(ax)>0.97]
    if L: b.length=max(L)
    elif b.parent and b.parent.length>0: b.length=max(0.004,min(b.parent.length*0.6,0.08))
bpy.ops.object.mode_set(mode='OBJECT')
def mat(n,tex,col=(0,0,0,1)):
    m=bpy.data.materials.new(n); m.use_nodes=True; bs=m.node_tree.nodes['Principled BSDF']; bs.inputs['Roughness'].default_value=1
    if tex:
        im=bpy.data.images.load('//'+tex if False else __import__('os').path.abspath(tex)); im.pack(); t=m.node_tree.nodes.new('ShaderNodeTexImage'); t.image=im; m.node_tree.links.new(t.outputs[0],bs.inputs['Base Color']); m.node_tree.nodes.active=t
    m.use_backface_culling=True; m.diffuse_color=col; bs.inputs['Base Color'].default_value=col
    return m
TEX={307:'Simon_Texture.png',308:'Simon_Texture.png',306:'eye_color1.png',21:'Color_Atlas.png'}; mats={}
for m,z in zip(d['meshes'],zs):
    v=np.c_[z['v'],np.ones(len(z['v']))]@M.T; tri=z['tri'].reshape(-1,3); tri=tri[:,::-1] if flip else tri
    ok=np.array([True]*len(tri)); keep=[k for k,(f,p) in enumerate(m['mats']) if p!=28]; ok=np.isin(z['sub'],keep); outl=tri[~ok]
    o=[]
    me=bpy.data.meshes.new(m['name']); T=tri[ok] if ok.any() else tri; sb=z['sub'][ok] if ok.any() else z['sub']
    me.from_pydata(v[:,:3].tolist(),[],T.tolist())
    if len(z['uv']):
        uv=me.uv_layers.new(name='UV0'); li=np.zeros(len(me.loops),np.int32); me.loops.foreach_get('vertex_index',li); uv.data.foreach_set('uv',z['uv'][li,:2].ravel())
    for k,(f,p) in enumerate(m['mats']):
        if k in keep or not ok.any():
            if p not in mats: mats[p]=mat({307:'Rucksack',308:'Simon',306:'Augen',21:'Simon',28:'Umriss'}[p],TEX.get(p))
            me.materials.append(mats[p])
    me.validate(); me.shade_smooth()
    ob=bpy.data.objects.new(m['name'],me); bpy.context.scene.collection.objects.link(ob); ob.parent=ao
    w=z['w'];bi=z['bi'].reshape(len(z['v']),-1); w=w if len(w) else np.ones((len(z['v']),1))
    names=[N[b]['name'] for b in m['bones']]
    for bn in np.unique(bi[:,:w.shape[1]][w>0]):
        g=ob.vertex_groups.new(name=names[bn]); vi,ci=np.nonzero((bi[:,:w.shape[1]]==bn)&(w>0)); 
        for a,c in zip(vi,ci): g.add([int(a)],float(w[a,c]),'ADD')
    ob.modifiers.new('Skelett','ARMATURE').object=ao
    if m['name']=='OUT': ob.hide_render=True; ob.hide_set(True)
    ob['umriss_dreiecke']=int(len(outl))
bpy.ops.wm.save_as_mainfile(filepath=__import__('os').path.abspath(key+'.blend')); print('OK',key,len(arm.bones))
