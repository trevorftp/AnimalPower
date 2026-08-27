using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using AnimalPower.BlockEntityBehavior;

namespace AnimalPower.Entities
{
    // A task to walk a harnessed animal around a central point, and steers along that outer circle. 
    // Varies speed to hold that animals slot or else it will do what a chasing point does and turn back on itself.

    public class AiTaskCircleHarness : AiTaskBase
    {
        private const float turnRadPerSec = 3f;
        private const float fallbackMoveSpeed = 0.02f;
        private const float radiusCorrection = 6f;
        private const float catchUpPerRad = 0.8f;
        private const float minCatchUp = 0.35f;
        private const float maxCatchUp = 1.6f;

        private EntityBehaviorHarnessable? harness;
        private EntityBehaviorGait? gait;
        private EntityBehaviorEmotionStates? emotionStates;

        public AiTaskCircleHarness(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
        {
        }

        public override bool ShouldExecute()
        {
            harness ??= entity.GetBehavior<EntityBehaviorHarnessable>();
            gait ??= entity.GetBehavior<EntityBehaviorGait>();
            emotionStates ??= entity.GetBehavior<EntityBehaviorEmotionStates>();
            return harness != null && harness.IsHitched;
        }

        public override bool ContinueExecute(float dt)
        {
            if (harness?.Hub is not BEBehaviorHorseworks hub || harness.CirclePos is not Vec3d center) return false;

            double dx = entity.Pos.X - center.X;
            double dz = entity.Pos.Z - center.Z;
            float polarAngle = (float)Math.Atan2(dx, dz);

            // Face along the circle, then lean in or out to settle back onto it.
            float targetYaw = polarAngle + BEBehaviorHorseworks.WalkDirection * GameMath.PIHALF;
            double radiusError = harness.CircleRadius - Math.Sqrt(dx * dx + dz * dz);
            if (radiusError < -0.5) targetYaw += BEBehaviorHorseworks.WalkDirection * GameMath.Clamp((float)-radiusError / radiusCorrection, 0f, GameMath.PIHALF);
            if (radiusError > 0.5) targetYaw -= BEBehaviorHorseworks.WalkDirection * GameMath.Clamp((float)radiusError / radiusCorrection, 0f, GameMath.PIHALF);

            float yawDist = GameMath.AngleRadDistance(entity.Pos.Yaw, targetYaw);
            entity.Pos.Yaw = GameMath.Mod(entity.Pos.Yaw + GameMath.Clamp(yawDist, -turnRadPerSec * dt, turnRadPerSec * dt), GameMath.TWOPI);

            // Should hold position for each animal when lagging behind or going too fast, will ease them back.
            float slotError = GameMath.AngleRadDistance(polarAngle, harness.SlotBaseAngle + hub.WalkPhase);
            float pace = GameMath.Clamp(1f + slotError * catchUpPerRad * BEBehaviorHorseworks.WalkDirection, minCatchUp, maxCatchUp) * harness.SpeedFactor;

            GaitMeta? walkGait = gait?.Gaits.TryGetValue("walk");
            bool distressed = emotionStates?.IsInEmotionState("fleeondamage") == true
                              || emotionStates?.IsInEmotionState("aggressiveondamage") == true;
            if (distressed && gait?.Gaits.TryGetValue("gallop") is GaitMeta gallopGait)
            {
                walkGait = gallopGait;
            }

            // The gait supplies the animation, this task supplies the translation.
            if (walkGait != null && gait != null)
            {
                gait.CurrentGait = walkGait;
                gait.MoveSpeedModifier = pace;
                entity.Controls.Forward = true;
                entity.ServerControls.Forward = true;
            }

            entity.Controls.WalkVector.Set(Math.Sin(entity.Pos.Yaw), 0, Math.Cos(entity.Pos.Yaw));
            entity.Controls.WalkVector.Mul((walkGait?.MoveSpeed ?? fallbackMoveSpeed) * pace);

            return true;
        }

        public override void FinishExecute(bool cancelled)
        {
            base.FinishExecute(cancelled);

            entity.Controls.Forward = false;
            entity.ServerControls.Forward = false;
            entity.Controls.WalkVector.Set(0, 0, 0);
            gait?.SetIdle();
        }
    }
}
