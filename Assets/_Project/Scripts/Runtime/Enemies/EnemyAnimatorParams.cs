using UnityEngine;

namespace TowerStrategy.Enemies
{
    // Animator parameters shared by all enemy controllers.
    public static class EnemyAnimatorParams
    {
        public const string Attacking = "Attacking";
        public const string WalkSpeed = "WalkSpeed";
        public const string AttackIndex = "AttackIndex";

        public static readonly int AttackingHash = Animator.StringToHash(Attacking);
        public static readonly int WalkSpeedHash = Animator.StringToHash(WalkSpeed);
        public static readonly int AttackIndexHash = Animator.StringToHash(AttackIndex);
    }
}
