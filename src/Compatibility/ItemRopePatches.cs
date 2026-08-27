using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using AnimalPower.BlockEntityBehavior;
using AnimalPower.Entities;

namespace AnimalPower.Compatibility
{
    [HarmonyPatch]
    public static class ItemRopePatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ItemRope), "attachToBlock")]
        public static void AfterAttachToBlock(ClothSystem? __result)
        {
            tryAdopt(__result);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(ItemRope), "attachToEntity")]
        public static void AfterAttachToEntity(ClothSystem? __result)
        {
            tryAdopt(__result);
        }

        private static void tryAdopt(ClothSystem? rope)
        {
            if (rope?.api.Side != EnumAppSide.Server) return;

            BlockPos? blockPos = rope.FirstPoint.PinnedToBlockPos ?? rope.LastPoint.PinnedToBlockPos;
            if (blockPos == null) return;

            Entity? candidate = rope.FirstPoint.PinnedToEntity ?? rope.LastPoint.PinnedToEntity;
            if (candidate?.GetBehavior<EntityBehaviorHarnessable>() == null) return;

            var hub = rope.api.World.BlockAccessor.GetBlockEntity(blockPos)?.GetBehavior<BEBehaviorHorseworks>();
            hub?.TryAdoptRope(candidate, rope);
        }
    }
}
