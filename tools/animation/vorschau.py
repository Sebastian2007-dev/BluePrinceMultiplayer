"""Vorschauvideo aller Bewegungen und Handlungen: blender -b -P vorschau.py -- [neu|Name,Name] <Ordner>. Braucht v2.blend und props.pkl"""
import sys,os,pickle; sys.path.insert(0,os.getcwd()); from anim import *; from act import *; from shot import *
OUT=os.path.abspath(sys.argv[-1]); W=(sys.argv[sys.argv.index('--')+1:-1] or [''])[0]; NAMES=list(ACTS)[list(ACTS).index('Tuer'):] if W=='neu' else W.split(',') if W else ALL+list(ACTS); ao,rig=prepare(); d=pickle.load(open('props.pkl','rb')); sc=bpy.context.scene; co=setup(720,720); F=np.diag([-1.,1,1])
a=np.radians(48); t=Vector((0,-.28,.80)); co.location=t+Vector((np.sin(a)*5,-np.cos(a)*5,1.7)); co.rotation_euler=(t-co.location).to_track_quat('-Z','Y').to_euler(); co.data.ortho_scale=2.35
COL={'SHOVEL':(.30,.33,.38,1),'SLEDGE HAMMER':(.42,.27,.15,1),'POWER HAMMER':(.45,.30,.17,1),'JACK HAMMER':(.72,.55,.12,1),'GEAR WRENCH':(.55,.60,.68,1),'Blueprint Unrolled A':(.06,.20,.62,1),'WATERING CAN':(.25,.45,.36,1)}
def mat(n,c): m=bpy.data.materials.new(n); m.diffuse_color=c; return m
obs={}; sc.display.shading.show_backface_culling=False
for n,T in TOOLS.items():
    T=np.array(T,float); obs[n]=[]; m=mat(n,COL[n])
    for p,v,tri,uv in d[n]:
        me=bpy.data.meshes.new(p); me.from_pydata(((v@T[:,:3].T+T[:,3])@F*K).tolist(),[],tri.reshape(-1,3).tolist()); me.materials.append(m); o=bpy.data.objects.new(p,me); sc.collection.objects.link(o); obs[n].append(o)
b=bpy.data.meshes.new('b'); b.from_pydata([(-1.6,-1.6,0),(1.6,-1.6,0),(1.6,1,0),(-1.6,1,0)],[],[(0,1,2,3)]); b.materials.append(mat('Boden',(.33,.36,.40,1))); sc.collection.objects.link(bpy.data.objects.new('b',b))
EN={'Stehen':'Stehen','Rueckwaerts':'Rückwärts','Draften':'Draften','Greifen':'Aufheben','Karte':'Karte öffnen','Hammer':'Hammer (Truhe)','Power Hammer':'Power Hammer (Wand)','Presslufthammer':'Presslufthammer (Boden)','Werkbank':'Werkbank','Graben':'Graben mit Schaufel','Terminal':'Computer','Teleskop':'Teleskop','Streicheln':'Streicheln (Hund)','Hocken':'Streicheln (Katze, liegender Hund)',
 'Tuer':'Tür öffnen','Aufschliessen':'Aufschließen','Durchziehen':'Karte durchziehen','Druecken':'Knopf drücken','Hebel':'Hebel ziehen','Ventil':'Ventil drehen','Deckel':'Deckel heben','Lesen':'Zettel lesen','Essen':'Essen','Tuefteln':'Tüfteln (Tresor, Rätsel)','Sitzen':'Im Boot sitzen','Schieben':'Lore schieben','Anzuenden':'Kerze anzünden','Giessen':'Gießen','Geben':'Hinreichen','Daumen':'Daumen hoch','Uhr':'Auf die Uhr sehen','Strecken':'Schultern lockern'}
f=1; r=sc.render
for name in NAMES:
    act=name in ACTS; T=ACTS[name][1] if act else dur(name); loop=act and ACTS[name][3]; L=round(FPS*(6 if name=='Draften' else 4 if act or name=='Stehen' else 3)); sc.timeline_markers.new(EN.get(name,name),frame=f)
    for k in range(L):
        s=k/FPS
        if act:
            pause=T+.35; p=(s/T)%1 if loop else min((s%pause)/T,1); Q,pos,_,_,prop=action(rig,name,p)
        else: Q,pos,_,_=sample(rig,name,(s/T)%1); prop=None
        apply(ao,rig,Q,pos)
        for m in Q: ao.pose.bones[m].keyframe_insert('rotation_quaternion',frame=f)
        ao.pose.bones['DEF-spine'].keyframe_insert('location',frame=f)
        for n,os_ in obs.items():
            on=bool(prop) and prop[0]==n
            for o in os_:
                if k==0: o.hide_render=not on; o.keyframe_insert('hide_render',frame=f)
                if on: M=np.eye(4); M[:3,:3]=prop[2]; M[:3,3]=prop[3]; o.matrix_world=Matrix(M.tolist()); o.keyframe_insert('location',frame=f); o.keyframe_insert('rotation_euler',frame=f)
        f+=1
# Euler-Spruenge zwischen Bildern spielen keine Rolle: jedes Bild hat seinen eigenen Schluessel
sc.frame_start=1; sc.frame_end=f-1; r.fps=FPS; r.use_stamp=True
for x in('date','time','render_time','frame','scene','camera','filename','lens','frame_range','memory','hostname'):
    if hasattr(r,'use_stamp_'+x): setattr(r,'use_stamp_'+x,False)
r.use_stamp_marker=True; r.stamp_font_size=26; r.image_settings.file_format='FFMPEG'; r.ffmpeg.format='MPEG4'; r.ffmpeg.codec='H264'; r.ffmpeg.constant_rate_factor='HIGH'
r.filepath=os.path.join(OUT,'Vorschau neu.mp4' if W=='neu' else 'Vorschau Auswahl.mp4' if W else 'Vorschau.mp4'); bpy.ops.render.render(animation=True); print('ERG film',f-1,'Bilder')
