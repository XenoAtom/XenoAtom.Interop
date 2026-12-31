// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Globalization;
using System.Threading.Tasks;

namespace XenoAtom.Interop.CodeGen;

public static partial class Program
{
    static async Task Main(string[] args)
    {
        // The generated files are the same on each computer, also on one that writes 9,8
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

        var genManager = new GeneratorManager(LibDescriptors);

        // The names of the libraries to generate: all of them, with the main readme, if there is no argument
        genManager.LibFilter.UnionWith(args);

        await genManager.Initialize();
        await genManager.Run();
    }
}