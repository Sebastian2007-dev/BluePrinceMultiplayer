import bpy,sys,os,json,numpy as np; sys.path.insert(0,os.getcwd())
from gait import *; from mathutils import Matrix,Quaternion,Vector
FPS=30
def prepare():
    bpy.ops.wm.open_mainfile(filepath=os.path.abspath('v2.blend')); ao=[o for o in bpy.data.objects if o.type=='ARMATURE'][0]
    bpy.context.view_layer.objects.active=ao; bpy.ops.object.mode_set(mode='EDIT'); e=ao.data.edit_bones
    e['DEF-bag_main'].parent=e['DEF-spine.003']; e['DEF-hat_main'].parent=e['DEF-bag_main']; bpy.ops.object.mode_set(mode='OBJECT')
    for p in ao.pose.bones: p.rotation_mode='QUATERNION'
    B=ao.data.bones; return ao,Rig({b.name:b.head_local for b in B},{b.name:b.tail_local for b in B})
def sample(rig,name,phi):
    if name=='Stehen':
        r=idle(rig,phi*8.); r[0]['DEF-bag_main']=r[0]['DEF-spine.003']; return r
    P=gait(name); q=(1-phi)%1 if P.get('rev') else phi
    Q,pos,o,i=locomotion(rig,q,P)
    # Rucksack wippt minimal nach
    k=2.2 if name=='Rennen' else 1.1; Q['DEF-bag_main']=Q['DEF-spine.003']@Rx(-k*np.cos(4*np.pi*(phi-P['low']-.13)))
    return Q,pos,o,i
def dur(name): return 8. if name=='Stehen' else gait(name)['T']
def apply(ao,rig,Q,pos):
    B=ao.data.bones
    def delta(b):
        while b and b.name not in Q: b=b.parent
        return Q[b.name] if b else np.eye(3)
    for n,q in Q.items():
        b=B[n]; Rb=np.array(b.matrix_local.to_3x3()); L=Rb.T@delta(b.parent).T@q@Rb
        pb=ao.pose.bones[n]; new=Matrix(L.tolist()).to_quaternion(); 
        if new.dot(pb.rotation_quaternion)<0: new.negate()
        pb.rotation_quaternion=new
        if n=='DEF-spine': pb.location=Vector(Rb.T@pos)
ALL=['Stehen','Gehen','Rueckwaerts','Seitlich links','Seitlich rechts','Rennen']
