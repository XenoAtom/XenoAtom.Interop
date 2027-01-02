"""Makes the fonts of the tests. It requires fontTools 4.69.1 (pip install fonttools).

Usage: python make_fonts.py <folder with the original Noto fonts>

The original fonts come from https://github.com/google/fonts: NotoSans[wdth,wght].ttf and NotoSansArabic[wdth,wght].ttf
"""
import io
import os
import sys

from fontTools import subset
from fontTools.colorLib.builder import buildCOLR, buildCPAL
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.t2CharStringPen import T2CharStringPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont, newTable
from fontTools.ttLib.tables import otTables as ot
from fontTools.ttLib.tables.TupleVariation import TupleVariation
from fontTools.varLib import instancer

OUTPUT = os.path.dirname(os.path.abspath(__file__))


def save(font, name):
    # The same file for the same input
    font["head"].created = font["head"].modified = 3800000000
    font.recalcTimestamp = False
    path = os.path.join(OUTPUT, name)
    font.save(path)
    print(name, os.path.getsize(path), "bytes")


def make_subset(source, name, text, limits):
    font = TTFont(source)
    instancer.instantiateVariableFont(font, limits, inplace=True)

    # The subsetter needs the glyphs without variations, which the instancer removes from the table in memory
    stream = io.BytesIO()
    font.save(stream)
    stream.seek(0)
    font = TTFont(stream)

    options = subset.Options()
    options.layout_features = ["*"]
    options.hinting = False
    options.glyph_names = True
    options.notdef_outline = True
    options.name_IDs = [0, 1, 2, 3, 4, 5, 6, 13, 14]
    options.name_languages = [0x409]
    options.drop_tables += ["DSIG"]
    subsetter = subset.Subsetter(options)
    subsetter.populate(text=text)
    subsetter.subset(font)
    save(font, name)


def rectangle(pen, x0, y0, x1, y1):
    pen.moveTo((x0, y0))
    pen.lineTo((x1, y0))
    pen.lineTo((x1, y1))
    pen.lineTo((x0, y1))
    pen.closePath()


def curve(pen):
    pen.moveTo((0, 0))
    pen.qCurveTo((250, 500), (500, 0))
    pen.closePath()


def make_test_font():
    """A font with round numbers: an axis, ligature, kerning and all the kinds of paint."""
    glyphs = [".notdef", "A", "B", "C", "D", "E", "F", "G", "A_B"]
    fb = FontBuilder(1000, isTTF=True)
    fb.setupGlyphOrder(glyphs)
    fb.setupCharacterMap({ord(name): name for name in "ABCDEFG"})

    outlines = {}
    for name in glyphs:
        pen = TTGlyphPen(None)
        if name == "A":
            rectangle(pen, 100, 0, 500, 400)
        elif name == "B":
            curve(pen)
        elif name == "A_B":
            rectangle(pen, 0, 0, 1000, 100)
        outlines[name] = pen.glyph()
    fb.setupGlyf(outlines)
    fb.setupHorizontalMetrics({name: ({"A": 600, "B": 500, "A_B": 1100}.get(name, 700), 100 if name == "A" else 0) for name in glyphs})
    fb.setupHorizontalHeader(ascent=800, descent=-200)
    fb.setupNameTable({"familyName": "XenoAtom Test", "styleName": "Regular", "copyright": "Ünïcode \U0001F600"})
    fb.setupOS2(sTypoAscender=800, sTypoDescender=-200, sTypoLineGap=100, sxHeight=450, sCapHeight=700, usWinAscent=800, usWinDescent=200)
    fb.setupPost(underlinePosition=-75, underlineThickness=50)

    # The right side of A moves by 200 at 900, and by -100 at 100. Its advance follows (the phantom points).
    fb.setupFvar([("wght", 100, 400, 900, "Weight")], [{"location": {"wght": 900}, "stylename": "Black"}])
    def move_right_side(x):
        return [(0, 0), (x, 0), (x, 0), (0, 0), (0, 0), (x, 0), (0, 0), (0, 0)]
    fb.setupGvar({"A": [
        TupleVariation({"wght": (0, 1, 1)}, move_right_side(200)),
        TupleVariation({"wght": (-1, -1, 0)}, move_right_side(-100)),
    ]})

    addOpenTypeFeaturesFromString(fb.font, """
        languagesystem DFLT dflt;
        languagesystem latn dflt;
        languagesystem latn FRA;
        feature liga { sub A B by A_B; } liga;
        feature ss01 { featureNames { name "Alternate"; }; sub A by B; } ss01;
        feature kern { pos B A -50; } kern;
    """)

    solid = lambda index, alpha=1.0: {"Format": ot.PaintFormat.PaintSolid, "PaletteIndex": index, "Alpha": alpha}
    glyph = lambda name, paint: {"Format": ot.PaintFormat.PaintGlyph, "Glyph": name, "Paint": paint}
    line = lambda extend, *stops: {"Extend": extend, "ColorStop": [{"StopOffset": o, "PaletteIndex": i, "Alpha": a} for o, i, a in stops]}
    fb.font["COLR"] = buildCOLR({
        # Layers, a transform and the foreground color
        "C": {"Format": ot.PaintFormat.PaintColrLayers, "Layers": [
            glyph("A", solid(0)),
            {"Format": ot.PaintFormat.PaintTranslate, "dx": 100, "dy": 50, "Paint": glyph("B", solid(0xFFFF, 0.5))},
        ]},
        # The three gradients
        "D": {"Format": ot.PaintFormat.PaintColrLayers, "Layers": [
            glyph("A", {"Format": ot.PaintFormat.PaintLinearGradient, "ColorLine": line("pad", (0.0, 0, 1.0), (1.0, 1, 1.0)),
                        "x0": 0, "y0": 10, "x1": 100, "y1": 20, "x2": 30, "y2": 200}),
            glyph("A", {"Format": ot.PaintFormat.PaintRadialGradient, "ColorLine": line("repeat", (0.25, 1, 1.0), (0.75, 0, 0.5)),
                        "x0": 1, "y0": 2, "r0": 3, "x1": 4, "y1": 5, "r1": 6}),
            glyph("A", {"Format": ot.PaintFormat.PaintSweepGradient, "ColorLine": line("reflect", (0.0, 0, 1.0), (0.5, 1, 1.0), (1.0, 0, 1.0)),
                        "centerX": 7, "centerY": 8, "startAngle": 0, "endAngle": 90}),
        ]},
        # A composition
        "E": {"Format": ot.PaintFormat.PaintComposite, "CompositeMode": "src_in",
              "SourcePaint": glyph("A", solid(0)), "BackdropPaint": glyph("B", solid(1))},
        # Version 0
        "F": [("A", 0), ("B", 1)],
    }, clipBoxes={"C": (0, 0, 650, 600)}, glyphMap=fb.font.getReverseGlyphMap())
    fb.font["CPAL"] = buildCPAL([
        [(1.0, 0.0, 0.0, 1.0), (0.0, 0.0, 1.0, 1.0)],
        [(0.0, 1.0, 0.0, 1.0), (0.2, 0.4, 0.6, 0.8)],
    ])

    # An image
    svg = newTable("SVG ")
    index = glyphs.index("G")
    svg.docList = [(f'<svg xmlns="http://www.w3.org/2000/svg"><g id="glyph{index}"/></svg>', index, index)]
    fb.font["SVG "] = svg
    save(fb.font, "XenoAtomTest.ttf")


def make_cff_font():
    """A font with a cubic curve."""
    fb = FontBuilder(1000, isTTF=False)
    fb.setupGlyphOrder([".notdef", "A"])
    fb.setupCharacterMap({ord("A"): "A"})
    outlines = {}
    for name in [".notdef", "A"]:
        pen = T2CharStringPen(600, None)
        if name == "A":
            pen.moveTo((0, 0))
            pen.curveTo((0, 300), (200, 500), (500, 500))
            pen.lineTo((500, 0))
            pen.closePath()
        outlines[name] = pen.getCharString()
    fb.setupCFF("XenoAtomTestCff", {"FullName": "XenoAtom Test Cff"}, outlines, {})
    fb.setupHorizontalMetrics({name: (600, 0) for name in outlines})
    fb.setupHorizontalHeader(ascent=800, descent=-200)
    fb.setupNameTable({"familyName": "XenoAtom Test Cff", "styleName": "Regular"})
    fb.setupOS2()
    fb.setupPost()
    save(fb.font, "XenoAtomTestCff.otf")


def make_cursive_cycle_font():
    """A font that ties A to B, B to C, and C to A again, because its two rules skip other glyphs. The mark D stands on C."""
    glyphs = [".notdef", "A", "B", "C", "D"]
    fb = FontBuilder(1000, isTTF=True)
    fb.setupGlyphOrder(glyphs)
    fb.setupCharacterMap({ord(name): name for name in glyphs[1:]})
    outlines = {}
    for name in glyphs:
        pen = TTGlyphPen(None)
        rectangle(pen, 0, 0, 500, 500)
        outlines[name] = pen.glyph()
    fb.setupGlyf(outlines)
    fb.setupHorizontalMetrics({name: (600, 0) for name in glyphs})
    fb.setupHorizontalHeader(ascent=800, descent=-200)
    fb.setupNameTable({"familyName": "XenoAtom Test Cursive Cycle", "styleName": "Regular"})
    fb.setupOS2()
    fb.setupPost()
    addOpenTypeFeaturesFromString(fb.font, """
        markClass D <anchor 100 50> @top;
        table GDEF { GlyphClassDef [A C], , [B D], ; } GDEF;
        feature mark {
            lookup all {
                lookupflag RightToLeft;
                pos cursive [A B C] <anchor 100 50> <anchor 100 50>;
            } all;
            lookup bases {
                lookupflag IgnoreMarks;
                pos cursive [A C] <anchor 100 50> <anchor 100 50>;
            } bases;
            lookup marks {
                lookupflag 0;
                pos base C <anchor 100 50> mark @top;
            } marks;
        } mark;
    """)
    save(fb.font, "XenoAtomTestCursiveCycle.ttf")


if __name__ == "__main__":
    folder = sys.argv[1]
    make_subset(os.path.join(folder, "NotoSans[wdth,wght].ttf"), "NotoSans-Latin.ttf", "AVoffice Tèst, World!", {"wdth": 100})
    make_subset(os.path.join(folder, "NotoSansArabic[wdth,wght].ttf"), "NotoSansArabic.ttf", "السلام عليكم، مُحَمَّد", {"wdth": 100, "wght": 400})
    make_test_font()
    make_cff_font()
    make_cursive_cycle_font()
