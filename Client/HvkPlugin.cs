using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using FirearmController = EFT.Player.FirearmController;

namespace Hawks.Ash12Hvk;

[BepInPlugin(HvkIds.Mod + ".client", "Hawks's ASh-12 HVK", "0.1.1")]
public sealed class HvkPlugin : BaseUnityPlugin
{
    private const int HvkAutomaticRpm = 400;
    private static readonly ConditionalWeakTable<FirearmController, KitState> ActiveKits = new();
    private Harmony? _harmony;

    private void Awake()
    {
        try
        {
            HvkFireAudio.Load(Path.GetDirectoryName(Info.Location)!, HvkAutomaticRpm);
        }
        catch (Exception error)
        {
            HvkFireAudio.Unload();
            Logger.LogError(error);
        }
        _harmony = new Harmony(HvkIds.Mod);
        _harmony.PatchAll(typeof(HvkPlugin).Assembly);
    }

    private void OnDestroy()
    {
        _harmony?.UnpatchSelf();
        HvkFireAudio.Unload();
    }

    private static KitState? GetKit(FirearmController controller)
    {
        if (!controller._player.IsYourPlayer && !controller._player.IsAI)
            return null;

        var installed = GetInstalledKit(controller.Item);
        if (installed == null)
            return null;

        if (ActiveKits.TryGetValue(controller, out var cached) &&
            ReferenceEquals(cached.Mod, installed) && cached.UpperMuzzle != null && cached.LowerMuzzle != null)
            return cached;

        var chamber = FindSlot(installed, HvkIds.LowerChamberSlot);
        if (chamber == null || controller.Item.Chambers.Length != 1 || controller.Fireport?.Original == null)
            return null;

        Transform? geometry = null;
        foreach (var filter in controller.ControllerGameObject.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.name == "hawks_ash12_hvk_LOD0")
            {
                geometry = filter.transform;
                break;
            }
        }
        if (geometry == null)
            return null;
        var upper = geometry.Find("hvk_upper_port");
        var lower = geometry.Find("hvk_lower_port");
        if (upper == null || lower == null)
            return null;

        var stockFireport = controller.Fireport.Original;
        var state = new KitState(
            installed, chamber, upper, lower,
            stockFireport.Find("default_muzzleflash_no_dtk_big(Clone)"),
            stockFireport.parent?.Find("muzzleflash_000"));
        ActiveKits.Remove(controller);
        ActiveKits.Add(controller, state);
        return state;
    }

    private static Mod? GetInstalledKit(Weapon weapon)
    {
        if (weapon.TemplateId != HvkIds.Weapon)
            return null;

        var handguard = FindSlot(weapon, HvkIds.HandguardSlot)?.ContainedItem as Mod;
        return handguard != null && handguard.TemplateId == HvkIds.Kit ? handguard : null;
    }

    private static Slot? FindSlot(CompoundItem item, string name)
    {
        foreach (var slot in item.Slots)
        {
            if (slot.ID == name)
                return slot;
        }
        return null;
    }

    private static void FillLowerChamber(FirearmController controller, KitState kit)
    {
        var weapon = controller.Item;
        if (weapon.MalfState.State != Weapon.EMalfunctionState.None ||
            weapon.Chambers[0].ContainedItem is not Ammo { IsUsed: false } ||
            kit.SecondChamber.ContainedItem != null)
            return;
        var magazine = weapon.GetCurrentMagazine();
        if (magazine == null || magazine.Count == 0 || !magazine.IsAmmoCompatible(weapon.Chambers))
            return;

        _ = magazine.Cartridges.PopTo(controller._player.InventoryController, kit.SecondChamber.CreateItemAddress());
    }

    private sealed class KitState(Mod mod, Slot secondChamber, Transform upperMuzzle,
        Transform lowerMuzzle, Transform? muzzleFlash, Transform? muzzleFlashPoint)
    {
        internal readonly Mod Mod = mod;
        internal readonly Slot SecondChamber = secondChamber;
        internal readonly Transform UpperMuzzle = upperMuzzle;
        internal readonly Transform LowerMuzzle = lowerMuzzle;
        internal readonly Transform? MuzzleFlash = muzzleFlash;
        internal readonly Transform? MuzzleFlashPoint = muzzleFlashPoint;
        internal Ammo? LowerOnlyRound;
        internal bool FiringLower;
        internal ShotState? ActiveShot;
    }

    private sealed class ShotState
    {
        internal KitState Kit = null!;
        internal ShotState? Parent;
        internal ShotSolution? Solution;
        internal bool Lower;
        internal Func<bool> ShootFromEyes = null!;
        internal int Chamber;
        internal Vector3 FlashPosition;
        internal Vector3 FlashPointPosition;
    }

    private readonly struct ShotSolution(Vector3 origin, Vector3 direction, Matrix4x4 fovTransform,
        Vector3 upperMuzzle, Vector3 lowerMuzzle, float zeroingDistance)
    {
        internal readonly Vector3 Origin = origin;
        internal readonly Vector3 Direction = direction;
        internal readonly Matrix4x4 FovTransform = fovTransform;
        internal readonly Vector3 UpperMuzzle = upperMuzzle;
        internal readonly Vector3 LowerMuzzle = lowerMuzzle;
        internal readonly float ZeroingDistance = zeroingDistance;
    }

    [HarmonyPatch(typeof(Weapon), nameof(Weapon.FireRate), MethodType.Getter)]
    private static class AutomaticRatePatch
    {
        private static void Postfix(Weapon __instance, ref int __result)
        {
            if (GetInstalledKit(__instance) != null)
                __result = HvkAutomaticRpm;
        }
    }

    // The two rate-of-fire attribute callbacks read the weapon template field directly.
    [HarmonyPatch(typeof(Weapon), "CG_Ctor22")]
    private static class AutomaticRateAttributeValuePatch
    {
        private static void Postfix(Weapon __instance, ref float __result)
        {
            if (GetInstalledKit(__instance) != null)
                __result = HvkAutomaticRpm;
        }
    }

    [HarmonyPatch(typeof(Weapon), "CG_Ctor23")]
    private static class AutomaticRateAttributeTextPatch
    {
        private static void Postfix(Weapon __instance, ref string __result)
        {
            if (GetInstalledKit(__instance) != null)
                __result = HvkAutomaticRpm + " " + "rpm".Localized();
        }
    }

    [HarmonyPatch(typeof(FirearmController.Idling), nameof(FirearmController.Idling.Start))]
    private static class ReadyPatch
    {
        private static void Postfix(FirearmController.Idling __instance)
        {
            var controller = __instance.Controller;
            if (controller.Item.TemplateId != HvkIds.Weapon)
                return;

            if (GetInstalledKit(controller.Item) == null)
            {
                HvkFireAudio.Restore(controller._weaponSoundPlayer);
                return;
            }

            HvkFireAudio.Apply(controller._weaponSoundPlayer, HvkAutomaticRpm);
            if (GetKit(controller) is { } kit)
                FillLowerChamber(controller, kit);
        }
    }

    [HarmonyPatch(typeof(FirearmController.Idling), nameof(FirearmController.Idling.SetTriggerPressed))]
    private static class TriggerPatch
    {
        private static void Prefix(FirearmController.Idling __instance, bool pressed)
        {
            if (!pressed)
                return;
            var controller = __instance.Controller;
            var kit = GetKit(controller);
            if (kit == null || !controller.SuitableForHandInput || !controller.CanPressTrigger())
                return;
            var weapon = controller.Item;
            var upper = weapon.Chambers[0];
            if (upper.ContainedItem != null ||
                kit.SecondChamber.ContainedItem is not Ammo { IsUsed: false } ammo ||
                weapon.MalfState.State != Weapon.EMalfunctionState.None)
                return;

            // Reuse the ordinary firing animation when only the lower chamber has a round.
            // The shot still uses that chamber's own muzzle.
            var result = ItemManipulator.Move(ammo, upper.CreateItemAddress(), controller._player.InventoryController);
            if (result.Succeeded)
            {
                kit.LowerOnlyRound = ammo;
                controller.Firearms.SetRoundIntoWeapon(ammo);
            }
        }
    }

    [HarmonyPatch(typeof(FirearmController.FireOperationBase),
        nameof(FirearmController.FireOperationBase.ProcessInventoryOperationsForSingleShot))]
    private static class ShotInventoryPatch
    {
        private static void Prefix(FirearmController.FireOperationBase __instance, Weapon.EMalfunctionState malfState)
        {
            if (malfState != Weapon.EMalfunctionState.None)
                return;
            var controller = __instance.Controller;
            if (GetKit(controller) is { } kit && kit.LowerOnlyRound == null)
                FillLowerChamber(controller, kit);
        }
    }

    [HarmonyPatch(typeof(FirearmController), nameof(FirearmController.Shot))]
    private static class ShotPatch
    {
        private static void Prefix(FirearmController __instance, Weapon weapon, Ammo ammo, ref int chamberIndex,
            out ShotState? __state)
        {
            __state = null;
            if (!ReferenceEquals(weapon, __instance.Item) || ammo == null)
                return;
            var kit = GetKit(__instance);
            if (kit == null)
                return;

            bool lower = kit.FiringLower || ReferenceEquals(kit.LowerOnlyRound, ammo);
            if (!kit.FiringLower)
                kit.LowerOnlyRound = null;
            __state = new ShotState
            {
                Kit = kit,
                Parent = kit.ActiveShot,
                Solution = kit.FiringLower ? kit.ActiveShot?.Solution : null,
                Lower = lower,
                ShootFromEyes = __instance.IsAIShootFromEyes,
                Chamber = __instance.CurrentChamberIndex,
                FlashPosition = kit.MuzzleFlash != null ? kit.MuzzleFlash.localPosition : default,
                FlashPointPosition = kit.MuzzleFlashPoint != null ? kit.MuzzleFlashPoint.localPosition : default,
            };
            kit.ActiveShot = __state;
            __instance.IsAIShootFromEyes = static () => false;
            chamberIndex = lower ? 1 : 0;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var adjust = AccessTools.Method(typeof(FirearmController), "AdjustShotVectors");
            var setSolution = AccessTools.Method(typeof(ShotPatch), nameof(UseShotSolution));
            var code = new List<CodeInstruction>(instructions);
            int callIndex = code.FindIndex(instruction => instruction.Calls(adjust));
            if (callIndex < 3 || code.FindLastIndex(instruction => instruction.Calls(adjust)) != callIndex)
                throw new InvalidOperationException("Expected one native shot-vector adjustment.");

            var position = code[callIndex - 2];
            var direction = code[callIndex - 1];
            if (code[callIndex - 3].opcode != OpCodes.Ldarg_0 ||
                (position.opcode != OpCodes.Ldloca && position.opcode != OpCodes.Ldloca_S) ||
                (direction.opcode != OpCodes.Ldloca && direction.opcode != OpCodes.Ldloca_S))
                throw new InvalidOperationException("The native shot-vector arguments changed.");

            code.InsertRange(callIndex + 1, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(position.opcode, position.operand),
                new CodeInstruction(direction.opcode, direction.operand),
                new CodeInstruction(OpCodes.Call, setSolution),
            });
            return code;
        }

        private static void UseShotSolution(FirearmController controller, ref Vector3 shotPosition, ref Vector3 shotDirection)
        {
            if (!ActiveKits.TryGetValue(controller, out var kit) || kit.ActiveShot is not { } state)
                return;

            // The first shot supplies the native sight reference and captures both ports before recoil.
            if (state.Solution is not { } solution)
            {
                solution = new ShotSolution(shotPosition, shotDirection, GetShotSpace(controller),
                    kit.UpperMuzzle.position, kit.LowerMuzzle.position, GetZeroingDistance(controller));
                state.Solution = solution;
            }

            var muzzle = state.Lower ? solution.LowerMuzzle : solution.UpperMuzzle;
            shotPosition = solution.FovTransform.MultiplyPoint3x4(muzzle);
            shotDirection = DirectionFromMuzzle(solution.Origin, solution.Direction, shotPosition, solution.ZeroingDistance);

            // Move the flash emitters, which are children of the weapon, instead of the effect manager's root.
            var flashOffset = muzzle - controller.Fireport.Original.position;
            if (kit.MuzzleFlash != null)
                kit.MuzzleFlash.position += flashOffset;
            if (kit.MuzzleFlashPoint != null)
                kit.MuzzleFlashPoint.position += flashOffset;
        }

        private static Matrix4x4 GetShotSpace(FirearmController controller)
        {
            var player = controller._player;
            // The original AdjustShotVectors uses this scale in the hands' local space.
            if (!player.ProceduralWeaponAnimation.ShotNeedsFovAdjustments || player.RibcageScaleCurrent >= 1f)
                return Matrix4x4.identity;

            var hands = controller.HandsHierarchy.Self;
            return hands.localToWorldMatrix *
                Matrix4x4.Scale(new Vector3(1f, 1f, player.RibcageScaleCurrent)) *
                hands.worldToLocalMatrix;
        }

        private static float GetZeroingDistance(FirearmController controller)
        {
            var animation = controller._player.ProceduralWeaponAnimation;
            if (!animation.IsAiming)
                return 0f;

            var sight = animation.CurrentAimingMod;
            if (sight?._template.CalibrationDistances is { } scopes)
            {
                int scope = sight.SelectedScopeIndex;
                if ((uint)scope < (uint)scopes.Length && scopes[scope] is { Length: > 0 } distances)
                {
                    int index = sight.GetCurrentOpticCalibrationPointIndex(scope);
                    return distances[Mathf.Clamp(index, 0, distances.Length - 1)];
                }
            }

            return controller.Item.Template.IronSightRange;
        }

        private static Vector3 DirectionFromMuzzle(Vector3 origin, Vector3 direction, Vector3 muzzle, float distance)
        {
            float magnitude = direction.magnitude;
            if (distance <= 0f || magnitude <= Mathf.Epsilon)
                return direction;

            var target = origin + direction * (distance / magnitude);
            return (target - muzzle).normalized * magnitude;
        }

        private static void RestoreMuzzleEffects(ShotState state)
        {
            if (state.Kit.MuzzleFlash != null)
                state.Kit.MuzzleFlash.localPosition = state.FlashPosition;
            if (state.Kit.MuzzleFlashPoint != null)
                state.Kit.MuzzleFlashPoint.localPosition = state.FlashPointPosition;
        }

        private static void Postfix(FirearmController __instance, Weapon weapon, ShotState? __state)
        {
            if (__state == null || __state.Lower)
                return;
            var kit = __state.Kit;
            RestoreMuzzleEffects(__state);
            if (weapon.MalfState.State == Weapon.EMalfunctionState.None &&
                kit.SecondChamber.ContainedItem is Ammo { IsUsed: false } ammo &&
                kit.SecondChamber.RemoveItem().Succeeded)
            {
                ammo.IsUsed = true;
                kit.FiringLower = true;
                try
                {
                    __instance.Shot(weapon, ammo, 1);
                }
                finally
                {
                    kit.FiringLower = false;
                }
            }

            FillLowerChamber(__instance, kit);
            var count = weapon.GetCurrentMagazineCount();
            switch (__instance.CurrentOperation)
            {
                case FirearmController.AutomaticFireOperation automatic:
                    automatic._currentShotData.AmmoCountInMagAfterShot = count;
                    break;
                case FirearmController.FireOperation single:
                    single._singleShotData.AmmoCountInMagAfterShot = count;
                    break;
            }
        }

        private static Exception? Finalizer(FirearmController __instance, ShotState? __state, Exception? __exception)
        {
            if (__state != null)
            {
                __state.Kit.ActiveShot = __state.Parent;
                __instance.CurrentChamberIndex = __state.Chamber;
                __instance.IsAIShootFromEyes = __state.ShootFromEyes;
                RestoreMuzzleEffects(__state);
            }
            return __exception;
        }
    }
}
