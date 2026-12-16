"""Controller regressions using measured frames, never the referee map."""
import sys,unittest,json
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from test_opencv import sample,Camera,Pilot,FLOOR,PAD,integrated_packet
class NavigationFixes(unittest.TestCase):
    def test_projected_window_offset(self):
        for name,node,expected in [('red',56,6),('last',34,0)]:
            m,(x,z,h),rgb=sample(name)
            cam=Camera(.25)
            for i in range(-5,6):
                for j in range(-5,6):
                    cam.begin(m,rgb,complex(x,z)+complex(i,j)*.0005,h)
                    self.assertEqual(cam.digit(cam.nodes[node]),expected,(name,i,j))

    def test_no_endless_scan(self):
        p=Pilot()
        p.pan_control=p.localized=True
        p.kind[:]=FLOOR
        p.pose=p.cam.nodes[59]
        p.cam.yaw=90
        p.kind[60]=0
        p.nav.move(.04)
        for _ in range(12):
            v,_=p.nav.move(.04)
            if abs(v)>0:break
        self.assertGreater(abs(v),0)
        self.assertIn((59,60),p.nav.retry)
        self.assertEqual(p.kind[60],0)
        self.assertNotIn(p.cam.nodes[60],p.nav.path)

    def test_encoder_heading_with_pan(self):
        p=Pilot()
        p.pan_control=True
        p.motion(dict(enc=[0]*4))
        p.motion(dict(enc=[100,-100,100,-100]))
        self.assertAlmostEqual(p.heading,100*360*.03/1024/.143,places=6)

    def test_depart_requires_safe_inspection_cell(self):
        p=Pilot()
        p.kind[:]=FLOOR
        p.stage,p.pan_control="Collect",True
        p.kind[30]=p.kind[33]=PAD
        p.pose=p.cam.nodes[30]-.055
        p.under=p.nav.goal=30
        p.nav.path=[p.cam.nodes[30]]
        p.nav.action="acquire"
        p.expected,p.ids[33]=2,2
        p.kind[31]=0
        p.nav.depart()
        self.assertEqual(p.nav.goal,30)  # unknown blocks the shortcut
        p.kind[31]=FLOOR
        p.nav.depart()
        self.assertEqual((p.nav.goal,p.nav.after),(32,33))
        self.assertNotIn(p.cam.nodes[33],p.nav.path)

    def test_depart_checks_coasting_towards_pad_centre(self):
        p=Pilot()
        p.kind[:]=FLOOR
        p.kind[49],p.kind[50],p.kind[74]=2,PAD,PAD
        p.stage,p.pan_control,p.nav.policy="Collect",True,"v36"
        p.pose=.314+.134j
        p.under=p.nav.goal=50
        p.nav.path=[p.cam.nodes[50]]
        p.nav.action="acquire"
        p.expected,p.ids[74]=1,1
        self.assertTrue(p.nav.clear(p.pose,p.cam.nodes[75],50,75))
        self.assertFalse(p.nav.clear(p.cam.nodes[50],p.cam.nodes[75],50,75))
        p.nav.depart()
        self.assertNotEqual(p.nav.goal,75)

    def test_unreachable_pad_requires_observation(self):
        p=Pilot()
        p.localized=p.pan_control=True
        p.pose=p.cam.nodes[39]
        p.cam.yaw=-90
        p.kind[39],p.kind[42]=FLOOR,PAD
        p.pads.add(42)
        p.nav.plan(39)
        self.assertEqual(p.nav.action,"scan")
        self.assertIn(p.nav.goal,(30,38,40,48))
        self.assertFalse(p.nav.path)
        self.assertEqual(p.kind[40],0)

    def test_target_behind_unseen_corridor(self):
        for known in [True, False]:
            p = Pilot()
            p.nav.policy = "v36"
            p.pan_control, p.stage, p.expected = True, "Collect", 3
            p.cam.yaw, p.pose = 90, p.cam.nodes[39]
            p.kind[[39, 41]] = FLOOR
            p.kind[[38, 42]] = PAD
            p.pads = {38, 42}
            p.ids = {38: 1, 42: 3} if known else {38: 1}
            p.nav.plan(39)
            self.assertEqual((p.nav.goal, p.nav.path), (40, []))
            self.assertEqual(p.kind[40], 0)
            p.kind[40] = FLOOR
            p.nav.plan(39)
            self.assertEqual(p.nav.goal, 41)
            self.assertNotIn(p.cam.nodes[42], p.nav.path)

    def test_probe_stops_before_an_unknown_or_blocked_cell(self):
        for kind, goal in [(0, 40), (FLOOR, 41), (PAD, 41), (2, 40)]:
            p = Pilot()
            p.nav.policy, p.pan_control = "v36", True
            p.kind[[39, 40]] = FLOOR
            p.kind[41] = kind
            if kind == PAD:
                p.pads.add(41)
            p.pose = p.cam.nodes[39]+.12
            p.nav.goal, p.nav.peek = 40, 41
            p.nav.path = [p.cam.nodes[40]]
            p.nav.extend_view()
            self.assertEqual(p.nav.goal, goal)

    def test_single_dark_shortcut(self):
        for lit in (True,False):
            for used,two in [(False,False),(True,False),(False,True)]:
                p=Pilot()
                p.kind[:]=FLOOR
                p.stage,p.pan_control,p.nav.policy="Collect",True,"v36"
                p.pose,p.accepted,p.dark_used=p.cam.nodes[38],1,used
                p.pads={38,39,42}|({40} if two else set())
                p.kind[list(p.pads)]=PAD
                p.expected=p.ids[42]=3
                p.red=42 if lit else None
                p.nav.policy="no_transit"
                self.assertFalse(p.nav.transit(38,p.nav.search(38)))
                p.nav.policy="v36"
                allowed=p.nav.transit(38,p.nav.search(38))
                self.assertEqual(allowed,not used and not two)
                if allowed:
                    self.assertEqual(p.nav.goal,42 if lit else 41)
                p.stage="Push"
                self.assertTrue(p.nav.clear(p.pose,p.cam.nodes[42],38,42))
                p.stage,p.red="Explore",None
                p.visited=p.pads.copy()
                p.cam.yaw=0
                p.pads.add(60)
                p.kind[60]=PAD
                p.nav.plan(38)  # a visible unvisited plate confirms exploration
                self.assertTrue(p.nav.clear(p.pose,p.cam.nodes[42],38,42))

    def test_corner_requires_clear_approach_and_is_bounded(self):
        p=Pilot()
        p.pan_control=True
        p.nav.policy="junction"
        p.pose,p.cam.yaw=p.cam.nodes[19],-90
        p.kind[19]=PAD
        p.visited.add(19)
        p.kind[[1,9]]=FLOOR
        self.assertFalse(p.nav.observe_corner(19))
        p.kind[10]=FLOOR
        p.stage="Collect"
        self.assertFalse(p.nav.observe_corner(19))
        p.stage="Explore"
        self.assertTrue(p.nav.observe_corner(19))
        self.assertEqual((p.nav.goal,p.nav.path,p.kind[0]),(0,[],0))
        self.assertFalse(p.nav.observe_corner(19))

    def test_two_blind_exits_keep_observation_point(self):
        p=Pilot()
        p.nav.policy,p.pan_control="junction",True
        p.kind[[39,40,41]]=FLOOR
        p.nav.goal,p.nav.peek=40,41
        p.nav.path=[p.cam.nodes[40]]
        p.pose=p.cam.nodes[39]+.12
        p.nav.extend_view()
        self.assertEqual(p.nav.goal,40)
        p.kind[49]=FLOOR
        p.nav.extend_view()
        self.assertEqual(p.nav.goal,41)

    def test_dark_entry_edges(self):
        p=Pilot()
        p.localized=p.pan_control=True
        p.stage,p.pose="Collect",p.cam.nodes[38]
        p.pads={38,39}
        p.kind[[38,39]]=PAD
        p.trail=[p.pose]
        for _ in range(8):
            p.motion(dict(enc=[0]*4))
        self.assertTrue(p.dark_used)
        self.assertEqual(p.events.count("38=dark"),1)
        p.red,p.pose=39,p.cam.nodes[39]
        p.motion(dict(enc=[0]*4))
        self.assertFalse(p.dark_used)
        self.assertEqual(p.accepted,1)

    def test_display_confirmation(self):
        m,(x,z,_),rgb=sample('red')
        p=Pilot()
        p.localized=True
        p.pose=complex(x,z)
        p.trail=[p.pose]
        for i,delay in enumerate([0,.32,.04]):
            m['time_s']+=delay
            cmd=p.step(m,rgb)
            data=json.loads(integrated_packet(p,i,cmd,confirmed_only=True))
            self.assertEqual(data['digit'],6 if i==2 else -1)
if __name__=='__main__': unittest.main()
