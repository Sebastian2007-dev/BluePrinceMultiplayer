from uni import *
import json,numpy as np,time
from UnityPy.helpers.MeshHelper import MeshHandler
f=openf('level2'); ext=[e.path for e in f.externals]; print(ext)
def nm(p): return f.objects[p].peek_name()
def trs(T):
    p,q,s=T.m_LocalPosition,T.m_LocalRotation,T.m_LocalScale
    return [p.x,p.y,p.z,q.x,q.y,q.z,q.w,s.x,s.y,s.z]
def comp(goid): 
    return [c.component.path_id for c in f.objects[goid].read().m_Component]
roots={}
for o in f.objects.values():
    if o.type.name=='GameObject' and o.peek_name() in('Simon Carrying luggage_Shot_01_Simon_v02','Simon from Beyond-Unityblend'):
        t=[c for c in comp(o.path_id) if f.objects[c].type.name in('Transform','RectTransform')][0]
        T=f.objects[t].read(); print(o.path_id,o.peek_name(),'parent',nm(f.objects[T.m_Father.path_id].read().m_GameObject.path_id),trs(T)); roots.setdefault(o.peek_name(),t)
out={}
for rn,rt in roots.items():
    nodes=[];idx={};smrs=[];other=[]
    def walk(t,par):
        T=f.objects[t].read(); g=T.m_GameObject.path_id; i=len(nodes); idx[t]=i
        nodes.append(dict(name=nm(g),parent=par,trs=trs(T)))
        for c in comp(g):
            tn=f.objects[c].type.name if c in f.objects else '?'
            if tn=='SkinnedMeshRenderer': smrs.append((i,c))
            elif tn!='Transform': other.append((nm(g),tn))
        for ch in T.m_Children: walk(ch.path_id,i)
    walk(rt,-1)
    rec=dict(nodes=nodes,other=other,meshes=[])
    key='v2' if 'Carrying' in rn else 'v1'
    for i,c in smrs:
        s=f.objects[c].read(); mf=openf(ext[s.m_Mesh.m_FileID-1].split('/')[-1]); mo=mf.objects[s.m_Mesh.m_PathID]; m=mo.read()
        h=MeshHandler(m); h.process()
        tris=h.get_triangles()
        bp=np.array([[getattr(b,'e%d%d'%(r,k)) for k in range(4) for r in range(4)] for b in m.m_BindPose]).reshape(-1,4,4).transpose(0,2,1)
        fn=f'{key}_{len(rec["meshes"])}.npz'
        np.savez(fn,v=np.array(h.m_Vertices,np.float32),n=np.array(h.m_Normals or [],np.float32),uv=np.array(h.m_UV0 or [],np.float32),w=np.array(h.m_BoneWeights or [],np.float32),bi=np.array(h.m_BoneIndices or [],np.int32),bind=bp,sub=np.concatenate([np.full(len(t),k) for k,t in enumerate(tris)]),tri=np.array([x for t in tris for x in t],np.int32))
        rec['meshes'].append(dict(name=nodes[i]['name'],node=i,file=fn,enabled=bool(s.m_Enabled),bones=[idx.get(b.path_id,-1) for b in s.m_Bones],root=idx.get(s.m_RootBone.path_id,-1),mats=[(ext[x.m_FileID-1].split('/')[-1],x.m_PathID) for x in s.m_Materials],bs=len(m.m_Shapes.channels) if m.m_Shapes else 0))
        print(key,nodes[i]['name'],len(h.m_Vertices),[len(t) for t in tris],rec['meshes'][-1]['mats'],'bs',rec['meshes'][-1]['bs'],'enabled',s.m_Enabled)
    out[key]=rec; print(key,'nodes',len(nodes),'other',other[:12])
json.dump(out,open('fig.json','w'))
mats={tuple(x) for r in out.values() for m in r['meshes'] for x in m['mats']}
from uni import openf as O
done={}
for fn,pid in mats:
    F=O(fn); m=F.objects[pid].read(); e2=[e.path.split('/')[-1] for e in F.externals]
    print('MAT',fn,pid,m.m_Name,[(k,round(v,3)) for k,v in m.m_SavedProperties.m_Floats][:14],[(k,(round(c.r,2),round(c.g,2),round(c.b,2))) for k,c in m.m_SavedProperties.m_Colors])
    for k,t in m.m_SavedProperties.m_TexEnvs:
        if t.m_Texture.m_PathID:
            tf=fn if t.m_Texture.m_FileID==0 else e2[t.m_Texture.m_FileID-1]; tx=O(tf).objects[t.m_Texture.m_PathID].read()
            done[(tf,t.m_Texture.m_PathID)]=1
            print('   TEX',k,tf,t.m_Texture.m_PathID,tx.m_Name,tx.m_Width,tx.m_Height,tx.m_TextureFormat,tx.m_StreamData.path,(t.m_Scale.x,t.m_Scale.y))
