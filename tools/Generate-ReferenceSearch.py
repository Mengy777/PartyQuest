"""Generate camera candidates around the reference landmarks."""
import json, math
from pathlib import Path

# Scene centers and orbit radii, in Unity world coordinates.
CENTERS = [
(3.2,1.5,-2.5,3.7),(3.3,1.5,-3.5,2.8),(2.3,1.5,-.3,2.4),(.1,1.5,-5,2.5),
(-6.4,1.5,-5,3.5),(3,1.4,-13,6),(1.8,.8,-16.5,3.5),(12.5,1.5,-15.3,4.5),
(-8.4,.8,-11.8,4),(-9,1.5,-1.5,3.5),(-5,1.5,1.8,4.5),(-5,1.5,1.6,4),
(1.5,1.5,2.8,2.8),(2.7,1.3,1.7,1.6),(7.3,1.5,-2.5,2.6),
(4.5,1.5,1.1,2.3),(7.2,1.4,2.5,2.3),(.3,1.5,5.3,2.2),
(.4,1.6,2.4,3.5),(.3,3.2,2.4,3.3),(0,5,0,3.5),
(.3,4.7,-3.7,2.2),(-2,5,-1.5,3),(2.8,4.3,-3.5,1.8),
(7.4,4.5,-2.9,2.6),(5.5,4.5,2.8,3.2),(6.5,4.5,2.8,3.2),
(3,4.5,2.8,2.7),(2.6,4.4,1.9,1.8),(2.8,4.4,3,1.9),
(-7.5,4.5,2.1,4.4),(-1.9,4.7,2.1,3.4),(-7.5,4.3,2.1,2),
(-3.5,4.6,1.6,4),(-5,4.5,-4.5,3),(-4.3,4.3,-2.1,1.8),
(-6.5,4.5,-3.4,1.8),(-5.3,4.4,-4.8,2.2),(-5.5,4.5,-3.3,2.4)]
def vec(x,y,z): return dict(x=x,y=y,z=z)
def main():
    initial=json.loads(Path('tools/reference-views.json').read_text(encoding='utf8'))['views']
    candidates=[]
    for view,(x,y,z,r) in zip(initial,CENTERS):
        index=view['id']
        candidates.append(dict(view, candidate=0))
        eye_y=1.7 if index<=20 else 5.1
        for scale in (.78,1.22):
            for degree in range(0,360,30):
                a=math.radians(degree)
                eye=vec(x+r*scale*math.sin(a),eye_y,z+r*scale*math.cos(a))
                candidates.append(dict(id=index,candidate=1+int(scale>1)*12+degree//30,
                    eye=eye,target=vec(x,y,z),fov=70,roll=0,winter=view['winter']))
    p=Path('.cache/reference-review/search-poses.json')
    p.parent.mkdir(parents=True,exist_ok=True)
    p.write_text(json.dumps(dict(views=candidates)),encoding='utf8')
if __name__=='__main__': main()
