using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoDetour.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;

namespace TypeLoadExceptionFixer;

// https://docs.bepinex.dev/articles/dev_guide/preloader_patchers.html
internal static class Patcher
{
    internal static ManualLogSource Log = Logger.CreateLogSource("TypeLoadExceptionFixer");

    public static IEnumerable<string> TargetDLLs { get; } = ["Unity.InputSystem.dll"];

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

    public static void Patch(AssemblyDefinition assembly)
    {
        if (assembly.Name.Name != "Unity.InputSystem")
            return;

        var module = assembly.MainModule;

        var type = module.Types.First(t => t.FullName == "UnityEngine.InputSystem.InputManager");
        var method = type.Methods.First(m => m.Name == "RegisterCustomTypes" && m.HasParameters);

        method.ILWeave(ILHook_InputManager_RegisterCustomTypes_2);
    }

    // UnityEngine.InputSystem.InputManager.RegisterCustomTypes does not properly handle
    // unloadable types, and ends up throwing. This breaks things.
    // We wrap the type testing logic in a try catch to ignore unloadable types.
    private static void ILHook_InputManager_RegisterCustomTypes_2(ILManipulationInfo info)
    {
        ILWeaver w = new(info);

        Instruction tryStart = null!;
        ILLabel afterTryEnd = null!;

        var result = w.MatchRelaxed(
            // loop start
            x => x.MatchBr(out _),
            x => x.MatchLdloc(out _),
            x => x.MatchLdloc(out _),
            x => x.MatchLdelemRef(),
            x => x.MatchStloc(out _),
            x => x.MatchLdloc(out _) && w.SetInstructionTo(ref tryStart, x),
            x => x.MatchCallvirt(out _),
            x => x.MatchBrfalse(out afterTryEnd)
        );

        if (!result.IsValid)
        {
            Log.LogError(result.FailureMessage);
            return;
        }

        var catchHandler = w.CreateCall(HandleTypeLoadException);
        w.InsertBefore(afterTryEnd.Target, catchHandler);

        w.HandlerCreateCatch(typeof(TypeLoadException), out var handler)
            .HandlerSetTryStart(tryStart, handler)
            .HandlerSetHandlerStart(catchHandler, handler)
            .HandlerSetHandlerEnd(catchHandler, handler)
            .HandlerApply(handler);
    }

    static void HandleTypeLoadException(TypeLoadException ex)
    {
        // Let's just ignore the exception, likely no one is going to need it
    }
}
