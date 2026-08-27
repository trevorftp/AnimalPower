using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using AnimalPower.Entities;
using ShapeAsset = Vintagestory.API.Common.Shape;

namespace AnimalPower.BlockEntityBehavior
{
    public class BEBehaviorHorseworks : BEBehaviorMPRotor
    {
        public const int SlotCount = 4;

        public const int WalkRadius = 3;

        public const float WalkDirection = 1f;

        // Animals can be roped from a fair way off so look well past the walking circle in that case.
        private const float adoptRadius = WalkRadius * 2 + 4;

        private const int ropeSyncIntervalMs = 100;

        private const float networkAngleRatePerSpeed = 5f;

        private const float maxTargetSpeed = 0.6f;

        private const float maxAngularSpeed = maxTargetSpeed * networkAngleRatePerSpeed;

        private const float minimumAngularSpeed = 0.01f;

        private const float escapeRadius = WalkRadius * 2 + 2;

        // A horse mill has no flywheel! So it stops as soon as nothing is pulling it.
        private const float idleResistance = 1f;

        private readonly long[] occupantEntityId = new long[SlotCount];
        private readonly int[] clothId = new int[SlotCount];
        private readonly float[] previousPolarAngle = new float[SlotCount];
        private readonly bool[] hasPreviousPolarAngle = new bool[SlotCount];

        private float targetSpeed;
        private int pullingCount;

        // Where the RODEND arm tips sit, in block units. Moved over to the JSON files.
        private float ropeAnchorRadius;
        private float ropeAnchorHeight;

        protected override float Resistance => 0.006f;
        protected override double AccelerationFactor => 0.08d;
        protected override float TargetSpeed => targetSpeed;
        protected override float TorqueFactor => (float)pullingCount / SlotCount;

        public int ActiveCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < SlotCount; i++)
                {
                    if (occupantEntityId[i] != 0) count++;
                }
                return count;
            }
        }

        public float WalkPhase { get; private set; }

        public BEBehaviorHorseworks(BlockEntity blockentity) : base(blockentity)
        {
        }

        public override void SetOrientations()
        {
            AxisSign = [0, 1, 0];
            OutFacingForNetworkDiscovery = BlockFacing.UP;
        }

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            base.Initialize(api, properties);

            SetOrientations();
            ropeAnchorRadius = Block.Attributes?["ropeAnchorRadius"].AsFloat(0.4375f) ?? 0.4375f;
            ropeAnchorHeight = Block.Attributes?["ropeAnchorHeight"].AsFloat(0.46875f) ?? 0.46875f;

            Blockentity.RegisterGameTickListener(updateRopeAnchors, 20);

            if (api.Side == EnumAppSide.Server)
            {
                Blockentity.RegisterGameTickListener(sampleMovement, 50);
                Blockentity.RegisterGameTickListener(syncRopes, ropeSyncIntervalMs);
            }
        }

        public override float GetTorque(long tick, float speed, out float resistance)
        {
            float torque = base.GetTorque(tick, speed, out resistance);
            if (pullingCount == 0) resistance += idleResistance;
            return torque;
        }

        protected override CompositeShape GetShape()
        {
            return new CompositeShape()
            {
                Base = Block.Shape.Base,
                rotateY = Block.Shape.rotateY,
                SelectiveElements = ["ORIGIN/*"]
            };
        }

        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            bool handled = base.OnTesselation(mesher, tesselator);

            AssetLocation loc = Block.Shape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
            ShapeAsset? staticShape = ShapeAsset.TryGet(Api, loc);
            if (staticShape == null) return handled;

            Vec3f rot = new(Block.Shape.rotateX, Block.Shape.rotateY, Block.Shape.rotateZ);
            tesselator.TesselateShape(Block, staticShape, out MeshData baseMesh, rot, null, ["BASE/*"]);
            mesher.AddMeshData(baseMesh);

            return handled;
        }

        public static BlockFacing GetSlotFacing(int slot) => BlockFacing.HORIZONTALS[slot];

        public bool TryUnhitchAll(IPlayer byPlayer)
        {
            int released = 0;

            for (int i = 0; i < SlotCount; i++)
            {
                if (occupantEntityId[i] == 0) continue;

                cutRope(i);
                Api.World.GetEntityById(occupantEntityId[i])?.GetBehavior<EntityBehaviorHarnessable>()?.Unhitch();
                releaseSlot(i);
                released++;
            }

            if (released == 0)
            {
                (Api as ICoreClientAPI)?.TriggerIngameError(this, "horseworksempty", Lang.Get("Nothing is hitched to this horseworks"));
                return false;
            }

            if (Api.Side == EnumAppSide.Server)
            {
                ItemStack ropeStack = new(Api.World.GetItem(new AssetLocation("rope")), released);
                if (!byPlayer.Entity.TryGiveItemStack(ropeStack))
                {
                    Api.World.SpawnItemEntity(ropeStack, Position.ToVec3d().Add(0.5, 0.5, 0.5));
                }
            }

            return true;
        }

        public bool TryAdoptRope(Entity candidate, ClothSystem sys)
        {
            if (Api.Side != EnumAppSide.Server || ActiveCount == SlotCount) return false;

            var harness = candidate.GetBehavior<EntityBehaviorHarnessable>();
            ClothPoint? blockEnd = getBlockEnd(sys);
            ClothPoint? entityEnd = getEntityEnd(sys, candidate.EntityId);
            if (harness == null || harness.IsHitched || blockEnd == null || entityEnd == null) return false;

            Vec3d centerPos = Position.ToVec3d().Add(0.5, 0.5, 0.5);
            int freeSlot = getNearestFreeSlot(candidate, centerPos);
            if (freeSlot < 0) return false;

            sys.CanRip = false;
            repairRopeRegistration(candidate, sys, entityEnd);
            entityEnd.PinTo(candidate, new Vec3f(0f, 0f, 0f));
            blockEnd.PinTo(Position, getRodEndOffset(freeSlot, AngleRad * AxisSign[1]));
            occupantEntityId[freeSlot] = candidate.EntityId;
            clothId[freeSlot] = sys.ClothId;
            previousPolarAngle[freeSlot] = getPolarAngle(candidate, centerPos.X, centerPos.Z);
            hasPreviousPolarAngle[freeSlot] = true;
            harness.Hitch(Position, freeSlot);
            Blockentity.MarkDirty(true);
            return true;
        }

        private void releaseSlot(int slot)
        {
            if (clothId[slot] != 0)
            {
                Api.ModLoader.GetModSystem<ClothManager>().GetClothSystem(clothId[slot])?.CanRip = true;
            }

            occupantEntityId[slot] = 0;
            clothId[slot] = 0;
            hasPreviousPolarAngle[slot] = false;
            Blockentity.MarkDirty(true);
        }

        private void cutRope(int slot)
        {
            if (Api.Side != EnumAppSide.Server || clothId[slot] == 0) return;

            ClothManager cm = Api.ModLoader.GetModSystem<ClothManager>();
            ClothSystem? sys = cm.GetClothSystem(clothId[slot]);
            if (sys == null) return;

            Api.World.GetEntityById(occupantEntityId[slot])?.GetBehavior<EntityBehaviorRopeTieable>()?.Detach(sys);
            sys.WalkPoints(point => point.UnPin());
            cm.UnregisterCloth(sys.ClothId);
        }

        private Vec3f getRodEndOffset(int slot, float rotation)
        {
            BlockFacing facing = GetSlotFacing(slot);
            float angle = (float)Math.Atan2(facing.Normali.X, facing.Normali.Z) + rotation;
            return new Vec3f(0.5f + ropeAnchorRadius * GameMath.Sin(angle), ropeAnchorHeight, 0.5f + ropeAnchorRadius * GameMath.Cos(angle));
        }

        private ClothPoint? getBlockEnd(ClothSystem sys)
        {
            if (Position.Equals(sys.FirstPoint.PinnedToBlockPos)) return sys.FirstPoint;
            if (Position.Equals(sys.LastPoint.PinnedToBlockPos)) return sys.LastPoint;
            return null;
        }

        private Entity? getRopedEntity(ClothSystem sys)
        {
            if (Position.Equals(sys.FirstPoint.PinnedToBlockPos)) return sys.LastPoint.PinnedToEntity;
            if (Position.Equals(sys.LastPoint.PinnedToBlockPos)) return sys.FirstPoint.PinnedToEntity;
            return null;
        }

        private static ClothPoint? getEntityEnd(ClothSystem sys, long entityId)
        {
            if (sys.FirstPoint.PinnedToEntity?.EntityId == entityId) return sys.FirstPoint;
            if (sys.LastPoint.PinnedToEntity?.EntityId == entityId) return sys.LastPoint;
            return null;
        }

        private void repairRopeRegistration(Entity candidate, ClothSystem sys, ClothPoint entityEnd)
        {
            var ropeTieable = candidate.GetBehavior<EntityBehaviorRopeTieable>();
            if (ropeTieable == null) return;

            ClothManager cm = Api.ModLoader.GetModSystem<ClothManager>();
            IntArrayAttribute? clothIds = ropeTieable.ClothIds;
            bool registered = false;
            if (clothIds != null)
            {
                foreach (int registeredId in clothIds.value)
                {
                    if (registeredId == sys.ClothId)
                    {
                        registered = true;
                        continue;
                    }

                    if (cm.GetClothSystem(registeredId) == null) clothIds.RemoveInt(registeredId);
                }
            }

            if (!registered) ropeTieable.Attach(sys, entityEnd);
        }

        private static void correctEntityAnchor(Entity candidate, ClothPoint entityEnd)
        {
            Vec3f offset = entityEnd.pinnedToOffset;
            if (offset.X == 0f && offset.Y == 0f && offset.Z == 0f) return;

            entityEnd.PinTo(candidate, new Vec3f(0f, 0f, 0f));
        }

        private void syncRopes(float dt)
        {
            ClothManager cm = Api.ModLoader.GetModSystem<ClothManager>();
            Vec3d centerPos = Position.ToVec3d().Add(0.5, 0.5, 0.5);

            for (int i = 0; i < SlotCount; i++)
            {
                if (occupantEntityId[i] == 0) continue;

                Entity? occupant = Api.World.GetEntityById(occupantEntityId[i]);
                ClothSystem? sys = clothId[i] == 0 ? null : cm.GetClothSystem(clothId[i]);
                ClothPoint? entityEnd = sys == null ? null : getEntityEnd(sys, occupantEntityId[i]);
                if (occupant == null
                    || !occupant.Alive
                    || sys == null
                    || entityEnd == null
                    || getRopedEntity(sys)?.EntityId != occupantEntityId[i]
                    || occupant.Pos.XYZ.DistanceTo(centerPos) > escapeRadius)
                {
                    occupant?.GetBehavior<EntityBehaviorHarnessable>()?.Unhitch();
                    releaseSlot(i);
                }
                else
                {
                    sys.CanRip = false;
                    repairRopeRegistration(occupant, sys, entityEnd);
                    correctEntityAnchor(occupant, entityEnd);
                }
            }

            adoptNewRopes(cm, centerPos);
        }

        private void adoptNewRopes(ClothManager cm, Vec3d centerPos)
        {
            if (ActiveCount == SlotCount) return;

            foreach (Entity candidate in Api.World.GetEntitiesAround(centerPos, adoptRadius, adoptRadius, isAdoptable))
            {
                int[]? ids = candidate.GetBehavior<EntityBehaviorRopeTieable>()?.ClothIds?.value;
                if (ids == null) continue;

                foreach (int id in ids)
                {
                    ClothSystem? sys = cm.GetClothSystem(id);
                    if (sys != null && TryAdoptRope(candidate, sys)) break;
                }
                if (ActiveCount == SlotCount) return;
            }
        }

        private bool isAdoptable(Entity e)
        {
            var harness = e.GetBehavior<EntityBehaviorHarnessable>();
            return harness != null && !harness.IsHitched;
        }

        private int getNearestFreeSlot(Entity candidate, Vec3d centerPos)
        {
            float candidateAngle = getPolarAngle(candidate, centerPos.X, centerPos.Z);
            float nearestDistance = float.MaxValue;
            int nearestSlot = -1;

            for (int i = 0; i < SlotCount; i++)
            {
                if (occupantEntityId[i] != 0) continue;

                BlockFacing facing = GetSlotFacing(i);
                float slotAngle = (float)Math.Atan2(facing.Normali.X, facing.Normali.Z) + WalkPhase;
                float distance = Math.Abs(GameMath.AngleRadDistance(candidateAngle, slotAngle));
                if (distance >= nearestDistance) continue;

                nearestDistance = distance;
                nearestSlot = i;
            }

            return nearestSlot;
        }

        private static float getPolarAngle(Entity entity, double centerX, double centerZ) => (float)Math.Atan2(entity.Pos.X - centerX, entity.Pos.Z - centerZ);

        // Rope anchor point's need to move with the model.
        private void updateRopeAnchors(float dt)
        {
            ClothManager? cm = null;
            float rotation = AngleRad * AxisSign[1];

            for (int i = 0; i < SlotCount; i++)
            {
                if (clothId[i] == 0) continue;

                cm ??= Api.ModLoader.GetModSystem<ClothManager>();
                ClothSystem? sys = cm.GetClothSystem(clothId[i]);
                if (sys == null) continue;

                sys.CanRip = false;
                getBlockEnd(sys)?.PinTo(Position, getRodEndOffset(i, rotation));
            }
        }

        private void sampleMovement(float dt)
        {
            if (dt <= 0f) return;

            double centerX = Position.X + 0.5;
            double centerZ = Position.Z + 0.5;
            float phaseDelta = 0f;
            float totalForwardSpeed = 0f;
            int sampleCount = 0;
            int movingCount = 0;

            for (int i = 0; i < SlotCount; i++)
            {
                if (occupantEntityId[i] == 0) continue;

                Entity? occupant = Api.World.GetEntityById(occupantEntityId[i]);
                if (occupant == null) continue;

                float polarAngle = getPolarAngle(occupant, centerX, centerZ);
                if (!hasPreviousPolarAngle[i])
                {
                    previousPolarAngle[i] = polarAngle;
                    hasPreviousPolarAngle[i] = true;
                    continue;
                }

                float angularSpeed = GameMath.AngleRadDistance(previousPolarAngle[i], polarAngle) / dt;
                previousPolarAngle[i] = polarAngle;
                angularSpeed = GameMath.Clamp(angularSpeed, -maxAngularSpeed, maxAngularSpeed);
                phaseDelta += angularSpeed * dt;
                sampleCount++;

                float forwardSpeed = angularSpeed * WalkDirection;
                if (forwardSpeed <= minimumAngularSpeed) continue;

                totalForwardSpeed += forwardSpeed;
                movingCount++;
            }

            pullingCount = movingCount;
            targetSpeed = sampleCount == 0 ? 0f : Math.Min(maxTargetSpeed, totalForwardSpeed / sampleCount / networkAngleRatePerSpeed);

            if (sampleCount > 0)
            {
                WalkPhase = GameMath.Mod(WalkPhase + phaseDelta / sampleCount, GameMath.TWOPI);
            }
        }

        public override void OnBlockRemoved()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                if (occupantEntityId[i] == 0) continue;

                Api.World.GetEntityById(occupantEntityId[i])?.GetBehavior<EntityBehaviorHarnessable>()?.Unhitch();
                releaseSlot(i);
            }

            base.OnBlockRemoved();
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                occupantEntityId[i] = tree.GetLong("harnessOccupant" + i);
                clothId[i] = tree.GetInt("harnessClothId" + i);
            }

            WalkPhase = tree.GetFloat("harnessWalkPhase");

            base.FromTreeAttributes(tree, worldAccessForResolve);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                tree.SetLong("harnessOccupant" + i, occupantEntityId[i]);
                tree.SetInt("harnessClothId" + i, clothId[i]);
            }

            tree.SetFloat("harnessWalkPhase", WalkPhase);

            base.ToTreeAttributes(tree);
        }
    }
}
