// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;
using System.Runtime.InteropServices;

namespace XenoAtom.Interop.Tests;

using static XenoAtom.Interop.vulkan;

/// <summary>
/// Tests of the search of the Vulkan loader on macOS.
/// </summary>
[TestClass]
public class VulkanLoaderTests
{
    private const string LoaderName = "libvulkan.1.dylib";

    /// <summary>
    /// The list has the paths of macOS, but it doesn't need macOS.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow(null, null)]
    [DataRow("", null)]
    [DataRow("VulkanSDK/macOS", null)]
    [DataRow("./VulkanSDK/macOS", null)]
    [DataRow("/VulkanSDK/macOS", "/VulkanSDK/macOS/lib/")]
    public void Paths_AreInOrder(string? sdkFolder, string? expectedSdkFolder)
    {
        string[] expected =
        [
            .. Loaders("/App/runtimes/osx/native/"),
            .. Loaders("/App/"),
            .. expectedSdkFolder == null ? Array.Empty<string>() : Loaders(expectedSdkFolder),
            "/App/runtimes/osx/native/libMoltenVK.dylib",
            "/App/libMoltenVK.dylib",
            .. Loaders(""),
            .. Loaders("/usr/local/lib/"),
            .. Loaders("/opt/homebrew/lib/")
        ];

        var paths = Invoke<IEnumerable<string>>("GetLibraryPathsMacOS", (string[])["/App/runtimes/osx/native", "/App/"], sdkFolder);

        Assert.AreEqual(string.Join('\n', expected), string.Join('\n', paths));

        static string[] Loaders(string folder) => [$"{folder}{LoaderName}", $"{folder}libvulkan.dylib"];
    }

    [TestMethod]
    public void ApplicationFolders_AreAbsolute()
    {
        var folders = Invoke<string[]>("GetApplicationFolders");

        Assert.Contains(AppContext.BaseDirectory, folders);
        foreach (var folder in folders)
        {
            Assert.IsTrue(Path.IsPathFullyQualified(folder), folder);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public unsafe void LoaderOfTheSdk_IsUsed()
    {
        var sdkFolder = Environment.GetEnvironmentVariable("VULKAN_SDK");
        if (!Path.IsPathFullyQualified(sdkFolder ?? ""))
        {
            Assert.Inconclusive("The environment variable VULKAN_SDK is not set to the folder of a Vulkan SDK.");
        }

        var library = NativeLibrary.Load(Path.Combine(sdkFolder!, "lib", LoaderName));
        try
        {
            // The loader returns the address of its own function: another loader has another address
            var function = vkGetGlobalProcAddr<PFN_vkEnumerateInstanceVersion>();
            Assert.AreEqual(NativeLibrary.GetExport(library, "vkEnumerateInstanceVersion"), (nint)function.Value);
            Console.WriteLine($"Vulkan loader {new VkVersion(VulkanTestHelper.QueryLoaderApiVersion())} of {sdkFolder}");
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    // The search is not public
    private static T Invoke<T>(string name, params object?[] arguments)
        => (T)typeof(vulkan).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, arguments)!;
}
