using UnityEngine;

namespace TowerStrategy.Enemies
{
    // Animator parameters shared by all walking enemy controllers.
    public static class EnemyAnimatorParams
    {
        public const string Attacking = "Attacking";
        public const string WalkSpeed = "WalkSpeed";
        public const string AttackIndex = "AttackIndex";

        public static readonly int AttackingHash = Animator.StringToHash(Attacking);
        public static readonly int WalkSpeedHash = Animator.StringToHash(WalkSpeed);
        public static readonly int AttackIndexHash = Animator.StringToHash(AttackIndex);
    }

    // States of a flyer's controller. Each plays the clip of the same name; the flight code switches between them
    // directly (there are no transitions in the controller).
    public static class FlyerStates
    {
        public const string Fly = "Fly";
        public const string Dive = "DiveAttack";
        public const string Latch = "DiveLatch";
        public const string AttackGround = "AttackGround";
        public const string AttackWall = "AttackWall";
        public const string TakeOffGround = "TakeOffGround";
        public const string TakeOffWall = "TakeOffWall";

        public static readonly string[] All = { Fly, Dive, Latch, AttackGround, AttackWall, TakeOffGround, TakeOffWall };
    }
}
