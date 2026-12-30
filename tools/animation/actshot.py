"""Bilderbogen der Handlungen mit den Werkzeugen: blender -b -P actshot.py -- Name[,Name]"""
import sys,os,pickle; sys.path.insert(0,os.getcwd()); from anim import *; from act import *; from shot import *
TAG=str(os.getpid())
names=sys.argv[-1].split(',') if sys.argv[-1]!='alle' else list(ACTS); ao,rig=prepare(); d=pickle.load(open('props.pkl','rb')); co=setup(300,340); sc=bpy.context.scene; F=np.diag([-1.,1,1]); obs={}
sc.display.shading.show_backface_culling=False; sc.render.image_settings.file_format='PNG'
for n,T in TOOLS.items():
    T=np.array(T,float); L=[]
    for p,v,t,uv in d[n]:
        me=bpy.data.meshes.new(p); me.from_pydata(((v@T[:,:3].T+T[:,3])@F*K).tolist(),[],t.reshape(-1,3).tolist()); o=bpy.data.objects.new(p,me); sc.collection.objects.link(o); L.append(o)
    obs[n]=L
floor=bpy.data.meshes.new('b'); floor.from_pydata([(-1,-1.4,0),(1,-1.4,0),(1,.6,0),(-1,.6,0)],[],[(0,1,2,3)]); sc.collection.objects.link(bpy.data.objects.new('b',floor))
import tempfile
for n in names:
    f,T,N,loop=ACTS[n]; mo=0; ma=[0,0]; fr=6
    for k in range(N+1):
        Q,pos,o,r,prop=action(rig,n,k/N if not loop else (k%N)/N); mo=max(mo,o); ma=np.maximum(ma,[x[0] for x in r]+[0]*(2-len(r)))
        if k in(0,N//4,N//2): print('ERG',n,k,'Arm fehlt mm',[round(x[0]*1000) for x in r],'Handknick',[round(x[1]) for x in r],'Drehung',[round(x[2]) for x in r])
    print('ERG',n,'max Bein mm',round(mo*1000),'max Arm mm',(ma*1000).round().tolist())
    for i in range(fr):
        p=i/(fr if loop else fr-1)*(1 if n not in('Presslufthammer Wand','Presslufthammer Boden') else .3)
        Q,pos,o,r,prop=action(rig,n,p); apply(ao,rig,Q,pos)
        for m,L in obs.items():
            for ob in L:
                ob.hide_render=not(prop and prop[0]==m)
                if prop and prop[0]==m: M=np.eye(4); M[:3,:3]=prop[2]; M[:3,3]=prop[3]; ob.matrix_world=Matrix(M.tolist())
        for j,ang in enumerate((25,90)): view(co,ang,os.path.abspath(f'a{TAG}_{j}_{i}.png'),(0,-.25,.8),2.0)
        t=Vector((-.02,-.3,.95)); co.location=t+Vector((-2.2,-3.4,2.6)); co.rotation_euler=(t-co.location).to_track_quat('-Z','Y').to_euler(); co.data.ortho_scale=.85; sc.render.filepath=os.path.abspath(f'a{TAG}_2_{i}.png'); bpy.ops.render.render(write_still=True)
    ims=[[bpy.data.images.load(os.path.abspath(f'a{TAG}_{j}_{i}.png'),check_existing=False) for i in range(fr)] for j in(0,1,2)]
    big=np.concatenate([np.concatenate([np.array(im.pixels[:]).reshape(340,300,4) for im in row],1) for row in ims[::-1]],0); out=bpy.data.images.new('o',300*fr,1020); out.pixels=big.ravel().tolist(); out.filepath_raw=os.path.abspath('act_'+n.replace(' ','_')+'.png'); out.file_format='PNG'; out.save()
