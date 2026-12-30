from uni import *
import UnityPy.helpers.ResourceReader as RR, UnityPy.export.Texture2DConverter as TC
def grd(p,af,off,size):
    with open(os.path.join(D,p.split('/')[-1]),'rb') as f: f.seek(off); return f.read(size)
RR.get_resource_data=grd
if hasattr(TC,'get_resource_data'): TC.get_resource_data=grd
for fn,p in(('sharedassets2.assets',775),('sharedassets2.assets',670),('sharedassets0.assets',183)):
    t=openf(fn).objects[p].read(); im=t.image; im.save(t.m_Name.replace(' ','_')+'.png'); print(t.m_Name,im.size,im.mode)
