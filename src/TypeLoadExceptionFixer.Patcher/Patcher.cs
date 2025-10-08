using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using Mono.Cecil;
using MonoMod.RuntimeDetour;

namespace TypeLoadExceptionFixer.Patcher;

internal static class Patcher
{
    internal static ManualLogSource Log = Logger.CreateLogSource("TypeLoadExceptionFixer.Patcher");
    static Hook hookAssemblyGetTypes = null!;

    public static void Initialize()
    {
        var target = typeof(Assembly).GetMethod(nameof(Assembly.GetTypes));
        hookAssemblyGetTypes = new(target, Hook_Assembly_GetTypes);
    }

    static Type[] Hook_Assembly_GetTypes(Func<Assembly, Type[]> orig, Assembly self)
    {
        try
        {
            var types = orig(self);
            for (var i = 0; i < types.Length; i++)
            {
                if (types[i] == null)
                    return [.. types.Where(type => type is not null)];
            }
            return types;
        }
        catch (ReflectionTypeLoadException ex)
        {
            return [.. ex.Types.Where(type => type is not null)!];
        }
    }

    // Load us https://docs.bepinex.dev/articles/dev_guide/preloader_patchers.html
    public static IEnumerable<string> TargetDLLs { get; } = [];

    public static void Patch(AssemblyDefinition _) { }
}
