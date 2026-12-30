// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace XenoAtom.Interop.Tests;

/// <summary>
/// Compares the binding with the file sdl3_abi.txt, that the generator writes with a C compiler and the headers of SDL.
/// </summary>
[TestClass]
public unsafe class AbiTests
{
    private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Dictionary<string, List<string[]>> Lines = ReadLines();

    /// <summary>
    /// The types for the overloads that convert a text: they are not in C.
    /// </summary>
    private static readonly Type[] TextTypes = [typeof(ReadOnlySpan<char>), typeof(ReadOnlyMemoryUtf8), typeof(ReadOnlySpan<string>)];

    internal static IEnumerable<string> FunctionNames => Lines["function"].Select(x => x[0]);

    [TestMethod]
    public void Structures_HaveTheSizeOfC()
    {
        Check("struct", 100, (name, value) =>
        {
            var size = SizeOf(GetNestedType(name));
            var expected = int.Parse(value, CultureInfo.InvariantCulture);
            // On Windows x86, .NET can have more bytes at the end, because of the alignment of a number of 64 bits. SDL only gets these structures one by one.
            return size == expected || (!Environment.Is64BitProcess && size == (expected + 7) / 8 * 8) ? null : $"{size}";
        });
    }

    [TestMethod]
    public void Structures_HaveTheOffsetsOfC()
    {
        Check("field", 700, (name, value) =>
        {
            var path = name.Split('.');
            var type = GetNestedType(path[0]);
            var offset = 0;
            foreach (var fieldName in path.Skip(1))
            {
                // The binding can store a field with another type: a property has its name then
                var field = type.GetField(fieldName, AllInstance) ?? type.GetField($"_{fieldName}", AllInstance) ?? throw new MissingFieldException(type.Name, fieldName);
                offset += OffsetOf(field);
                type = field.FieldType;
            }
            return offset.ToString(CultureInfo.InvariantCulture) == value ? null : $"{offset}";
        });
    }

    [TestMethod]
    public void Structures_AreAllInC()
    {
        var names = Lines["struct"].Select(x => x[0]).ToHashSet();
        // A handle, an identifier and a callback have one value, and another test for their size
        var others = typeof(sdl3).GetNestedTypes()
            .Where(x => x is { IsValueType: true, IsEnum: false } && x.GetProperty("Handle") == null && x.GetProperty("Value") == null && !names.Contains(x.Name));
        Assert.AreEqual("", string.Join(' ', others.Select(x => x.Name)));
    }

    [TestMethod]
    public void EnumsAndIdentifiers_HaveTheSizeOfC()
        => Check("type", 100, (name, value) => SizeOf(GetNestedType(name)) is var size && size.ToString(CultureInfo.InvariantCulture) == value ? null : $"{size}");

    [TestMethod]
    public void Functions_HaveTheParametersOfC()
    {
        // The overloads without pointers have the same name
        var methods = typeof(sdl3).GetMethods(BindingFlags.Static | BindingFlags.Public)
            .Where(x => x.ReturnType != typeof(string) && !x.ReturnType.IsArray
                        && !x.GetParameters().Any(p => TextTypes.Contains(p.ParameterType) || p.ParameterType.IsByRef || IsSpan(p.ParameterType)))
            .ToLookup(x => x.Name.TrimEnd('_'));

        Check("function", 1100, (name, value) =>
        {
            var method = methods[name].Single();
            var types = method.GetParameters().Select(x => x.ParameterType).Prepend(method.ReturnType);
            var sizes = string.Join(' ', types.Select(x => x == typeof(void) ? 0 : SizeOf(x)));
            return sizes == value.Replace("p", IntPtr.Size.ToString(CultureInfo.InvariantCulture)) ? null : sizes;
        });

        static bool IsSpan(Type type) => type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Span<>) || type.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>));
    }

    [TestMethod]
    public void Constants_HaveTheValuesOfC()
    {
        var constants = typeof(sdl3).GetFields(BindingFlags.Static | BindingFlags.Public).Where(x => x.IsLiteral).ToDictionary(x => x.Name, x => x.GetRawConstantValue()!);
        var enumItems = typeof(sdl3).GetNestedTypes().Where(x => x.IsEnum).SelectMany(x => x.GetFields().Where(f => f.IsLiteral)).ToDictionary(x => x.Name, x => x.GetRawConstantValue()!);

        Check("value", 1500, (name, value) =>
        {
            var actual = constants[name];
            if (enumItems.Remove(name, out var enumItem) && !enumItem.Equals(actual))
            {
                return $"{actual} and {enumItem}";
            }
            constants.Remove(name);

            var isSame = actual is float number ? number == float.Parse(value, CultureInfo.InvariantCulture) : ToInt64(actual) == long.Parse(value, CultureInfo.InvariantCulture);
            return isSame ? null : $"{actual}";
        });

        Assert.AreEqual("", string.Join(' ', constants.Keys.Concat(enumItems.Keys)), "Not in C");
    }

    [TestMethod]
    public void Texts_HaveTheValuesOfC()
    {
        var texts = typeof(sdl3).GetProperties(BindingFlags.Static | BindingFlags.Public).ToDictionary(x => x.Name, x => (ReadOnlyMemoryUtf8)x.GetValue(null)!);

        Check("text", 500, (name, value) =>
        {
            texts.Remove(name, out var text);
            Assert.AreEqual(0, text.Buffer[text.Length], name);
            return text.ToString() == value ? null : $"{text}";
        });

        Assert.AreEqual("", string.Join(' ', texts.Keys), "Not in C");
    }

    [TestMethod]
    public void Macros_HaveTheResultsOfC()
    {
        Check("call", 25, (name, value) =>
        {
            var method = typeof(sdl3).GetMethod(name)!;
            var values = value.Split(' ');
            var items = GetNestedType(values[0]).GetFields().Where(x => x.IsLiteral).Select(x => x.GetValue(null)).ToArray();
            Assert.HasCount(items.Length, values[1..], name);

            for (var i = 0; i < items.Length; i++)
            {
                var actual = method.Invoke(null, [items[i]])!;
                var expected = long.Parse(values[i + 1], CultureInfo.InvariantCulture);
                if (actual is bool condition ? condition != (expected != 0) : ToInt64(actual) != expected)
                {
                    return $"{actual} for {items[i]} instead of {expected}";
                }
            }
            return null;
        });
    }

    /// <summary>
    /// Checks all lines of a kind.
    /// </summary>
    /// <param name="kind">The kind of the lines.</param>
    /// <param name="minimum">There are at least so many lines: a test without lines would check nothing.</param>
    /// <param name="check">Gets the name and the value of a line, and returns the value of the binding if it is another one.</param>
    private static void Check(string kind, int minimum, Func<string, string, string?> check)
    {
        var lines = Lines[kind];
        Assert.IsGreaterThanOrEqualTo(minimum, lines.Count);
        var differences = new List<string>();
        foreach (var line in lines)
        {
            if (check(line[0], line[1]) is { } actual)
            {
                differences.Add($"{line[0]}: {line[1]} in C, {actual} in C#");
            }
        }
        Assert.AreEqual("", string.Join('\n', differences));
    }

    private static Dictionary<string, List<string[]>> ReadLines()
    {
        // Of the systems with 32 bits, only Windows has a package
        var system = Environment.Is64BitProcess ? "64" : "x86";
        return File.ReadLines(Path.Combine(AppContext.BaseDirectory, "sdl3_abi.txt"))
            .Where(x => !x.StartsWith('#'))
            .Select(x => x.Split(' ', 4))
            .Where(x => x[0] == "all" || x[0] == system)
            .GroupBy(x => x[1], x => x[2..])
            .ToDictionary(x => x.Key, x => x.ToList());
    }

    private static Type GetNestedType(string name) => typeof(sdl3).GetNestedType(name) ?? throw new TypeLoadException(name);

    private static long ToInt64(object value)
    {
        if (value is Enum)
        {
            value = Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture);
        }
        return value is ulong number ? unchecked((long)number) : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static int SizeOf(Type type) => type.IsPointer ? sizeof(void*) : (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(type).Invoke(null, null)!;

    /// <summary>
    /// The offset in memory. Marshal.OffsetOf gives the one after marshalling, that the binding doesn't use.
    /// </summary>
    private static int OffsetOf(FieldInfo field)
    {
        // The code reads the address to check it, so it must exist
        var memory = stackalloc byte[SizeOf(field.DeclaringType!)];
        var method = new DynamicMethod("", typeof(nint), [typeof(nint)], typeof(AbiTests).Module, true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, field);
        il.Emit(OpCodes.Conv_I);
        il.Emit(OpCodes.Ret);
        return (int)(method.CreateDelegate<Func<nint, nint>>()((nint)memory) - (nint)memory);
    }
}
