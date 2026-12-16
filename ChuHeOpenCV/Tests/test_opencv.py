"""Offline checks against the paired Unity RGB snapshots and sensor metadata."""
import json
from pathlib import Path
import sys
import unittest
import cv2
import numpy as np

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"Clients"))
from planner import fits_slot, sweep_gap
from pilot import Pilot, STOP
from autopilot import integrated_packet
from perception import Camera, FLOOR, KING, PAD, WHITE
from dashboard import Dashboard


def sample(name):
    folder = ROOT/"Samples/OpenCV"
    packet = json.loads((folder/(name+".json")).read_text(encoding="utf-8"))
    rgb = cv2.imdecode(np.fromfile(folder/(name+"_rgb.png"),np.uint8),cv2.IMREAD_COLOR)
    return packet["sensors"], packet["estimate"], cv2.cvtColor(rgb,cv2.COLOR_BGR2RGB)


class OpenCVTests(unittest.TestCase):
    def test_red_and_digit(self):
        m,(x,z,h),rgb = sample("red")
        cam = Camera(m["cell_m"])
        self.assertTrue(cam.begin(m,rgb,complex(x,z),h))
        self.assertIn((56,PAD,True,6),list(cam.observe(np.zeros(90,np.uint8))))

    def test_lit_last_beacon(self):
        m,(x,z,h),rgb = sample("last")
        cam = Camera(m["cell_m"])
        cam.begin(m,rgb,complex(x,z),h)
        kinds = np.zeros(90,np.uint8)
        kinds[34]=PAD
        self.assertIn((34,PAD,True,0),list(cam.observe(kinds)))

    def test_light_and_dark_keep_a_separate_red_digit(self):
        # Actual paired Unity images from the same fixed calibration position.
        folder=ROOT/"Samples"
        m=json.loads((folder/"Still/light.json").read_text(encoding="utf-8-sig"))
        cam=Camera(.25)
        for name,lit in (("UnityFourLED",True),("UnityOff",False)):
            img=cv2.imdecode(np.fromfile(folder/(name+".png"),np.uint8),cv2.IMREAD_COLOR)
            cam.begin(m,cv2.cvtColor(img,cv2.COLOR_BGR2RGB),cam.nodes[31]-.37j,0)
            found=[o for o in cam.observe(np.zeros(90,np.uint8)) if o[0]==31]
            self.assertEqual(found[0][:3],(31,PAD,lit))

    def test_no_hidden_data_and_display(self):
        m,(x,z,h),rgb = sample("red")
        for name in ("tof_m","gyro_dps","yaw_deg"):
            m.pop(name,None)
        p=Pilot()
        p.localized=True
        p.pose=complex(x,z)
        p.trail=[p.pose]
        p.step(m,rgb)
        self.assertEqual(p.red,56)
        self.assertEqual(p.next_digit,-1)
        m["time_s"]+=.04
        p.step(m,rgb)
        self.assertEqual(p.next_digit,6)
        self.assertEqual(Dashboard().draw(p,m,rgb).shape,(750,1176,3))
        self.assertEqual(p.step(m,np.zeros_like(rgb)),STOP)

    def test_competition_frame(self):
        m,(x,z,_),rgb = sample("red")
        p=Pilot()
        p.localized=True
        p.pose=complex(x,z)
        p.trail=[p.pose]
        for seq in (1,2):
            cmd=p.step(m,rgb)
            data=json.loads(integrated_packet(p,seq,cmd))
            self.assertEqual(data["frame"],seq)
            self.assertEqual(data["drive"],list(cmd))
            self.assertEqual((data["red"],data["digit"],data["nextDigit"]),(56,6,6 if seq==2 else -1))
            self.assertEqual(data["cells"],p.kind.tolist())
            self.assertEqual(len(data["ids"]),90)
            self.assertNotIn("sequence",data)
            self.assertNotIn("stones",data)
            m["time_s"]+=.04

    def test_swept_body(self):
        self.assertFalse(fits_slot(.25,.01,.01))
        self.assertFalse(fits_slot(.25+.25j))
        self.assertTrue(fits_slot(.25+.25j,.04,.05))
        self.assertTrue(fits_slot(.5+.25j))
        self.assertAlmostEqual(sweep_gap(-.6,.6,.25j),.151)
        self.assertEqual(sweep_gap(0j,0j,0j),0)
        p=Pilot()
        p.kind[:]=FLOOR
        q=p.cam.nodes
        self.assertTrue(p.nav.clear(q[30],q[40],30,40))
        p.kind[[31,39]]=WHITE
        self.assertFalse(p.nav.clear(q[30],q[40],30,40))
        self.assertFalse(p.nav.clear(q[40],q[30],40,30))
        self.assertGreater(p.nav.search(30)[40],abs(q[30]-q[40]))
        p.kind[[31,39]]=FLOOR
        p.kind[[48,32]]=WHITE
        self.assertTrue(p.nav.clear(q[30],q[50],30,50))

    def test_palace_observation(self):
        p=Pilot()
        p.kind[:]=FLOOR
        p.kind[[4,85]]=0
        p.stage="Push"
        p.pose=p.cam.nodes[13]
        p.nav.plan(13)
        self.assertEqual((p.nav.goal,p.nav.action,p.king),(4,"scan",None))

    def test_avoid_unknown_and_white(self):
        p=Pilot()
        p.kind[[10,12]]=FLOOR
        self.assertNotIn(12,p.nav.search(10))
        p.kind[11]=WHITE
        self.assertFalse(p.nav.clear(p.cam.nodes[10],p.cam.nodes[12],10,12))
        p.kind[11]=FLOOR
        self.assertIn(12,p.nav.search(10))
        p.kind[11]=PAD
        p.stage="Collect"
        self.assertNotIn(12,p.nav.search(10))

    def test_hidden_first_lamp(self):
        p=Pilot()
        p.kind[:]=FLOOR
        p.cam.yaw=0.
        p.kind[0]=0
        p.kind[[1,9]]=WHITE
        p.kind[22]=PAD
        p.pads.add(22)
        p.visited.add(22)
        p.pose=p.cam.nodes[13]
        self.assertFalse(p.nav.clear(p.pose,p.cam.nodes[31],13,31))
        p.nav.plan(13)
        self.assertTrue(p.nav.exhausted)
        p.cam.observe=lambda kinds: ()
        p.recognize({"ir":[0.]*8})
        p.nav.plan(13)
        self.assertEqual((p.stage,p.nav.goal,p.red,p.kind[0]),("Collect",22,None,0))

    def test_missing_image_resets_partial_read(self):
        m,(x,z,h),rgb = sample("red")
        p=Pilot()
        p.localized=True
        p.pose=complex(x,z)
        p.trail=[p.pose]
        for image in (rgb,None,rgb):
            cmd=p.step(m,image)
            if image is None:
                self.assertEqual(cmd,STOP)
                self.assertFalse(p.visible)
            self.assertEqual(p.next_digit,-1)
            m["time_s"]+=.04
        p.step(m,rgb)
        self.assertEqual(p.next_digit,6)

    def test_repeat_requires_leaving(self):
        p=Pilot()
        p.pan_control=p.localized=True
        p.pose=p.cam.nodes[28]
        p.trail=[p.pose]
        p.pads.add(28)
        p.red=28
        p.stage="Collect"
        m=dict(enc=[0]*4)
        p.motion(m)
        p.red=28
        p.motion(m)
        self.assertEqual(p.accepted,1)
        p.pose+=.16j
        p.motion(m)
        p.pose-=.16j
        p.next_digit=0
        p.motion(m)
        self.assertEqual((p.accepted,p.stage),(2,"Push"))


if __name__=="__main__":
    unittest.main()

