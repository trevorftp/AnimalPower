using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using AnimalPower.BlockEntityBehavior;

namespace AnimalPower.Entities
{
    public class EntityBehaviorHarnessable : EntityBehavior
    {
        public BlockPos? HubPos { get; private set; }
        public int Slot { get; private set; } = -1;
        public bool IsHitched => HubPos != null;
        public Vec3d? CirclePos => HubPos?.ToVec3d().Add(0.5, 0, 0.5);
        public double CircleRadius => BEBehaviorHorseworks.WalkRadius;

        private EntityBehaviorRopeTieable? ropeTieable;
        private ClothManager? clothManager;

        public BEBehaviorHorseworks? Hub => HubPos == null ? null : entity.World.BlockAccessor.GetBlockEntity(HubPos)?.GetBehavior<BEBehaviorHorseworks>();

        /// <summary>Radial angle of this animal's own slot. Slots sit a quarter turn apart.</summary>
        public float SlotBaseAngle
        {
            get
            {
                BlockFacing facing = BEBehaviorHorseworks.GetSlotFacing(Math.Max(0, Slot));
                return (float)Math.Atan2(facing.Normali.X, facing.Normali.Z);
            }
        }

        public float SpeedFactor
        {
            get
            {
                int count = Hub?.ActiveCount ?? 1;
                return GameMath.Clamp(0.55f + 0.15f * (Math.Max(1, count) - 1), 0.55f, 1f);
            }
        }

        /// <summary>Point on the circle this animal walks toward, from the hub phase and its slot.</summary>
        public Vec3d? TargetPos
        {
            get
            {
                if (CirclePos is not Vec3d center) return null;

                float angle = SlotBaseAngle + (Hub?.WalkPhase ?? 0f);
                return center.AddCopy(Math.Sin(angle) * CircleRadius, 0, Math.Cos(angle) * CircleRadius);
            }
        }

        public EntityBehaviorHarnessable(Entity entity) : base(entity)
        {
        }

        public override string PropertyName() => "harnessable";

        public override void AfterInitialized(bool onFirstSpawn)
        {
            base.AfterInitialized(onFirstSpawn);

            HubPos = entity.WatchedAttributes.GetBlockPos("harnessHubPos");
            Slot = entity.WatchedAttributes.GetInt("harnessSlot", -1);

            // Same suppression EntityBehaviorRopeTieable uses, so a hitched animal cannot wander off.
            var taskAi = entity.GetBehavior<EntityBehaviorTaskAI>();
            taskAi?.TaskManager.OnShouldExecuteTask += task => !IsHitched || task is AiTaskCircleHarness;

            if (entity.World.Side == EnumAppSide.Server)
            {
                ropeTieable = entity.GetBehavior<EntityBehaviorRopeTieable>();
                clothManager = entity.Api.ModLoader.GetModSystem<ClothManager>();
            }
        }

        public override void OnGameTick(float deltaTime)
        {
            if (entity.World.Side != EnumAppSide.Server || IsHitched) return;

            int[]? ids = ropeTieable?.ClothIds?.value;
            if (ids == null || clothManager == null) return;

            foreach (int id in ids)
            {
                ClothSystem? sys = clothManager.GetClothSystem(id);
                if (sys == null) continue;

                BlockPos? blockPos = sys.FirstPoint.PinnedToBlockPos ?? sys.LastPoint.PinnedToBlockPos;
                if (blockPos == null) continue;

                var hub = entity.World.BlockAccessor.GetBlockEntity(blockPos)?.GetBehavior<BEBehaviorHorseworks>();
                if (hub?.TryAdoptRope(entity, sys) == true) return;
            }
        }

        public void Hitch(BlockPos hubPos, int slot)
        {
            HubPos = hubPos.Copy();
            Slot = slot;
            entity.WatchedAttributes.SetBlockPos("harnessHubPos", HubPos);
            entity.WatchedAttributes.SetInt("harnessSlot", slot);
        }

        public void Unhitch()
        {
            HubPos = null;
            Slot = -1;
            entity.WatchedAttributes.RemoveAttribute("harnessHubPosX");
            entity.WatchedAttributes.RemoveAttribute("harnessHubPosY");
            entity.WatchedAttributes.RemoveAttribute("harnessHubPosZ");
            entity.WatchedAttributes.RemoveAttribute("harnessSlot");
        }
    }
}
