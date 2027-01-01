"""Formen der Werkzeuge aus den Spieldateien fuer actshot.py, schreibt props.pkl"""
from uni import *
import numpy as np,json,pickle
from UnityPy.helpers.MeshHelper import MeshHandler
want={'WATERING CAN','JACK HAMMER','POWER HAMMER','SHOVEL','SLEDGE HAMMER','GEAR WRENCH','Blueprint Unrolled A','Blueprint Roll - Pickup'}
out={}
files=[f for f in os.listdir(D) if (f.startswith('sharedassets') or f.startswith('level') or f=='resources.assets') and not f.endswith(('.resS','.resource'))]
def comps(f,g): return [c.component.path_id for c in f.objects[g].read().m_Component]
def nm(f,p): return f.objects[p].peek_name()
for fn in files:
    f=openf(fn); ext=[e.path.split('/')[-1] for e in f.externals]
    for o in list(f.objects.values()):
        # Hammer mit Akku gibt es in den Szenen nur als Symbol im Inventar
        if o.type.name!='GameObject': continue
        n=o.peek_name()
        if n not in want or n in out or n in('JACK HAMMER','POWER HAMMER') and fn!='resources.assets': continue
        parts=[]
        def walk(g,M,path):
            cs=comps(f,g); t=[c for c in cs if c in f.objects and f.objects[c].type.name in('Transform','RectTransform')][0]; T=f.objects[t].read()
            if path is None: L=np.eye(4)
            else:
                p,q,s=T.m_LocalPosition,T.m_LocalRotation,T.m_LocalScale; x,y,z,w=q.x,q.y,q.z,q.w
                Rm=np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
                L=np.eye(4); L[:3,:3]=Rm*np.array([s.x,s.y,s.z]); L[:3,3]=[p.x,p.y,p.z]
            W=M@L; name=nm(f,g); path=(path+'/' if path else '')+name
            for c in cs:
                if c in f.objects and f.objects[c].type.name=='MeshFilter' and not name.startswith('OUT'):
                    m=f.objects[c].read().m_Mesh
                    if m.m_PathID==0: continue
                    mf=f if m.m_FileID==0 else openf(ext[m.m_FileID-1]); 
                    if m.m_PathID not in mf.objects: print('fehlt',path); continue
                    mo=mf.objects[m.m_PathID].read(); h=MeshHandler(mo); h.process(); v=np.array(h.m_Vertices)[:,:3]; tri=np.array([x for t in h.get_triangles() for x in t],int)
                    v=v@W[:3,:3].T+W[:3,3]; parts.append((path,v,tri,np.array(h.m_UV0)[:,:2] if h.m_UV0 is not None and len(h.m_UV0) else None))
            for ch in T.m_Children: 
                CT=f.objects[ch.path_id].read(); walk(CT.m_GameObject.path_id,W,path)
        try: walk(o.path_id,np.eye(4),None)
        except Exception as e: print(n,fn,'Fehler',repr(e)[:100]); continue
        if parts:
            out[n]=parts; print(n,fn,[(p,len(v),v.min(0).round(2).tolist(),v.max(0).round(2).tolist()) for p,v,_,_ in parts],flush=True)
    if len(out)==len(want): break
pickle.dump(out,open('props.pkl','wb')); print('fertig',list(out))
