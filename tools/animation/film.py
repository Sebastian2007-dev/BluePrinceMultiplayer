import sys,os; sys.path.insert(0,os.getcwd()); from anim import *; from shot import *
OUT=sys.argv[-1]; bpy.ops.wm.open_mainfile(filepath=os.path.join(OUT,'Simon.blend')); ao=[o for o in bpy.data.objects if o.type=='ARMATURE'][0]; co=setup(480,560); s=bpy.context.scene; s.render.fps=30
a=np.radians(55); t=Vector((0,0,.78)); co.location=t+Vector((np.sin(a)*5,-np.cos(a)*5,1.0)); co.rotation_euler=(t-co.location).to_track_quat('-Z','Y').to_euler(); co.data.ortho_scale=1.9
f=1; s.render.use_stamp=True
for x in('date','time','render_time','frame','scene','camera','filename','lens','frame_range','memory','hostname'):
    if hasattr(s.render,'use_stamp_'+x): setattr(s.render,'use_stamp_'+x,False)
s.render.use_stamp_marker=True; s.render.stamp_font_size=20
ao.animation_data.action=None
tr=ao.animation_data.nla_tracks.new()
for n in ALL:
    A=bpy.data.actions[n]; L=round(dur(n)*30) if n=='Stehen' else 90; st=tr.strips.new(n,f,A); st.action_frame_end=1+dur(n)*30; st.repeat=L/(dur(n)*30); s.timeline_markers.new(n,frame=f); f=int(np.ceil(st.frame_end))+1
s.frame_start=1; s.frame_end=f-1; s.render.image_settings.file_format='FFMPEG'; s.render.ffmpeg.format='MPEG4'; s.render.ffmpeg.codec='H264'; s.render.ffmpeg.constant_rate_factor='HIGH'; s.render.filepath=os.path.join(OUT,'Vorschau.mp4'); bpy.ops.render.render(animation=True); print('ERG film',f-1,'Bilder')
