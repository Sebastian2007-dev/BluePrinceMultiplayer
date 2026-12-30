import sys,os; sys.path.insert(0,os.getcwd()); from anim import *
ao,rig=prepare(); ob=bpy.data.objects['Simon body']; gi={g.index:g.name for g in ob.vertex_groups}
foot_v={s:[v.index for v in ob.data.vertices if v.co.z<.03 and any(gi[g.group] in('DEF-foot.'+s,'DEF-toe.'+s) and g.weight>.3 for g in v.groups)] for s in 'LR'}
co=np.array([v.co for v in ob.data.vertices]); fl=co[foot_v['L']]; print('ERG Sohle y',fl[fl[:,2]<.002][:,1].min(),fl[fl[:,2]<.002][:,1].max(),'z',fl[:,2].min(),'y gesamt',fl[:,1].min(),fl[:,1].max())
for n in ALL:
    N=32 if n!='Stehen' else 24; mo=0; low=[]; tr={'L':[],'R':[]}; mz=[]
    for k in range(N+1):
        Q,pos,o,i=sample(rig,n,(k%N)/N); mo=max(mo,o); ov=globals().setdefault('ov',{}); ov.setdefault(n,[]).append(round(o*1000)); apply(ao,rig,Q,pos); dg=bpy.context.evaluated_depsgraph_get(); dg.update(); e=ob.evaluated_get(dg); m=e.to_mesh(); a=np.zeros(len(m.vertices)*3); m.vertices.foreach_get('co',a); a=a.reshape(-1,3); e.to_mesh_clear()
        zz=[a[foot_v[s],2].min() for s in 'LR']; low.append(min(zz))
        for s in 'LR': tr[s].append(a[foot_v[s]])
    # Rutschen: tiefste Punkte sollen sich mit Bodentempo bewegen
    T=dur(n); sl=[]
    if n!='Stehen':
        P=gait(n); d=np.array([np.sin(np.radians(P['dir'])),-np.cos(np.radians(P['dir']))])*P['v']*(-1 if P.get('rev') else 1)
        for s in 'LR':
            for k in range(N):
                tt=((1-k/N if P.get('rev') else k/N)-(0 if s=='L' else .5))%1
                if not .04<tt<P['duty']-.06: continue
                A,Bb=tr[s][k],tr[s][k+1]; c=(A[:,2]<.006)&(Bb[:,2]<.006)
                if c.sum()>4: sl.append(np.linalg.norm(((Bb-A)[c,:2].mean(0))/(T/N)+d))
    print('ERG',n,'ueberstreckt mm %.1f | tiefster Punkt mm %.1f..%.1f | Rutschen m/s Median %.2f max %.2f von %.2f'%(mo*1000,min(low)*1000,max(low)*1000,np.median(sl) if sl else 0,max(sl) if sl else 0,0 if n=='Stehen' else P['v']))
    print('ERG    ',[max(0,x) for x in ov[n]])
