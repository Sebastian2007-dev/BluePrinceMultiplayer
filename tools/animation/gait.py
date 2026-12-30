"""Berechnet natuerliche Bewegungen fuer Simon. Achsen: x links, y hinten, z oben, Meter im Modellmass."""
import numpy as np
from math import radians as rad, pi
def norm(v): return v/np.linalg.norm(v)
def R(axis,deg):
    a=norm(np.asarray(axis,float)); t=rad(deg); K=np.array([[0,-a[2],a[1]],[a[2],0,-a[0]],[-a[1],a[0],0]]); return np.eye(3)+np.sin(t)*K+(1-np.cos(t))*K@K
Rx=lambda d:R((1,0,0),d); Ry=lambda d:R((0,1,0),d); Rz=lambda d:R((0,0,1),d)
def curve(keys,t,period=1.):
    """periodische Kurve durch Stuetzpunkte ohne Ueberschwingen (PCHIP)"""
    k=np.array(sorted(keys),float); x,y=k[:,0],k[:,1]; X=np.r_[x-period,x,x+period]; Y=np.r_[y,y,y]; h=np.diff(X); d=np.diff(Y)/h; m=np.zeros(len(X))
    for i in range(1,len(X)-1):
        if d[i-1]*d[i]>0: w1=2*h[i]+h[i-1]; w2=h[i]+2*h[i-1]; m[i]=(w1+w2)/(w1/d[i-1]+w2/d[i])
    t=t%period; i=np.searchsorted(X,t,side='right')-1; s=(t-X[i])/h[i]
    return (2*s**3-3*s**2+1)*Y[i]+(s**3-2*s**2+s)*h[i]*m[i]+(-2*s**3+3*s**2)*Y[i+1]+(s**3-s**2)*h[i]*m[i+1]
def rotvec_mix(A,B,t):
    """Drehung zwischen A und B"""
    D=B@A.T; c=np.clip((np.trace(D)-1)/2,-1,1); a=np.arccos(c)
    if a<1e-7: return A
    ax=np.array([D[2,1]-D[1,2],D[0,2]-D[2,0],D[1,0]-D[0,1]]); return R(ax,np.degrees(a)*t)@A
class Rig:
    def __init__(s,heads,tails):
        s.h={k:np.array(v,float) for k,v in heads.items()}; s.t={k:np.array(v,float) for k,v in tails.items()}
        s.root=s.h['DEF-spine']
def leg(rig,side,Qp,pos,ankle,hint):
    h=rig.h; hip=rig.root+pos+Qp@(h['DEF-thigh.'+side]-rig.root)
    k0=h['DEF-shin.'+side]-h['DEF-thigh.'+side]; a0=h['DEF-foot.'+side]-h['DEF-shin.'+side]; L1,L2=np.linalg.norm(k0),np.linalg.norm(a0)
    v=ankle-hip; D=np.linalg.norm(v); over=D-(L1+L2)*.9985; D=min(D,(L1+L2)*.9985); u=norm(v)
    c=(L1*L1+D*D-L2*L2)/(2*L1*D); f=norm(hint-u*u.dot(hint)); knee=hip+u*L1*c+f*L1*np.sqrt(max(0,1-c*c)); ank=hip+u*D
    n=norm(np.cross(f,u))                      # Kniescharnier, zeigt nach links
    if n@(Qp@np.array([1.,0,0]))<0: n=-n
    def fr(d,n): d=norm(d); n=norm(n-d*d.dot(n)); return np.c_[np.cross(n,d),n,d]
    x=np.array([1.,0,0]); return fr(knee-hip,n)@fr(k0,x).T, fr(ank-knee,n)@fr(a0,x).T, over, hip, knee
def foot(rig,side,ref,pitch,yaw):
    """Knoechel aus Fussstellung. pitch>0: auf der Ferse, pitch<0: auf dem Ballen"""
    a=rig.h['DEF-foot.'+side]; piv=np.array([a[0],.045,0]) if pitch>0 else np.array([a[0],rig.h['DEF-toe.'+side][1],0]); base=np.array([a[0],a[1],0])
    Q=Rz(yaw)@Rx(-pitch); return ref+Rz(yaw)@(piv-base)+Q@(a-piv), Q
SOLE=-.0083
def ground(rig,side,ank,Qf,toe,grounded,lift):
    """setzt den tiefsten Punkt der Sohle auf den Boden, im Schwung hoechstens anheben"""
    a=rig.h['DEF-foot.'+side]; b=rig.h['DEF-toe.'+side]; ball=Qf@(np.array([a[0],b[1],SOLE])-a); Qt=Qf@Rx(-toe)
    pts=[Qf@(np.array([a[0],y,SOLE])-a) for y in HEEL]+[ball,Qf@(b-a)+Qt@(np.array([a[0],TIP,SOLE])-b),Qf@(b-a)+Qt@(np.array([a[0],TIP+.03,SOLE])-b)]
    low=ank[2]+min(p[2] for p in pts)-SOLE
    return ank-np.array([0,0,low if grounded else min(0,low-lift)])
HEEL=(.045,.02); TIP=-.224
def pose_common(rig,Q,Qp,chest,head,lean=0):
    Q['DEF-spine']=Qp
    for n,w in(('DEF-spine.001',.3),('DEF-spine.002',.65),('DEF-spine.003',1)): Q[n]=rotvec_mix(Qp,chest,w)
    for n,w in(('DEF-spine.004',.35),('DEF-spine.005',.7),('DEF-spine.006',1)): Q[n]=rotvec_mix(chest,head,w)
def arm(rig,Q,side,chest,flex,abd,elbow,twist=0,wrist=0,curl=18,clav=0,pron=0):
    s=1 if side=='L' else -1; h=rig.h
    Q['DEF-shoulder.'+side]=C=chest@Rz(-s*clav)
    d0=norm(h['DEF-forearm.'+side]-h['DEF-upper_arm.'+side]); hang=np.degrees(np.arctan2(-d0[2],abs(d0[0])))
    H=C@Rx(-flex)@Rz(s*twist)@Ry(s*(90-hang-abd)); Q['DEF-upper_arm.'+side]=H
    ax=norm(np.cross(d0,np.array([0,-1.,0])))    # Ellbogen beugt nach vorn
    E=H@R(ax,elbow); Q['DEF-forearm.'+side]=E
    n=norm(np.cross(np.array([0,-s*1.,0]),d0)); n=n if n[2]<0 else -n    # Handflaeche in Ruhe
    W=E@R(d0,s*pron)@R(ax,wrist); Q['DEF-hand.'+side]=W
    for fi,(f,k) in enumerate((('f_index',.75),('f_middle',.95),('f_ring',1.1),('f_pinky',1.2))):
        A=W
        for j,m in(('01',.8),('02',1.25),('03',.8)):
            b=f'DEF-{f}.{j}.{side}'; fd=norm(rig.t[b]-h[b]); A=A@R(np.cross(fd,n),curl*k*m); Q[b]=A
    A=W
    for j,m in(('02',.5),('03',.6)):
        b=f'DEF-thumb.{j}.{side}'; fd=norm(rig.t[b]-h[b]); A=A@R(np.cross(fd,n),curl*m); Q[b]=A
def locomotion(rig,phi,P):
    """phi 0..1, 0 = linke Ferse setzt auf"""
    w=2*pi; c=lambda x,k=1:np.cos(w*k*(phi-x)); dirv=np.array([np.sin(rad(P['dir'])),-np.cos(rad(P['dir'])),0]); hy=P['hipyaw']
    D=P['duty']; T=P['T']; stance=P['v']*D*T; front=P['front']
    Qp=Rz(hy-P['yaw']*c(P.get('yawlag',.02)))@Rx(P['tilt'])@Ry(-P['list']*c(D/2-.08))
    up=Rz(hy)
    pos=up@np.array([P['sway']*c(D/2),P.get('surge',.008)*c(.12,2),0])+np.array([0,0,-P['drop']-P['bob']*c(P['low'],2)])
    Q={}; over=0; info={}
    for side,o in(('L',0.),('R',.5)):
        s=1 if side=='L' else -1; t=(phi-o)%1; a=rig.h['DEF-foot.'+side]
        if t<D: along=front*stance-P['v']*T*t; lift=0
        else:
            u=(t-D)/(1-D); p0=front*stance-stance; p1=front*stance; m=-P['v']*T*(1-D)*P.get('retract',1.)
            along=(2*u**3-3*u**2+1)*p0+(u**3-2*u**2+u)*m+(-2*u**3+3*u**2)*p1+(u**3-u**2)*m; lift=P['lift']*np.sin(pi*u**P.get('liftskew',.8))**2
        pitch=curve(P['pitch'],t); fy=hy*.92+s*P['toeout']
        base=Rz(hy)@np.array([s*P['width'],a[1]*.6,0]); ref=base+dirv*along+np.array([0,0,lift])
        toe=curve(P['toe'],t); ank,Qf=foot(rig,side,ref,pitch,fy); ank=ground(rig,side,ank,Qf,toe,t<D,lift*.6); hint=Rz(fy)@np.array([s*P.get('kneeout',.04),-1,0])
        th,sh,ov,hip,knee=leg(rig,side,Qp,pos,ank,hint); over=max(over,ov)
        Q['DEF-thigh.'+side],Q['DEF-shin.'+side],Q['DEF-foot.'+side]=th,sh,Qf
        Q['DEF-toe.'+side]=Qf@Rx(-toe); info[side]=(ref,pitch,t<D)
    chest=Rz(P['chest']*c(.04)+hy*.12)@Rx(P['lean']+P.get('nod',1.)*c(P['low']+.06,2))@Ry(P.get('chestlist',1.2)*c(D/2-.05))
    head=Rz(P['chest']*.15*c(.08)+hy*P.get('headyaw',0))@Rx(P['lean']*.25+P.get('nod',1.)*.5*c(P['low']+.3,2))
    pose_common(rig,Q,Qp,chest,head)
    for side,o in(('L',.5),('R',0.)):
        l=P['armlag']; f=P['armmean']+P['arm']*c(o+l); e=P['elbow']+P['elbowamp']*c(o+l+.07)
        arm(rig,Q,side,chest,f,P['abd'],e,twist=P.get('armin',0)*(1+c(o+l))/2,wrist=P.get('wrist',4)*c(o+l+.16),curl=P['curl']+4*c(o+l+.1),clav=3*c(o+l),pron=P['pron'])
    return Q,pos,over,info
S=1.167   # Modellmass -> Spielmass (Augenhoehe 1,68 m)
WALK=dict(retract=.75,v=2.3/S,T=.74,duty=.545,front=.46,dir=0,hipyaw=0,yaw=8,tilt=5,list=4.5,sway=.017,drop=.033,bob=.014,low=.03,lift=.03,width=.072,toeout=6,
 pitch=[(0,21),(.07,3),(.11,0),(.27,0),(.37,-14),(.47,-38),(.545,-60),(.62,-64),(.72,-40),(.82,-8),(.91,17),(.97,23)],
 toe=[(0,8),(.1,0),(.27,0),(.37,14),(.47,36),(.545,44),(.62,18),(.74,6),(.9,12)],
 chest=6.5,lean=6,armmean=2,arm=27,armlag=.03,elbow=32,elbowamp=15,abd=9,armin=9,curl=38,pron=22)
RUN=dict(WALK,retract=.35,v=3.5/S,T=.66,duty=.35,front=.45,yaw=9,tilt=9,list=5,sway=.010,drop=.05,bob=.026,low=.19,lift=.075,liftskew=.62,width=.052,toeout=5,surge=.004,
 pitch=[(0,9),(.05,0),(.13,0),(.22,-24),(.35,-62),(.45,-90),(.57,-84),(.72,-38),(.86,2),(.95,12)],
 toe=[(0,6),(.06,0),(.13,0),(.22,24),(.35,44),(.45,14),(.6,2),(.86,8)],
 chest=10,lean=12,nod=2,armmean=-4,arm=36,armlag=.02,elbow=82,elbowamp=14,abd=12,armin=16,curl=50,pron=12)
def gait(name):
    if name=='Gehen': return WALK
    if name=='Rennen': return RUN
    if name=='Rueckwaerts': return dict(WALK,rev=True,T=.72,lean=2.5,tilt=3,arm=17,elbow=26,elbowamp=8,chest=4.5)
    s=1 if name.endswith('links') else -1
    return dict(WALK,dir=90*s,hipyaw=52*s,T=.62,width=.075,yaw=6,arm=17,chest=4,elbow=30,elbowamp=9,sway=.012,headyaw=-.05,front=.48)
def idle(rig,t,T=8.):
    p=2*pi*t/T; Q={}
    br=np.sin(3*p); sh=np.sin(p)*.8+.2*np.sin(2*p+.6)     # Atmen alle 2,7 s, Gewicht wandert einmal
    pos=np.array([.017*sh,-.004+.004*np.sin(p+1),-.0035-.002*sh*sh+.0018*br]); Qp=Rz(1.8*np.sin(p+.5))@Rx(2.5)@Ry(-1.5*sh)
    over=0
    for side in 'LR':
        s=1 if side=='L' else -1; a=rig.h['DEF-foot.'+side]; ref=np.array([s*.105,a[1]+(-.022 if s>0 else .022),0]); fy=s*9
        ank,Qf=foot(rig,side,ref,0,fy); th,shn,ov,_,_=leg(rig,side,Qp,pos,ank,Rz(fy*1.1)@np.array([0,-1.,0])); over=max(over,ov)
        Q['DEF-thigh.'+side],Q['DEF-shin.'+side],Q['DEF-foot.'+side],Q['DEF-toe.'+side]=th,shn,Qf,Qf
    chest=Rz(-1.2*np.sin(p+.2))@Rx(3-1.3*br)@Ry(1.3*sh)
    look=curve([(0,0),(.12,0),(.24,13),(.4,12),(.52,0),(.62,-3),(.74,-11),(.86,-9)],t/T)
    head=Rz(look)@Rx(1.5+.5*np.sin(2*p+1)-.4*br)@Ry(.6*sh-.06*look)
    pose_common(rig,Q,Qp,chest,head)
    for side,l in(('L',0),('R',.7)):
        arm(rig,Q,side,chest@Rx(.5*br),3+1.3*np.sin(p+l),8.5+.5*br,15+1.8*np.sin(p+l+.6)+.8*br,twist=6,wrist=2*np.sin(p+l+1),curl=32+2*np.sin(p+l),clav=0,pron=14)
    return Q,pos,over,{}
