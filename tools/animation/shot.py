import bpy,sys,math
from mathutils import Vector
def setup(w=420,h=760):
    s=bpy.context.scene; s.render.engine='BLENDER_WORKBENCH'; s.render.resolution_x=w; s.render.resolution_y=h; s.display.shading.light='STUDIO'; s.display.shading.color_type='TEXTURE'; s.display.shading.show_backface_culling=True
    s.display.render_aa='FXAA'; s.world=bpy.data.worlds.new('w'); s.world.color=(.45,.5,.55); s.view_settings.view_transform='Standard'
    c=bpy.data.cameras.new('c'); c.type='ORTHO'; co=bpy.data.objects.new('c',c); s.collection.objects.link(co); s.camera=co; return co
def view(co,ang,name,target=(0,0,.86),scale=1.95):
    a=math.radians(ang); t=Vector(target); co.location=t+Vector((math.sin(a)*5,-math.cos(a)*5,0)); co.rotation_euler=(t-co.location).to_track_quat('-Z','Y').to_euler(); co.data.ortho_scale=scale
    bpy.context.scene.render.filepath=name; bpy.ops.render.render(write_still=True)
