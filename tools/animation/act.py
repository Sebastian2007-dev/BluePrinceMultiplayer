"""Handlungen der Figur mit Werkzeug in der Hand. Achsen wie in gait.py: x links, y hinten, z oben, Meter im Modellmass."""
from gait import *
V=lambda *a:np.array(a,float)
K=1/S      # echte Meter -> Modellmass
SPINE=('DEF-spine','DEF-spine.001','DEF-spine.002','DEF-spine.003')
# Werkzeuge: Punkt = Matrix @ Unity-Punkt. Danach zeigt y vom Griff zur Spitze, z ist die Oberseite.
TOOLS={
 'SHOVEL':([[-1,0,0,0],[0,0,1,.34],[0,1,0,0]]),
 'SLEDGE HAMMER':([[0,0,1,0],[1,0,0,.81],[0,1,0,-.052]]),
 'POWER HAMMER':([[1,0,0,0],[0,1,0,.04],[0,0,1,0]]),
 'JACK HAMMER':([[-1,0,0,0],[0,-1,0,.22],[0,0,1,0]]),
 'Blueprint Unrolled A':([[0,0,.46,0],[.36,0,0,0],[0,.4,0,0]]),
 'GEAR WRENCH':([[1.83,0,0,0],[0,1.83,0,.10],[0,0,1.83,0]]),
}
def smooth(keys,t):
    """Bewegung durch Stuetzpunkte (Zeit, Vektor), am Anfang und Ende in Ruhe"""
    T=[k[0] for k in keys]; Y=np.array([np.atleast_1d(k[1]) for k in keys],float); n=len(T); m=np.zeros_like(Y)
    for i in range(1,n-1):
        a=(Y[i]-Y[i-1])/(T[i]-T[i-1]); b=(Y[i+1]-Y[i])/(T[i+1]-T[i]); ok=a*b>0; m[i]=np.where(ok,2*a*b/np.where(ok,a+b,1),0)
    i=min(max(np.searchsorted(T,t,side='right')-1,0),n-2); h=T[i+1]-T[i]; s=min(max((t-T[i])/h,0),1)
    return (2*s**3-3*s**2+1)*Y[i]+(s**3-2*s**2+s)*h*m[i]+(-2*s**3+3*s**2)*Y[i+1]+(s**3-s**2)*h*m[i+1]
def frame(y,x):
    """Lage eines Werkzeugs: y entlang des Stiels, x ungefaehr"""
    y=norm(y); x=norm(x-y*y.dot(x)); return np.c_[x,y,np.cross(x,y)]
def body(rig,pos,tilt,lean,turn=0,look=0,side=0,feet=((.115,-.03,8),(-.115,.03,-8)),hipturn=0,headturn=0):
    Q={}; Qp=Rz(hipturn)@Rx(tilt); over=0; h=rig.h
    for sd,(x,y,yaw) in zip('LR',feet):
        a=h['DEF-foot.'+sd]; ank,Qf=foot(rig,sd,V(x,a[1]+y,0),0,yaw); s=1 if sd=='L' else -1
        th,sh,ov,_,_=leg(rig,sd,Qp,pos,ank,Rz(yaw*1.2+s*4)@V(0,-1,0)); over=max(over,ov); Q['DEF-thigh.'+sd],Q['DEF-shin.'+sd],Q['DEF-foot.'+sd],Q['DEF-toe.'+sd]=th,sh,Qf,Qf
    chest=Rz(turn)@Rx(lean)@Ry(side); pose_common(rig,Q,Qp,chest,Rz(turn*.5+headturn)@Rx(look)@Ry(side*.3)); return Q,over
def shoulder(rig,Q,pos,side,clav):
    s=1 if side=='L' else -1; p=rig.root+pos
    for a,b in zip(SPINE,SPINE[1:]): p=p+Q[a]@(rig.h[b]-rig.h[a])
    p=p+Q[SPINE[-1]]@(rig.h['DEF-shoulder.'+side]-rig.h[SPINE[-1]]); C=Q[SPINE[-1]]@Rz(-s*clav); Q['DEF-shoulder.'+side]=C
    return p+C@(rig.h['DEF-upper_arm.'+side]-rig.h['DEF-shoulder.'+side])
def rest_hand(rig,side):
    s=1 if side=='L' else -1; d=norm(rig.h['DEF-f_middle.01.'+side]-rig.h['DEF-hand.'+side]); n=norm(np.cross(V(0,-s,0),d)); n=n if n[2]<0 else -n
    return d,n,np.cross(d,n)*(-1 if np.cross(d,n)[1]>0 else 1)      # Finger, Handflaeche, Daumenseite
def hand(rig,Q,pos,side,point,d,t,curl=62,reach=.07,depth=.026,hint=(0,.35,-1),clav=0,fingers=None,thumb=None):
    """Hand so, dass Punkt in der Handflaeche liegt. d: Richtung der Finger, t: Daumenseite. Liefert, wie weit der Arm zu kurz ist"""
    h=rig.h; s=1 if side=='L' else -1; d0,n0,t0=rest_hand(rig,side); c=np.sign(np.cross(d0,t0).dot(n0))
    t=norm(np.asarray(t,float)); d=norm(np.asarray(d,float)); t=norm(t-d*d.dot(t)); n=c*np.cross(d,t); W=np.c_[d,n,t]@np.c_[d0,n0,t0].T
    wrist=np.asarray(point,float)-d*reach-n*depth; sh=shoulder(rig,Q,pos,side,clav)
    u0=h['DEF-forearm.'+side]-h['DEF-upper_arm.'+side]; f0=h['DEF-hand.'+side]-h['DEF-forearm.'+side]; L1,L2=np.linalg.norm(u0),np.linalg.norm(f0)
    v=wrist-sh; D=np.linalg.norm(v); over=D-(L1+L2)*.995; D=min(D,(L1+L2)*.995); D=max(D,abs(L1-L2)+.02); u=norm(v); hn=V(hint[0]*s,hint[1],hint[2]); hn=norm(hn-u*u.dot(hn))
    co=(L1*L1+D*D-L2*L2)/(2*L1*D); el=sh+u*L1*co+hn*L1*np.sqrt(max(0,1-co*co)); w=sh+u*D
    ax0=norm(np.cross(norm(u0),V(0,-1,0))); ax=norm(np.cross(el-sh,w-el))
    def fr(a,b): a=norm(a); b=norm(b-a*a.dot(b)); return np.c_[a,b,np.cross(a,b)]
    H=fr(el-sh,ax)@fr(u0,ax0).T; E=fr(w-el,ax)@fr(f0,ax0).T
    # Unterarm dreht einen Teil der Handdrehung mit
    X=E.T@W; a0=norm(f0); r=norm(n0-a0*a0.dot(n0)); q=X@r; q=q-a0*a0.dot(q); tw=np.degrees(np.arctan2(np.cross(r,q).dot(a0),r.dot(q))) if np.linalg.norm(q)>1e-3 else 0
    E=E@R(a0,tw*.6); Q['DEF-upper_arm.'+side]=H; Q['DEF-forearm.'+side]=E; Q['DEF-hand.'+side]=W
    curls=fingers or (curl,)*4
    for fi,(f,k) in enumerate((('f_index',.95),('f_middle',1.),('f_ring',1.05),('f_pinky',1.1))):
        A=W
        for j,m in(('01',.8),('02',1.25),('03',.8)):
            b=f'DEF-{f}.{j}.{side}'; fd=norm(rig.t[b]-h[b]); A=A@R(np.cross(fd,n0),curls[fi]*k*m); Q[b]=A
    A=W
    for j,m in(('02',.5),('03',.6)):
        b=f'DEF-thumb.{j}.{side}'; fd=norm(rig.t[b]-h[b]); A=A@R(np.cross(fd,n0),(curl*.8 if thumb is None else thumb)*m); Q[b]=A
    return over,np.degrees(np.arccos(np.clip(norm(w-el).dot(d),-1,1))),tw
def sheet(c,tip):
    """aufgeschlagener Plan: y zeigt vom Leser weg, z zum Gesicht"""
    y=V(0,-np.cos(rad(tip)),np.sin(rad(tip))); return frame(y,V(-1,0,0)),np.asarray(c,float)
def at(A,a,x=0,y=0,z=0): return a+A@V(x,y,z)
def karte(rig,p):
    w=2*pi*p; br=np.sin(2*w); pos=V(.006*np.sin(w),.004,-.006+.0015*br); look=curve([(0,0),(.2,7),(.42,8),(.6,-7),(.85,-6)],p)
    Q,o=body(rig,pos,2,5+.5*br,look=27+2*np.sin(w+1),headturn=look); A,a=sheet(V(.004*np.sin(w),-.30,1.045+.003*br),36+1.5*np.sin(w)); r=[]
    for sd,s in(('L',1),('R',-1)): r.append(hand(rig,Q,pos,sd,at(A,a,-s*.185,-.06),A@V(s*.8,.6,0),A@V(-s*.6,.8,0),reach=.085,depth=.026,curl=3,hint=(.45,.2,-1),thumb=25))
    return Q,pos,o,r,('Blueprint Unrolled A','L',A,a)
def draften(rig,p):
    """Ueberlegen: rechte Hand am Kinn, der linke Arm stuetzt den Ellbogen, der Blick wandert"""
    w=2*pi*p; br=np.sin(2*w); pos=V(.012*np.sin(w),.008,-.006+.0015*br)
    look=curve([(0,13),(.30,14),(.42,-3),(.62,-4),(.74,12)],p); tilt=curve([(0,-3),(.30,-4),(.42,5),(.62,5),(.74,-3)],p); wander=curve([(0,5),(.30,-6),(.42,9),(.62,11),(.74,5)],p)
    Q,o=body(rig,pos,1,3+.5*br,turn=2,look=look,side=tilt*.5,headturn=wander,feet=((.12,-.05,14),(-.115,.05,-12))); r=[]
    tap=max(0,np.sin(5*w))*(1-curve([(0,0),(.30,0),(.40,1),(.64,1),(.74,0)],p)); chin=V(-.01+.0010*wander,-.118-.0010*look,1.312-.0012*look)
    r.append(hand(rig,Q,pos,'R',chin,V(.42,.12,.90),V(-.80,-.25,.45),fingers=(38+14*tap,58,66,72),thumb=12,reach=.085,depth=.030,hint=(.12,-.35,-1)))
    r.append(hand(rig,Q,pos,'L',V(-.125,-.180,1.005),V(-1,-.05,.12),V(.05,-.55,.83),curl=30,reach=.075,depth=.030,hint=(.55,.25,-1),thumb=18))
    return Q,pos,o,r,None
def greifen(rig,p):
    k=smooth([(0,0),(.40,1),(.52,1),(1,0)],p)[0]; pos=V(0,.012*k,-.008-.035*k); Q,o=body(rig,pos,2+6*k,3+15*k,turn=11*k,look=4+18*k)
    arm(rig,Q,'L',Q['DEF-spine.003'],2-10*k,9,18,twist=6,curl=32,pron=14)
    c=smooth([(0,V(-.235,-.02,.72)),(.18,V(-.22,-.20,.86)),(.42,V(-.10,-.47,.93)),(.52,V(-.10,-.47,.93)),(.75,V(-.13,-.27,1.0)),(1,V(-.235,-.06,.76))],p)
    d=smooth([(0,V(0,-.1,-1)),(.2,V(.05,-.8,-.5)),(.42,V(.1,-1,-.1)),(.75,V(.35,-.8,.2)),(1,V(0,-.3,-.95))],p); t=smooth([(0,V(.2,-1,0)),(.25,V(.7,-.2,.6)),(.75,V(.4,.2,.9)),(1,V(.2,-1,.2))],p)
    cu=smooth([(0,26),(.25,6),(.42,8),(.54,48),(.8,48),(1,28)],p)[0]; r=[hand(rig,Q,pos,'R',c,d,t,curl=cu,hint=(.5,.6,-1))]; return Q,pos,o,r,None
def hammer(rig,p):
    th=smooth([(0,75),(.20,132),(.27,134),(.40,-14),(.47,-10),(.60,-13),(1,60)],p)[0]; a=smooth([(0,V(-.05,-.27,.86)),(.20,V(-.09,-.13,1.27)),(.27,V(-.09,-.13,1.28)),(.40,V(-.02,-.23,.80)),(.60,V(-.02,-.22,.81)),(1,V(-.05,-.27,.86))],p)
    k=smooth([(0,.2),(.24,-.5),(.40,1),(.62,1),(1,.2)],p)[0]; pos=V(0,.03*max(k,0),-.03-.075*max(k,0)); Q,o=body(rig,pos,5+8*k,6+24*k,turn=-6+6*k,look=12+14*max(k,0),feet=((.13,-.10,10),(-.13,.13,-22)))
    d=V(0,-np.cos(rad(th)),np.sin(rad(th))); f=V(0,-np.sin(rad(th)),-np.cos(rad(th))); A=frame(d,f); r=[]
    r.append(hand(rig,Q,pos,'R',at(A,a,0,.20),f+.45*d,d,hint=(1,.4,-.7),clav=6)); r.append(hand(rig,Q,pos,'L',at(A,a,0,.07),f+.35*d,d,hint=(1,.3,-.7),clav=12))
    return Q,pos,o,r,('SLEDGE HAMMER','R',A,a)
def wand(rig,p):
    """Power Hammer: seitlich ausholen, gegen die Wand schlagen, Kopf rattert kurz nach"""
    az=smooth([(0,-52),(.06,-54),(.24,40),(.40,40),(.55,28),(1,-52)],p)[0]; el=smooth([(0,38),(.06,38),(.24,5),(.40,5),(.55,8),(1,38)],p)[0]
    k=smooth([(0,-.6),(.06,-.65),(.24,1),(.40,1),(1,-.6)],p)[0]; m=max(k,0); z=np.sin(2*pi*(p-.24)/.04)*np.sin(pi*(p-.24)/.16) if .24<p<.40 else 0
    a=smooth([(0,V(-.10,-.24,1.0)),(.06,V(-.10,-.235,1.0)),(.24,V(.08,-.34,.97)),(.40,V(.08,-.34,.97)),(.55,V(.06,-.33,.96)),(1,V(-.10,-.24,1.0))],p)+V(0,.006*z,0)
    pos=V(-.03+.05*(k+.6)/1.6,.02-.05*m,-.055-.03*m); Q,o=body(rig,pos,5+3*m,8+9*m+.5*z,turn=-14+24*k,look=8+3*m,feet=((.13,-.19,14),(-.14,.15,-34)),hipturn=-8+10*k,headturn=6-10*k)
    ca,sa,ce,se=np.cos(rad(az)),np.sin(rad(az)),np.cos(rad(el)),np.sin(rad(el)); d=V(-ca*ce,-sa*ce,se); A=frame(d,V(-sa,ca,0)); ro=62*(1-k)/1.6; r=[]
    f=lambda g:-A[:,0]*np.cos(rad(g))+A[:,2]*np.sin(rad(g)); fr,fl=f(ro),f(ro*.45); A=frame(d,-fr)      # Hammer dreht sich beim Ausholen mit der rechten Hand
    r.append(hand(rig,Q,pos,'R',at(A,a,0,.27),fr+.5*d,d,hint=(.4,.3,-1),clav=4)); r.append(hand(rig,Q,pos,'L',at(A,a,0,.07),fl+.5*d,d,hint=(.4,.3,-1),clav=12))
    return Q,pos,o,r,('POWER HAMMER','R',A,a)
def boden(rig,p):
    v=np.sin(2*pi*4*p); w2=np.cos(2*pi*8*p); pos=V(.001*w2,.045,-.075+.004*v); Q,o=body(rig,pos,12,24+.5*v,look=30+.6*w2,feet=((.17,-.02,14),(-.17,.05,-14)))
    a=V(.002*w2,-.27,.99+.008*v); A=frame(V(.01*w2,-.16,-1),V(-1,0,0)); r=[]
    for sd,s in(('L',1),('R',-1)): r.append(hand(rig,Q,pos,sd,at(A,a,-s*.16,.10),V(s*.0,-.85,-.5),V(-s,0,0),hint=(1.1,.25,-.5)))
    return Q,pos,o,r,('JACK HAMMER','R',A,a)
def werken(rig,p):
    w=2*pi*p; z=26*np.sin(2*w); pos=V(.006*np.sin(w),.035,-.035); Q,o=body(rig,pos,8,21+np.sin(2*w),turn=2*np.sin(2*w),look=36,feet=((.12,-.02,8),(-.12,.02,-10)))
    piv=V(.03,-.40,.86); y=Rz(z)@V(.80,-.45,-.18); a=piv-norm(y)*.30; A=frame(y,V(.4,.7,0)); r=[]
    r.append(hand(rig,Q,pos,'L',V(.10,-.40,.84),V(-.45,-.8,-.45),V(-.8,.45,.1),curl=38,hint=(.9,.3,-.6),reach=.08,depth=.03)); r.append(hand(rig,Q,pos,'R',at(A,a,0,.02),np.cross(A[:,1],V(0,0,1))+V(0,0,-.35),A[:,1],hint=(1,.5,-.5)))
    return Q,pos,o,r,('GEAR WRENCH','R',A,a)
def graben(rig,p):
    g=smooth([(0,V(-.15,.03,.93)),(.16,V(-.15,.09,.98)),(.32,V(-.15,.0,.86)),(.40,V(-.15,.0,.85)),(.56,V(-.16,.08,.77)),(.74,V(-.19,.06,.80)),(.84,V(-.20,.05,.82)),(1,V(-.15,.03,.93))],p)
    d=smooth([(0,V(.13,-.75,-.64)),(.16,V(.13,-.72,-.68)),(.32,V(.13,-.73,-.70)),(.40,V(.13,-.73,-.70)),(.56,V(.15,-.88,-.42)),(.74,V(.25,-.95,-.12)),(.84,V(.62,-.80,-.02)),(1,V(.13,-.75,-.64))],p)
    k=smooth([(0,.3),(.16,.1),(.34,1),(.56,1),(.78,.45),(1,.3)],p)[0]; tu=smooth([(0,0),(.56,-6),(.74,0),(.86,24),(1,0)],p)[0]; ro=smooth([(0,0),(.72,0),(.86,-55),(1,0)],p)[0]
    pos=V(.01,.05*k,-.06-.10*k); Q,o=body(rig,pos,8+10*k,20+24*k,turn=tu,look=24+8*k,feet=((.14,-.15,8),(-.13,.09,-25)),hipturn=tu*.3)
    y=norm(d); A=frame(y,V(-1,0,0))@Ry(ro); r=[hand(rig,Q,pos,'R',g,A[:,2]*.35+y,-A[:,0],hint=(.25,1,.1),reach=.075)]
    r.append(hand(rig,Q,pos,'L',at(A,g,0,.31),frame(y,V(-1,0,0))@V(1,.25,.1),y,hint=(.9,-.1,-1),clav=8)); return Q,pos,o,r,('SHOVEL','R',A,g)
def terminal(rig,p):
    """Tippen im Stehen, zwischendurch ein Blick auf den Bildschirm"""
    w=2*pi*p; pos=V(.004*np.sin(w),.022,-.022); look=curve([(0,24),(.50,24),(.62,9),(.86,9)],p); on=1-curve([(0,0),(.52,0),(.62,.85),(.84,.85),(.94,0)],p)
    Q,o=body(rig,pos,5,15+.6*np.sin(w),look=look,feet=((.12,-.04,8),(-.12,.04,-10))); r=[]
    for sd,s,n,ph in(('L',1,5,.0),('R',-1,6,2.1)):
        b=np.sin(2*pi*n*p+ph); k=max(0,b)*on; f=[20+16*on*max(0,np.sin(2*pi*n*p+ph+j*1.7)) for j in range(4)]
        r.append(hand(rig,Q,pos,sd,V(s*.10+.022*on*np.sin(2*w+ph),-.385+.012*on*np.sin(3*w+ph),.885+.014*k),V(-s*.18,-1,-.12),V(-s,-.18,.12),fingers=f,thumb=18,reach=.10,depth=.02,hint=(.55,.35,-1)))
    return Q,pos,o,r,None
def teleskop(rig,p):
    """Vorgebeugt durch das Okular schauen, links das Rohr halten, rechts scharf stellen"""
    w=2*pi*p; tw=22*np.sin(2*w); pos=V(.008*np.sin(w),.03,-.05); Q,o=body(rig,pos,8,19+.7*np.sin(w),turn=-7,look=-9+1.5*np.sin(w+1),side=-3,feet=((.12,-.13,8),(-.13,.11,-26)),hipturn=-5,headturn=5); r=[]
    r.append(hand(rig,Q,pos,'L',V(.075,-.40,1.32),V(-.55,-.45,.70),V(.1,-.75,-.4)*-1,curl=44,hint=(.7,.2,-1),clav=8))
    d=Ry(tw)@V(.30,-.72,.62); r.append(hand(rig,Q,pos,'R',V(-.085,-.31,1.29),d,V(.75,.15,-.1)+.5*V(0,.6,.7),fingers=(38,44,50,56),thumb=30,reach=.10,depth=.02,hint=(.9,.25,-1)))
    return Q,pos,o,r,None
def kraulen(rig,Q,pos,c,p,hint=(.6,.5,-.8)):
    """rechte Hand streicht dreimal ueber den Kopf vor ihr: vor aufgelegt, zurueck leicht angehoben"""
    u=(3*p)%1; s=smooth([(0,0),(.62,1),(1,0)],u)[0]; up=np.sin(pi*max(0,(u-.62)/.38))*.022; e=smooth([(0,0),(.12,1),(.88,1),(1,0)],p)[0]
    t=np.asarray(c,float)+V(.012*np.sin(2*pi*u),-.05+.10*s,up); start=V(-.22,-.16,c[2]+.12); w=start*(1-e)+t*e
    return hand(rig,Q,pos,'R',w,V(.22,-1,-.28+.25*(1-s)),V(.95,.2,.25),fingers=(10+10*s,13+12*s,17+13*s,22+12*s),thumb=10,reach=.09,depth=.022,hint=hint)
def streicheln(rig,p):
    """vorgebeugt, Kopf in Hueft- bis Kniehoehe"""
    k=smooth([(0,.25),(.14,1),(.86,1),(1,.25)],p)[0]; b=np.sin(6*pi*p); pos=V(.01,.075*k,-.03-.085*k)
    Q,o=body(rig,pos,10+18*k,12+38*k+.8*b,turn=9*k,look=30+22*k,side=-2*k+1.5*b*k,feet=((.13,-.13,10),(-.13,.10,-20)),hipturn=2*k,headturn=3*np.sin(2*pi*p))
    r=[kraulen(rig,Q,pos,V(-.03,-.45,.62),p)]
    r.append(hand(rig,Q,pos,'L',V(.17,-.215,.60+.10*(1-k)),V(-.15,-.55,-.85),V(-.9,-.3,.1),curl=30,reach=.08,depth=.03,hint=(1,.4,-.2)))
    return Q,pos,o,r,None
def hocken(rig,p):
    """in die Hocke, fuer Katzen und liegende Hunde"""
    k=smooth([(0,.35),(.16,1),(.84,1),(1,.35)],p)[0]; b=np.sin(6*pi*p); pos=V(.0,.10*k,-.05-.44*k)
    Q,o=body(rig,pos,14+12*k,14+26*k+.8*b,turn=9*k,look=26+14*k,side=1.5*b*k,feet=((.14,-.16,14),(-.14,.10,-18)),headturn=3*np.sin(2*pi*p))
    r=[kraulen(rig,Q,pos,V(-.03,-.45,.30+.35*(1-k)),p)]
    r.append(hand(rig,Q,pos,'L',V(.17,-.24,.47+.30*(1-k)),V(-.3,-.8,-.4),V(-.9,.2,.3),curl=28,reach=.08,depth=.03,hint=(1,.3,-.2)))
    return Q,pos,o,r,None
# Name: (Funktion, Dauer in Sekunden, Bilder, wiederholen). Reihenfolge wie Motions.Act im Mod
ACTS={'Draften':(draften,6.,60,1),'Greifen':(greifen,.9,28,0),'Karte':(karte,6.,48,1),'Hammer':(hammer,1.15,46,0),'Power Hammer':(wand,1.25,60,1),'Presslufthammer':(boden,.5,32,1),'Werkbank':(werken,3.,48,1),'Graben':(graben,1.4,46,0),'Terminal':(terminal,4.,96,1),'Teleskop':(teleskop,6.,60,1),'Streicheln':(streicheln,2.6,60,0),'Hocken':(hocken,2.6,60,0)}
def action(rig,name,p):
    Q,pos,o,r,prop=ACTS[name][0](rig,p); Q['DEF-bag_main']=Q['DEF-spine.003']; return Q,pos,o,r,prop
