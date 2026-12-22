// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XenoAtom.Interop.Tests;

/// <summary>
/// The documentation of the bindings is converted from the AsciiDoc of the Vulkan specification: no markup must be left.
/// </summary>
[TestClass]
public class VulkanDocumentationTests
{
    private static readonly Lazy<List<(string Member, string Text)>> Descriptions = new(() => LoadTexts(element => element.Name.LocalName is not ("c" or "code")));

    private static readonly Lazy<List<(string Member, string Text)>> Codes = new(() => LoadTexts(element => element.Name.LocalName is "c" or "code"));

    [TestMethod]
    [DataRow("reference", @"<<|>>")]
    [DataRow("directive", @"\b(ifdef|ifndef|ifeval|endif|include)::")]
    [DataRow("attribute", @"\{[\w-]+\}")]
    [DataRow("macro", @"\b([a-z]+name|[a-z]+link|[a-z]text|code|basetype|apiext|latexmath):\S")]
    [DataRow("normative macro", @"\b([Cc]an|[Cc]annot|[Mm]ay|[Mm]ust|[Oo]ptional|[Oo]ptionally|[Rr]equired|[Ss]hould):")]
    [DataRow("emphasis", @"(?<!\w)_[^\s_]([^_]*[^\s_])?_(?!\w)")]
    [DataRow("strong", @"(?<![\w)])\*[^\s*]([^*]*[^\s*])?\*(?!\w)|\*\*")]
    [DataRow("monospace", "`")]
    [DataRow("role", @"\[[\w.]+\]#")]
    [DataRow("subscript", @"~")]
    [DataRow("superscript", @"\^\S+\^")]
    [DataRow("passthrough", @"\+\+")]
    [DataRow("anchor", @"\[\[|\]\]")]
    [DataRow("block", @"(={4}|\*{4}|-{4}|\|={3})|\[(NOTE|source|options|latexmath)\b")]
    [DataRow("comment", @"(^|\s)//")]
    [DataRow("private marker", @"[\uE000-\uE002]")]
    public void Descriptions_DoNotContainAsciiDoc(string kind, string pattern) => AssertNoMatch(Descriptions.Value, kind, pattern);

    [TestMethod]
    [DataRow("reference", @"<<\w")]
    [DataRow("directive", @"\b(ifdef|ifndef|ifeval|endif|include)::")]
    [DataRow("macro", @"\b([a-z]+name|[a-z]+link|[a-z]text|code|basetype|apiext|latexmath):\S")]
    [DataRow("monospace", "`")]
    [DataRow("private marker", @"[\uE000-\uE002]")]
    public void Codes_DoNotContainAsciiDoc(string kind, string pattern) => AssertNoMatch(Codes.Value, kind, pattern);

    [TestMethod]
    // The text is the one of the generated version: the specification has another one without Vulkan 1.1 or for Vulkan SC
    [DataRow("F:XenoAtom.Interop.vulkan.VkApplicationInfo.apiVersion", "Must be the highest version of Vulkan that the application is designed to use")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkSwapchainCreateInfoKHR.oldSwapchain", "VK_NULL_HANDLE, or the existing non-retired swapchain")]
    // An attribute, an equation and the list of an included file
    [DataRow("F:XenoAtom.Interop.vulkan.VkSamplerYcbcrModelConversion.VK_SAMPLER_YCBCR_MODEL_CONVERSION_YCBCR_709", "from Y′CBCR to R′G′B′ defined in BT.709")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkCompareOp.VK_COMPARE_OP_LESS", "Specifies that the comparison evaluates reference < test.")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkPipelineStageFlags2.VK_PIPELINE_STAGE_2_ALL_TRANSFER_BIT", "Equivalent to specifying all of:VK_PIPELINE_STAGE_2_COPY_BIT")]
    // The members described by a part of a chapter shared with another structure, whose name can be an attribute
    [DataRow("F:XenoAtom.Interop.vulkan.VkPhysicalDeviceVulkan12Features.scalarBlockLayout", "supports the layout of resource blocks in shaders using scalar alignment")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkPhysicalDeviceVulkan11Properties.subgroupSupportedStages", "subgroupSupportedStages will have the VK_SHADER_STAGE_COMPUTE_BIT bit set")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkSurfaceCapabilities2EXT.minImageCount", "The minimum number of images the specified device supports")]
    // An item describing several members, or with a comma after the name of its member
    [DataRow("F:XenoAtom.Interop.vulkan.VkViewport.width", "width and height are the viewport's width and height, respectively.")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkViewport.height", "width and height are the viewport's width and height, respectively.")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkFramebufferCreateInfo.width", "width, height and layers define the dimensions of the framebuffer.")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkFramebufferCreateInfo.height", "width, height and layers define the dimensions of the framebuffer.")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkFramebufferCreateInfo.layers", "width, height and layers define the dimensions of the framebuffer.")]
    [DataRow("F:XenoAtom.Interop.vulkan.VkDispatchParametersARM.workGroupBatchSize", "workGroupBatchSize, if it is not 0, is the number of workgroups in each batch")]
    // The specification has another page with a placeholder text in its build_tests folder
    [DataRow("F:XenoAtom.Interop.vulkan.VkBufferImageCopy2.bufferOffset", "The offset in bytes from the start of the buffer object")]
    public void Description_IsConverted(string member, string expected)
    {
        var element = LoadMembers().Single(x => x.Attribute("name")!.Value == member);
        var text = string.Concat(element.Element("summary")!.DescendantNodes().Select(x => x switch
        {
            XText value => value.Value,
            XElement { Name.LocalName: "see" } see => see.Attribute("cref")!.Value.Split(':', '.').Last(),
            _ => ""
        }));
        Assert.Contains(expected, text);
    }

    private static void AssertNoMatch(List<(string Member, string Text)> texts, string kind, string pattern)
    {
        Assert.IsGreaterThan(1000, texts.Count);
        var regex = new Regex(pattern, RegexOptions.CultureInvariant);
        var matches = texts.Where(x => regex.IsMatch(x.Text)).Select(x => $"{x.Member}: {x.Text.Trim()}").ToList();
        Assert.IsEmpty(matches, $"{matches.Count} descriptions with a {kind}, e.g.\n{string.Join('\n', matches.Take(5))}");
    }

    private static List<(string Member, string Text)> LoadTexts(Func<XElement, bool> isIncluded)
        => LoadMembers()
            .SelectMany(member => member.DescendantNodes().OfType<XText>().Where(x => isIncluded(x.Parent!)).Select(x => (member.Attribute("name")!.Value, x.Value)))
            .ToList();

    // The documentation file is next to the assembly
    private static IEnumerable<XElement> LoadMembers()
        => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "XenoAtom.Interop.vulkan.xml"), LoadOptions.PreserveWhitespace).Descendants("member");
}
