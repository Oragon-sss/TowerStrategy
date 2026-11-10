using UnityEngine;

namespace TowerStrategy.Enemies
{
    // Placed on attack states: when an attack finishes, picks which attack variant plays next.
    public class RandomAttackVariant : StateMachineBehaviour
    {
        [SerializeField] int variantCount = 2;

        public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            animator.SetInteger(EnemyAnimatorParams.AttackIndexHash, Random.Range(0, variantCount));
        }
    }
}
