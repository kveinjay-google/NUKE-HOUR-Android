"""Real atlas regression: preserve hidden overlays and four original scroll rows."""
import re, unittest
from pathlib import Path
from PIL import Image
ROOT = Path(__file__).resolve().parents[2]

class LegacyChromeCoordinatesTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.text = (ROOT/'mods/ra2/chrome.yaml').read_text()
        cls.image = Image.open(ROOT/'mods/ra2/uibits/chrome.png').convert('RGBA')
    def block(self, name):
        return re.search(r'^'+re.escape(name)+r':\n((?:[\t ].*\n|\n)*)', self.text, re.M)[1]
    def test_intentionally_hidden_overlays_use_real_transparent_pixels(self):
        count=0
        for name in ('production-icons-allies','production-icons-soviets','order-icons'):
            for key,x,y,w,h in re.findall(r'\t\t([\w-]+): (\d+), (\d+), (19), (19)',self.block(name)):
                if name == 'order-icons' and key.split('-')[0] not in ('sell','repair','beacon','power'): continue
                x,y,w,h=map(int,(x,y,w,h)); count+=1
                self.assertLessEqual(x+w,self.image.width,name)
                self.assertLessEqual(y+h,self.image.height,name)
                self.assertEqual((0,0),self.image.crop((x,y,x+w,y+h)).getchannel('A').getextrema(),name)
        self.assertEqual(48,count)
    def test_empty_allied_button_backgrounds_are_inside_transparent_atlas(self):
        for suffix in ('','-hover','-pressed','-highlighted','-highlighted-hover','-highlighted-pressed','-highlighted-disabled','-disabled'):
            values=list(map(int,re.search(r'PanelRegion: ([\d, ]+)',self.block('sidebar-button-allies'+suffix))[1].split(',')))
            x,y,l,t,w,h,r,b=values
            self.assertEqual((0,0,30,32,0,0),(l,t,w,h,r,b))
            self.assertLessEqual(x+w,self.image.width)
            self.assertEqual((0,0),self.image.crop((x,y,x+w,y+h)).getchannel('A').getextrema())
    def test_soviet_scroll_states_use_the_four_real_rows(self):
        for direction,x in (('up',117),('down',40)):
            for suffix,y in (('',907),('-hover',934),('-pressed',961),('-highlighted',988),('-highlighted-hover',934),('-highlighted-pressed',961),('-highlighted-disabled',988),('-disabled',988)):
                stem='scroll'+direction+('-button' if suffix=='-highlighted-disabled' else '-buttons')+'-soviets'
                self.assertIn(f'PanelRegion: {x}, {y}, 0, 0, 77, 27, 0, 0',self.block(stem+suffix))
    def test_cancel_overlay_uses_bounded_transparent_pixels(self):
        block=self.block('production-cancel-original-soviets')
        for name in ('left', 'body', 'right'):
            match = re.search(r'\t\t' + name + r': (\d+), (\d+), (\d+), (\d+)', block)
            self.assertIsNotNone(match, name)
            x, y, w, h = map(int, match.groups())
            self.assertGreater(w, 0)
            self.assertEqual(h, 27)
            self.assertLessEqual(x + w, self.image.width)
            self.assertLessEqual(y + h, self.image.height)
            self.assertEqual((0, 0), self.image.crop((x, y, x+w, y+h)).getchannel('A').getextrema(), name)

if __name__=='__main__': unittest.main()
