using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using AnimalPower.BlockEntityBehavior;

namespace AnimalPower.Block
{
    public class BlockHorseworks : BlockMPBase
    {
        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face)
        {
        }

        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock)
        {
            return face == BlockFacing.UP;
        }

        // Tying up is left to the vanilla rope, all we do here is action for releasing all animals
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            ItemSlot slot = byPlayer.InventoryManager.ActiveHotbarSlot;
            if (!byPlayer.Entity.Controls.Sneak || slot.Empty || slot.Itemstack.Collectible is not ItemRope)
            {
                return base.OnBlockInteractStart(world, byPlayer, blockSel);
            }

            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak)) return false;

            BEBehaviorHorseworks? beh = world.BlockAccessor.GetBlockEntity(blockSel.Position)?.GetBehavior<BEBehaviorHorseworks>();
            if (beh == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);

            return beh.TryUnhitchAll(byPlayer);
        }
    }
}
