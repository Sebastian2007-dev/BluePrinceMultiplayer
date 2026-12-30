import sys,os,struct; sys.path.insert(0,os.getcwd()); from anim import *
OUT=sys.argv[-1]; ao,rig=prepare(); B=ao.data.bones
F=np.diag([-1.,1,1]); mathq=lambda m:Matrix(m.tolist()).to_quaternion()
def uq(L): q=mathq(L); return (q.x,-q.y,-q.z,q.w)      # Spiegelung an x: Unity ist linkshaendig
names=[b.name for b in B]
def local(b,R,p):
    if b.parent: Rp=np.array(b.parent.matrix_local.to_3x3()); return Rp.T@R, Rp.T@(p-np.array(b.parent.head_local))
    return R,p
rest={b.name:local(b,np.array(b.matrix_local.to_3x3()),np.array(b.head_local)) for b in B}
moved=[n for n in names if n in sample(rig,'Gehen',0.)[0]]
bw=bytearray(b'BPA2'+struct.pack('<HH',len(moved),len(ALL)))
for n in moved: bw+=struct.pack('<B',len(n))+n.encode()
truth=[]; ao.animation_data_create(); sc=bpy.context.scene; sc.render.fps=FPS
for name in ALL:
    T=dur(name); n=80 if name=='Stehen' else 32; P_=None if name=='Stehen' else gait(name)
    bw+=struct.pack('<Hff',n,T,0 if P_ is None else P_['v'])
    act=bpy.data.actions.new(name); act.use_fake_user=True; ao.animation_data.action=act; step=T*FPS/n
    for pb in ao.pose.bones: pb.matrix_basis.identity()
    for k in range(n+1):
        Q,pos,_,_=sample(rig,name,(k%n)/n); apply(ao,rig,Q,pos)
        for m in moved: ao.pose.bones[m].keyframe_insert('rotation_quaternion',frame=1+k*step)
        ao.pose.bones['DEF-spine'].keyframe_insert('location',frame=1+k*step)
        if k<n:
            bw+=struct.pack('<3f',*(np.array([-pos[0],pos[1],pos[2]])/100))
            for m in moved: bw+=struct.pack('<4h',*[round(x*32767) for x in uq(Q[m])])
            if k in(0,5): truth.append(dict(clip=ALL.index(name),frame=k,n=n,pelvis=(np.array([-1,1,1])*(rest['DEF-spine'][1]+np.array(B['DEF-spine'].parent.matrix_local.to_3x3()).T@pos)/100).tolist(),rot={m:uq(rest[m][0]@np.array(ao.pose.bones[m].matrix_basis.to_3x3())) for m in moved}))
    for fc in act.fcurves:
        for kp in fc.keyframe_points: kp.interpolation='LINEAR'
        fc.modifiers.new('CYCLES')
    act.frame_range=(1,1+T*FPS); act.use_frame_range=True; act.use_cyclic=True
ao.animation_data.action=bpy.data.actions['Gehen']; sc.frame_start=1; sc.frame_end=round(gait('Gehen')['T']*FPS)
json.dump(truth,open('truth.json','w')); open('motions.bin','wb').write(bw); print('ERG motions.bin',len(bw),'Knochen',len(names),'bewegt',len(moved))
# Abgleich mit der Szene: unbewegte Teile muessen dieselbe lokale Lage haben
N=json.load(open('fig.json'))['v2']['nodes']; idx={x['name']:x for x in N}; d=[]
for n in names:
    t=idx[n]['trs']; p=rest[n][1]; u=np.array(uq(rest[n][0])); 
    if N[idx[n]['parent']]['name']!=(B[n].parent.name if B[n].parent else '') : continue
    d.append((np.linalg.norm(np.array([-p[0],p[1],p[2]])/100-np.array(t[:3]))*1e5,np.degrees(2*np.arccos(min(1,abs(u@np.array(t[3:7]))))),n))
print('ERG Abgleich: Knochen',len(d),'Lageabweichung mm Median %.3f'%np.median([x[0] for x in d]),'Drehung Grad Median %.3f'%np.median([x[1] for x in d]),'groesste',sorted((round(x[1]),x[2]) for x in d)[-4:])
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT,'Simon.blend')); print('ERG gespeichert')
