# Fonts of the tests

| File | Content | License |
|------|---------|---------|
| `NotoSans-Latin.ttf` | [Noto Sans](https://github.com/google/fonts/tree/main/ofl/notosans) with the Latin letters of the tests and its weight axis | [OFL 1.1](OFL.txt) |
| `NotoSansArabic.ttf` | [Noto Sans Arabic](https://github.com/google/fonts/tree/main/ofl/notosansarabic) with the Arabic letters of the tests | [OFL 1.1](OFL.txt) |
| `XenoAtomTest.ttf` | Shapes with round numbers: a weight axis, a ligature, kerning, palettes and all the kinds of paint | [BSD-2-Clause](../../../../license.txt) |
| `XenoAtomTestCff.otf` | A cubic curve | [BSD-2-Clause](../../../../license.txt) |
| `XenoAtomTestCursiveCycle.ttf` | Glyphs that are tied in a circle, where HarfBuzz 15.0 never ends | [BSD-2-Clause](../../../../license.txt) |

[make_fonts.py](make_fonts.py) makes them all, and gives the same files for the same version of fontTools.

The expected values of the tests come from HarfBuzz used without .NET: the tool `hb-shape` (`hb-shape --no-glyph-names NotoSans-Latin.ttf "AVoffice"`), and a C program that prints the calls of the draw and paint functions.
