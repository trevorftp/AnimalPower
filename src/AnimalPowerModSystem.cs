using Vintagestory.API.Common;
using Vintagestory.GameContent;
using AnimalPower.Entities;

namespace AnimalPower
{
    public class AnimalPowerModSystem : ModSystem
    {
        public override void Start(ICoreAPI api)
        {
            base.Start(api);

            api.RegisterBlockClass("BlockHorseworks", typeof(Block.BlockHorseworks));
            api.RegisterBlockEntityBehaviorClass("Horseworks", typeof(BlockEntityBehavior.BEBehaviorHorseworks));
            api.RegisterEntityBehaviorClass("harnessable", typeof(EntityBehaviorHarnessable));
            AiTaskRegistry.Register<AiTaskCircleHarness>("harnesscircle");
        }
    }
}
