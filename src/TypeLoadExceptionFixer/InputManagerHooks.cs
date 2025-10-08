using System;
using Mono.Cecil.Cil;
using MonoDetour;
using MonoDetour.Cil;
using MonoDetour.HookGen;
using MonoMod.Cil;
using UnityEngine.InputSystem;

namespace TypeLoadExceptionFixer;

[MonoDetourTargets(typeof(InputManager), Members = ["RegisterCustomTypes"])]
static class InputManagerHooks
{
    [MonoDetourHookInitialize]
    static void Init()
    {
        On.UnityEngine.InputSystem.InputManager.RegisterCustomTypes_.ILHook(
            ILHook_InputManager_RegisterCustomTypes
        );
    }

    // UnityEngine.InputSystem.InputManager.RegisterCustomTypes does not properly handle
    // unloadable types, and ends up throwing. This breaks things.
    // We wrap the type testing logic in a try catch to ignore unloadable types.
    private static void ILHook_InputManager_RegisterCustomTypes(ILManipulationInfo info)
    {
        ILWeaver w = new(info);

        Instruction tryStart = null!;
        ILLabel afterTryEnd = null!;

        w.MatchRelaxed(
                // loop start
                x => x.MatchBr(out _),
                x => x.MatchLdloc(out _),
                x => x.MatchLdloc(out _),
                x => x.MatchLdelemRef(),
                x => x.MatchStloc(out _),
                x => x.MatchLdloc(out _) && w.SetInstructionTo(ref tryStart, x),
                x => x.MatchCallvirt(out _),
                x => x.MatchBrfalse(out afterTryEnd)
            )
            .ThrowIfFailure();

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
