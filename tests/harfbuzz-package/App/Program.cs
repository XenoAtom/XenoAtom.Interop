using System.Diagnostics;

// The argument is the library that HarfBuzz must come from: none for the executable itself
var (version, glyphs) = Text.Shaper.Shape(Path.Combine(AppContext.BaseDirectory, "font.ttf"), "AVoffice");
var libraries = string.Join(' ', Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Select(x => x.ModuleName)
    .Where(x => x.Contains("harfbuzz", StringComparison.OrdinalIgnoreCase) && x != "XenoAtom.Interop.harfbuzz.dll"));
Console.WriteLine($"HarfBuzz {version} from '{libraries}': {glyphs}");

var isExpected = version == XenoAtom.Interop.harfbuzz.HB_VERSION_STRING
    && glyphs == "4+599 6+580 15+605 25+946 9+480 11+564"
    // macOS only lists the executable
    && (OperatingSystem.IsMacOS() || string.Equals(libraries, string.Concat(args), StringComparison.OrdinalIgnoreCase));
return isExpected ? 0 : 1;
